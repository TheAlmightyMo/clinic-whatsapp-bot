using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Common;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;
using ClinicBot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ClinicBot.Infrastructure.Reminders;

/// <summary>
/// Sends due appointment reminders (DATA_MODEL 2.8, CONVERSATION_SPEC 4.8): scans
/// reminder_outbox for unprocessed rows whose due_at has passed, sends the reminder
/// through <see cref="IWhatsAppSender"/> (CONSTITUTION art. 3), records the outbound
/// message and marks the row processed. The clock is a parameter, so a sweep is
/// deterministic and testable without the background loop that drives it.
/// </summary>
public sealed class ReminderDispatcher
{
    private const int MaxAttempts = 3;

    private readonly AppDbContext _db;
    private readonly IWhatsAppSender _sender;
    private readonly SlotService _slots;
    private readonly ILogger<ReminderDispatcher> _logger;

    public ReminderDispatcher(AppDbContext db, IWhatsAppSender sender, SlotService slots, ILogger<ReminderDispatcher> logger)
    {
        _db = db;
        _sender = sender;
        _slots = slots;
        _logger = logger;
    }

    /// <summary>Sends every reminder due at or before <paramref name="nowUtc"/>. Returns how many were sent.</summary>
    public async Task<int> DispatchDueAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var due = await _db.ReminderOutbox
            .Where(r => r.ProcessedAt == null && r.DueAt <= nowUtc)
            .OrderBy(r => r.DueAt)
            .Take(20)
            .ToListAsync(ct);

        var sent = 0;
        foreach (var reminder in due)
        {
            if (await SendOneAsync(reminder, nowUtc, ct))
            {
                sent++;
            }

            await _db.SaveChangesAsync(ct);
        }

        return sent;
    }

    private async Task<bool> SendOneAsync(ReminderOutbox reminder, DateTime nowUtc, CancellationToken ct)
    {
        var appointment = await _db.Appointments.FirstOrDefaultAsync(a => a.Id == reminder.AppointmentId, ct);
        if (appointment is null || appointment.Status != AppointmentStatus.Booked)
        {
            reminder.ProcessedAt = nowUtc; // cancelled or gone — nothing to remind about
            return false;
        }

        var patient = await _db.Patients.FirstAsync(p => p.Id == appointment.PatientId, ct);
        var clinic = await _db.Clinics.FirstAsync(c => c.Id == appointment.ClinicId, ct);
        var service = await _db.Services.FirstOrDefaultAsync(s => s.Id == appointment.ServiceId, ct);

        var lang = patient.PreferredLanguage == "en" ? "en" : "ar";
        var (labelAr, labelEn) = _slots.Label(appointment.StartsAt, clinic);
        var body = BotMessages.Get("reminder_body", lang)
            .Replace("{name}", service is null ? string.Empty : (lang == "en" ? service.NameEn : service.NameAr))
            .Replace("{slot_label}", lang == "en" ? labelEn : labelAr)
            .Replace("{address}", lang == "en" ? clinic.AddressEn : clinic.AddressAr);

        var result = await _sender.SendAsync(patient.UserId, patient.WaId, new TextMessage(body), ct);

        _db.Messages.Add(new Message
        {
            Id = UuidV7.NewGuid(), ConversationId = appointment.ConversationId, Direction = MessageDirection.Out,
            Type = MessageType.Text, Body = body,
            DeliveryStatus = result.Success ? DeliveryStatus.Sent : DeliveryStatus.Failed,
            WaMessageId = result.WaMessageId, ErrorCode = result.ErrorCode, SentBy = SentBy.Bot, CreatedAt = nowUtc,
        });

        reminder.Attempts += 1;
        if (result.Success)
        {
            reminder.ProcessedAt = nowUtc;
            appointment.ReminderSentAt = nowUtc;
            appointment.UpdatedAt = nowUtc;
            return true;
        }

        reminder.LastError = result.ErrorCode;
        if (reminder.Attempts >= MaxAttempts)
        {
            reminder.ProcessedAt = nowUtc; // give up after a few tries so it stops being scanned
        }

        _logger.LogWarning("Reminder {Id} send failed (attempt {Attempt}): {Error}", reminder.Id, reminder.Attempts, result.ErrorCode);
        return false;
    }
}
