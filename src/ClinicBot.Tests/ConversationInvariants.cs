using System.Text.RegularExpressions;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;
using ClinicBot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ClinicBot.Tests;

/// <summary>
/// What must be true after EVERY action, whatever the patient did to get there. Stated
/// once, in code, and checked by reading the DATABASE — not by inspecting the object a
/// handler returned. Both of the night's serious bugs (a confirmation for a booking that
/// was never written, a cancellation message for a row that still read booked) were
/// invisible to a handler's return value and obvious in the row.
/// </summary>
public static class ConversationInvariants
{
    /// <summary>One invariant's verdict. Ok is the only acceptable result.</summary>
    public sealed record Violation(string Invariant, string Detail);

    public const string OneLiveBookingPerPatient = "I1 a patient has at most one live booking";
    public const string OneLiveBookingPerSlot = "I2 a slot holds at most one live booking";
    public const string NoUnbackedClaim = "I3 no message claims a state change that is not in the database";
    public const string CancelledIsFullyReleased = "I4 a cancelled booking has no reminder and no calendar event";
    public const string NoOverlappingBookings = "I5 two live bookings never overlap in time";

    /// <summary>
    /// Every invariant, against the real rows. Returns what is broken rather than
    /// throwing, so a walk can report the whole surface instead of the first failure.
    /// </summary>
    public static async Task<IReadOnlyList<Violation>> CheckAsync(
        AppDbContext db, Guid clinicId, DateTime nowUtc, CancellationToken ct = default)
    {
        var broken = new List<Violation>();

        var appointments = await db.Appointments.AsNoTracking()
            .Where(a => a.ClinicId == clinicId)
            .ToListAsync(ct);

        var live = appointments.Where(a => a.Status == AppointmentStatus.Booked).ToList();

        // I1 — a patient who books twice without the first being released has two slots
        // held in their name, two reminders, and a lookup that can only show one of them.
        foreach (var group in live.GroupBy(a => a.PatientId).Where(g => g.Count() > 1))
        {
            broken.Add(new Violation(
                OneLiveBookingPerPatient,
                $"patient {group.Key:N} holds {group.Count()}: " + Describe(group)));
        }

        // I2 — the database's partial unique index should make this impossible; checked
        // anyway, because an invariant that is someone else's job is still an invariant.
        foreach (var group in live.GroupBy(a => a.StartsAt).Where(g => g.Count() > 1))
        {
            broken.Add(new Violation(
                OneLiveBookingPerSlot,
                $"{group.Count()} live bookings start at {group.Key:o}: " + Describe(group)));
        }

        // I5 — the known gap: the index keys on the start instant, so a 60-minute
        // treatment at 11:00 and a 30-minute one at 11:30 both stand.
        var ordered = live.OrderBy(a => a.StartsAt).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].StartsAt < ordered[i - 1].EndsAt && ordered[i].StartsAt != ordered[i - 1].StartsAt)
            {
                broken.Add(new Violation(
                    NoOverlappingBookings,
                    $"{ordered[i - 1].BookingNumber} ({ordered[i - 1].StartsAt:HH:mm}-{ordered[i - 1].EndsAt:HH:mm}) "
                    + $"overlaps {ordered[i].BookingNumber} ({ordered[i].StartsAt:HH:mm}-{ordered[i].EndsAt:HH:mm})"));
            }
        }

        // I4 — a cancelled visit must not still send a reminder, and must not keep a
        // calendar event holding the slot. A failed deletion is acceptable ONLY when it is
        // marked failed, because then the retry sweep can still see it.
        var cancelled = appointments.Where(a => a.Status == AppointmentStatus.Cancelled).ToList();
        foreach (var appointment in cancelled)
        {
            var pending = await db.ReminderOutbox.AsNoTracking()
                .AnyAsync(r => r.AppointmentId == appointment.Id && r.ProcessedAt == null, ct);
            if (pending)
            {
                broken.Add(new Violation(
                    CancelledIsFullyReleased, $"{appointment.BookingNumber} is cancelled but its reminder is still pending"));
            }

            if (!string.IsNullOrEmpty(appointment.GoogleEventId) && appointment.CalendarSync != CalendarSync.Failed)
            {
                broken.Add(new Violation(
                    CancelledIsFullyReleased,
                    $"{appointment.BookingNumber} is cancelled but still holds calendar event "
                    + $"{appointment.GoogleEventId} with sync={appointment.CalendarSync} (not flagged for the sweep)"));
            }
        }

        // I3 — the one that would have caught both of tonight's bugs. Every claim the bot
        // made about a booking number is checked against the row it names.
        // Scoped to THIS clinic's conversations: the dev database also holds the seeded
        // demo clinic, whose messages name its own SL-1001.
        var claims = await db.Messages.AsNoTracking()
            .Where(m => m.Direction == MessageDirection.Out && m.Body != null
                && db.Conversations.Any(c => c.Id == m.ConversationId && c.ClinicId == clinicId))
            .Select(m => m.Body!)
            .ToListAsync(ct);

        var confirmed = Marker("booking_confirmed_body");
        var cancelledSaid = Marker("booking_cancelled");

        foreach (var body in claims)
        {
            foreach (Match match in BookingNumber.Matches(body))
            {
                var number = match.Value;
                var row = appointments.FirstOrDefault(a => a.BookingNumber == number);

                if (body.Contains(confirmed, StringComparison.Ordinal))
                {
                    if (row is null)
                    {
                        broken.Add(new Violation(
                            NoUnbackedClaim, $"confirmed {number} to the patient, but no such appointment exists"));
                    }
                    else if (row.Status is not (AppointmentStatus.Booked or AppointmentStatus.Cancelled))
                    {
                        broken.Add(new Violation(
                            NoUnbackedClaim, $"confirmed {number}, but the row reads {row.Status}"));
                    }
                }

                if (body.Contains(cancelledSaid, StringComparison.Ordinal))
                {
                    if (row is null)
                    {
                        broken.Add(new Violation(
                            NoUnbackedClaim, $"told the patient {number} was cancelled, but no such appointment exists"));
                    }
                    else if (row.Status != AppointmentStatus.Cancelled)
                    {
                        broken.Add(new Violation(
                            NoUnbackedClaim, $"told the patient {number} was cancelled, but the row still reads {row.Status}"));
                    }
                }
            }
        }

        return broken;
    }

    private static readonly Regex BookingNumber = new(@"SL-\d+", RegexOptions.Compiled);

    /// <summary>The fixed part of a template, used to recognise the claim in a sent body
    /// even after the composer has reworded around it.</summary>
    private static string Marker(string key)
        => BotMessages.Get(key, "ar").Split('\n')[0].Split('{')[0].Trim();

    private static string Describe(IEnumerable<Appointment> appointments)
        => string.Join(", ", appointments.Select(a => $"{a.BookingNumber}@{a.StartsAt:MM-dd HH:mm}"));
}
