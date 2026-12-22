using System.Text.Json;
using System.Text.RegularExpressions;
using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Calendar;
using ClinicBot.Domain.Common;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ClinicBot.Infrastructure.Calendar;

/// <summary>
/// Syncs confirmed bookings to Google Calendar (SRS US-03, ARCHITECTURE.md section 6):
/// picks up appointments still <c>pending</c> with no event id, asks
/// <see cref="ICalendarService"/> to create the event, then records the result on the
/// appointment and the conversation timeline. A failure is terminal and visible
/// (<c>calendar_sync = failed</c> + a calendar event), never fatal — the booking stands
/// (AC-03.3). The clock is a parameter, so a sweep is testable without the worker loop.
/// </summary>
public sealed class CalendarDispatcher
{
    private readonly AppDbContext _db;
    private readonly ICalendarService _calendar;
    private readonly SlotService _slots;
    private readonly ILogger<CalendarDispatcher> _logger;

    public CalendarDispatcher(AppDbContext db, ICalendarService calendar, SlotService slots, ILogger<CalendarDispatcher> logger)
    {
        _db = db;
        _calendar = calendar;
        _slots = slots;
        _logger = logger;
    }

    /// <summary>Syncs every pending booking. Returns how many reached Google successfully.</summary>
    public async Task<int> DispatchPendingAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var pending = await _db.Appointments
            .Where(a => a.CalendarSync == CalendarSync.Pending && a.GoogleEventId == null && a.Status == AppointmentStatus.Booked)
            .OrderBy(a => a.CreatedAt)
            .Take(20)
            .ToListAsync(ct);

        var synced = 0;
        foreach (var appointment in pending)
        {
            if (await SyncOneAsync(appointment, nowUtc, ct))
            {
                synced++;
            }

            await _db.SaveChangesAsync(ct);
        }

        return synced;
    }

    /// <summary>
    /// Re-attempts bookings left in <c>failed</c>: a create that never reached Google,
    /// and — just as important — a DELETE that never reached it, because a stale event
    /// keeps a cancelled slot blocked and gets it double-booked. Bounded: after
    /// <see cref="MaxAttempts"/> tries it gives up loudly and stops retrying.
    ///
    /// The attempt count lives in the existing calendar_error text ("attempt 2/3: ...")
    /// rather than in a new column, because DATA_MODEL fixes the appointment columns.
    /// Returns how many were put right.
    /// </summary>
    public async Task<int> RetryFailedAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var failed = await _db.Appointments
            .Where(a => a.CalendarSync == CalendarSync.Failed)
            .OrderBy(a => a.UpdatedAt)
            .Take(20)
            .ToListAsync(ct);

        var repaired = 0;
        foreach (var appointment in failed)
        {
            if (HasGivenUp(appointment.CalendarError))
            {
                continue; // already abandoned; a human clears this one
            }

            var attempts = AttemptsSoFar(appointment.CalendarError) + 1;
            var outcome = await RetryOneAsync(appointment, nowUtc, ct);

            if (outcome.Success)
            {
                appointment.CalendarSync = CalendarSync.Synced;
                appointment.CalendarError = null;
                appointment.UpdatedAt = nowUtc;
                LogCalendarEvent(appointment.ConversationId, new { status = "synced", retry = attempts }, nowUtc);
                repaired++;
            }
            else if (attempts >= MaxAttempts)
            {
                appointment.CalendarError = $"{GaveUpPrefix}{MaxAttempts}: {outcome.Error}";
                appointment.UpdatedAt = nowUtc;
                LogCalendarEvent(appointment.ConversationId, new { status = "gave_up", attempts, googleReason = outcome.Error }, nowUtc);
                _logger.LogWarning(
                    "Giving up on the calendar for {Booking} after {Attempts} attempts; the event may be stale and needs clearing by hand: {Error}",
                    appointment.BookingNumber, attempts, outcome.Error);
            }
            else
            {
                appointment.CalendarError = $"attempt {attempts}/{MaxAttempts}: {outcome.Error}";
                appointment.UpdatedAt = nowUtc;
            }

            await _db.SaveChangesAsync(ct);
        }

        return repaired;
    }

    private async Task<CalendarSyncResult> RetryOneAsync(Appointment appointment, DateTime nowUtc, CancellationToken ct)
    {
        // A cancelled booking that still carries an event id: the DELETE is what failed.
        if (appointment.Status == AppointmentStatus.Cancelled)
        {
            if (string.IsNullOrEmpty(appointment.GoogleEventId))
            {
                return CalendarSyncResult.Synced(string.Empty); // nothing left to remove
            }

            var removal = await _calendar.DeleteEventAsync(appointment.GoogleEventId, ct);
            if (removal.Success)
            {
                appointment.GoogleEventId = null;
            }

            return removal;
        }

        if (!string.IsNullOrEmpty(appointment.GoogleEventId))
        {
            return CalendarSyncResult.Synced(appointment.GoogleEventId); // already there
        }

        return await SyncOneAsync(appointment, nowUtc, ct)
            ? CalendarSyncResult.Synced(appointment.GoogleEventId ?? string.Empty)
            : CalendarSyncResult.Failed(StripAttempt(appointment.CalendarError) ?? "calendar sync failed");
    }

    private const int MaxAttempts = 3;
    private const string GaveUpPrefix = "gave up after ";
    private static readonly Regex AttemptPrefix = new(@"^attempt (\d+)/\d+: ", RegexOptions.Compiled);

    private static bool HasGivenUp(string? error)
        => error is not null && error.StartsWith(GaveUpPrefix, StringComparison.Ordinal);

    private static int AttemptsSoFar(string? error)
    {
        var match = error is null ? Match.Empty : AttemptPrefix.Match(error);
        return match.Success && int.TryParse(match.Groups[1].Value, out var n) ? n : 0;
    }

    private static string? StripAttempt(string? error)
        => error is null ? null : AttemptPrefix.Replace(error, string.Empty);

    private async Task<bool> SyncOneAsync(Appointment appointment, DateTime nowUtc, CancellationToken ct)
    {
        var clinic = await _db.Clinics.FirstAsync(c => c.Id == appointment.ClinicId, ct);
        var service = await _db.Services.FirstOrDefaultAsync(s => s.Id == appointment.ServiceId, ct);
        var patient = await _db.Patients.FirstAsync(p => p.Id == appointment.PatientId, ct);

        var who = patient.Username ?? patient.ProfileName ?? patient.UserId;
        var contact = patient.WaId ?? patient.UserId;
        var (labelAr, labelEn) = _slots.Label(appointment.StartsAt, clinic);
        var serviceName = service?.NameEn ?? "Appointment";

        var calendarEvent = new CalendarEvent(
            BookingNumber: appointment.BookingNumber,
            Summary: $"{serviceName} — {who}",
            Description: $"Booking: {appointment.BookingNumber}\nService: {serviceName}\nPatient: {who}\nContact: {contact}\n{labelEn} / {labelAr}",
            StartUtc: appointment.StartsAt,
            EndUtc: appointment.EndsAt,
            TimeZone: clinic.Timezone,
            Location: clinic.AddressEn);

        var result = await _calendar.CreateEventAsync(calendarEvent, ct);

        if (result.Success)
        {
            appointment.GoogleEventId = result.EventId;
            appointment.CalendarSync = CalendarSync.Synced;
            appointment.CalendarError = null;
            appointment.UpdatedAt = nowUtc;
            LogCalendarEvent(appointment.ConversationId, new { status = "synced", eventId = result.EventId }, nowUtc);
            return true;
        }

        appointment.CalendarSync = CalendarSync.Failed;
        appointment.CalendarError = result.Error;
        appointment.UpdatedAt = nowUtc;
        LogCalendarEvent(appointment.ConversationId, new { status = "failed", googleReason = result.Error }, nowUtc);
        _logger.LogWarning("Calendar sync failed for {Booking}: {Error}", appointment.BookingNumber, result.Error);
        return false;
    }

    private void LogCalendarEvent(Guid conversationId, object detail, DateTime nowUtc)
        => _db.ConversationEvents.Add(new ConversationEvent
        {
            Id = UuidV7.NewGuid(),
            ConversationId = conversationId,
            Type = ConversationEventType.Calendar,
            Detail = JsonSerializer.Serialize(detail),
            CreatedAt = nowUtc,
        });
}
