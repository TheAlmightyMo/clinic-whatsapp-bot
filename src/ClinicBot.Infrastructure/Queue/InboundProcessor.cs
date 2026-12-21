using ClinicBot.Domain.Common;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure.Persistence;
using ClinicBot.Infrastructure.WhatsApp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClinicBot.Infrastructure.Queue;

/// <summary>
/// Persists one inbound message (ARCHITECTURE.md section 3 step 7): find/create
/// the patient (keyed on user_id) and the open conversation, store the message
/// idempotently on wa_message_id, and bump the timestamps. Session 4 only — NO
/// conversation logic and NO reply; the bot stays silent.
/// </summary>
public sealed class InboundProcessor
{
    private readonly AppDbContext _db;
    private readonly string? _clinicSlug;
    private readonly string? _phoneNumberId;
    private readonly ILogger<InboundProcessor> _logger;

    public InboundProcessor(
        AppDbContext db,
        IOptions<BotOptions> bot,
        IOptions<WhatsAppOptions> whatsApp,
        ILogger<InboundProcessor> logger)
    {
        _db = db;
        _clinicSlug = bot.Value.ClinicSlug;
        _phoneNumberId = whatsApp.Value.PhoneNumberId;
        _logger = logger;
    }

    public async Task ProcessAsync(InboundMessage message, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(_phoneNumberId) && message.PhoneNumberId != _phoneNumberId)
        {
            _logger.LogWarning("Inbound for a different phone_number_id; ignored");
            return;
        }

        var clinic = await _db.Clinics.FirstOrDefaultAsync(c => c.Slug == _clinicSlug, ct);
        if (clinic is null)
        {
            _logger.LogWarning("No clinic for slug '{Slug}'; inbound not persisted (seeder required)", _clinicSlug);
            return;
        }

        var now = DateTimeOffset.UtcNow.UtcDateTime;

        var patient = await _db.Patients
            .FirstOrDefaultAsync(p => p.ClinicId == clinic.Id && p.UserId == message.UserId, ct);
        if (patient is null)
        {
            patient = new Patient
            {
                Id = UuidV7.NewGuid(),
                ClinicId = clinic.Id,
                UserId = message.UserId,
                WaId = message.WaId,
                Username = message.Username,
                ProfileName = message.ProfileName,
                PreferredLanguage = "ar",
                FirstSeenAt = now,
                LastSeenAt = now,
            };
            _db.Patients.Add(patient);
        }
        else
        {
            patient.LastSeenAt = now;
            if (message.WaId is not null) patient.WaId = message.WaId;
            if (message.Username is not null) patient.Username = message.Username;
            if (message.ProfileName is not null) patient.ProfileName = message.ProfileName;
        }

        var conversation = await _db.Conversations
            .FirstOrDefaultAsync(c => c.PatientId == patient.Id && c.Status != ConversationStatus.Closed, ct);
        if (conversation is null)
        {
            conversation = new Conversation
            {
                Id = UuidV7.NewGuid(),
                ClinicId = clinic.Id,
                PatientId = patient.Id,
                State = ConversationState.New,
                Language = "ar",
                Status = ConversationStatus.Bot,
                LastInboundAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            };
            _db.Conversations.Add(conversation);
        }
        else
        {
            conversation.LastInboundAt = now;
            conversation.UpdatedAt = now;
        }

        // Idempotency (CONSTITUTION art. 5): one row per wa_message_id.
        var alreadyStored = await _db.Messages.AnyAsync(m => m.WaMessageId == message.WaMessageId, ct);
        if (!alreadyStored)
        {
            _db.Messages.Add(new Message
            {
                Id = UuidV7.NewGuid(),
                ConversationId = conversation.Id,
                Direction = MessageDirection.In,
                WaMessageId = message.WaMessageId,
                Type = message.Type,
                Body = message.Text,
                Payload = message.RawPayload,
                DeliveryStatus = DeliveryStatus.Delivered,
                SentBy = SentBy.Bot,
                CreatedAt = now,
            });
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // A concurrent/duplicate delivery lost the race on a unique index.
            _logger.LogInformation(ex, "Duplicate inbound ignored on unique constraint");
        }
    }
}
