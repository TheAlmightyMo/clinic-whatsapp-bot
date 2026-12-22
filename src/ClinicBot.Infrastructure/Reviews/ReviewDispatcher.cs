using ClinicBot.Domain.Common;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;
using ClinicBot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ClinicBot.Infrastructure.Reviews;

/// <summary>
/// Sends one post-visit Google-review request per booking (built on the reminder
/// pattern): once an appointment's end time has passed and it hasn't been asked yet,
/// it sends the review message with the clinic's link through <see cref="IWhatsAppSender"/>
/// and stamps <c>review_requested_at</c> so it is never asked twice. The clock is a
/// parameter, so a sweep is testable without the worker loop.
/// </summary>
public sealed class ReviewDispatcher
{
    private readonly AppDbContext _db;
    private readonly IWhatsAppSender _sender;
    private readonly ILogger<ReviewDispatcher> _logger;

    public ReviewDispatcher(AppDbContext db, IWhatsAppSender sender, ILogger<ReviewDispatcher> logger)
    {
        _db = db;
        _sender = sender;
        _logger = logger;
    }

    public async Task<int> DispatchDueAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var due = await _db.Appointments
            .Where(a => a.Status == AppointmentStatus.Booked && a.ReviewRequestedAt == null && a.EndsAt <= nowUtc)
            .OrderBy(a => a.EndsAt)
            .Take(20)
            .ToListAsync(ct);

        var sent = 0;
        foreach (var appointment in due)
        {
            if (await SendOneAsync(appointment, nowUtc, ct))
            {
                sent++;
            }

            await _db.SaveChangesAsync(ct);
        }

        return sent;
    }

    private async Task<bool> SendOneAsync(Appointment appointment, DateTime nowUtc, CancellationToken ct)
    {
        var clinic = await _db.Clinics.FirstAsync(c => c.Id == appointment.ClinicId, ct);
        if (string.IsNullOrWhiteSpace(clinic.GoogleReviewLink))
        {
            appointment.ReviewRequestedAt = nowUtc; // no link configured — stop scanning this one
            return false;
        }

        var patient = await _db.Patients.FirstAsync(p => p.Id == appointment.PatientId, ct);
        var lang = patient.PreferredLanguage == "en" ? "en" : "ar";
        var body = BotMessages.Get("review_request", lang).Replace("{review_link}", clinic.GoogleReviewLink);

        var result = await _sender.SendAsync(patient.UserId, patient.WaId, new TextMessage(body), ct);
        _db.Messages.Add(new Message
        {
            Id = UuidV7.NewGuid(), ConversationId = appointment.ConversationId, Direction = MessageDirection.Out, Type = MessageType.Text,
            Body = body, DeliveryStatus = result.Success ? DeliveryStatus.Sent : DeliveryStatus.Failed,
            WaMessageId = result.WaMessageId, ErrorCode = result.ErrorCode, SentBy = SentBy.Bot, CreatedAt = nowUtc,
        });

        if (result.Success)
        {
            appointment.ReviewRequestedAt = nowUtc;
            appointment.UpdatedAt = nowUtc;
            return true;
        }

        _logger.LogWarning("Review request failed for {Booking}: {Error}", appointment.BookingNumber, result.ErrorCode);
        return false;
    }
}
