using System.Text.Json;
using ClinicBot.Api.Dashboard;
using ClinicBot.Domain.Common;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;
using ClinicBot.Infrastructure;
using ClinicBot.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClinicBot.Api.Controllers;

/// <summary>Dashboard conversation views and agent actions (API_CONTRACT.md 5.1–5.5).</summary>
[ApiController]
[Route("api/conversations")]
public sealed class ConversationsController : ControllerBase
{
    // 60 manual replies a minute across the process (API_CONTRACT.md section 2, rate_limited).
    private static readonly ReplyRateLimiter ReplyLimiter = new(60, TimeSpan.FromMinutes(1));

    private readonly AppDbContext _db;
    private readonly IWhatsAppSender _sender;
    private readonly string? _slug;

    public ConversationsController(AppDbContext db, IWhatsAppSender sender, IOptions<BotOptions> bot)
    {
        _db = db;
        _sender = sender;
        _slug = bot.Value.ClinicSlug;
    }

    public sealed record HandoffRequest(string? Reason);

    public sealed record ReplyRequest(string? Text);

    // 5.3 POST /api/conversations/{id}/handoff
    [HttpPost("{id}/handoff")]
    public async Task<IActionResult> Handoff(string id, [FromBody] HandoffRequest? body, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var convId))
        {
            return ApiErrors.Validation("id must be a uuid");
        }

        var conversation = await _db.Conversations.FirstOrDefaultAsync(c => c.Id == convId, ct);
        if (conversation is null)
        {
            return ApiErrors.NotFound();
        }

        if (conversation.Status == ConversationStatus.Closed)
        {
            return ApiErrors.InvalidState("conversation is closed");
        }

        if (conversation.Status == ConversationStatus.Bot)
        {
            var now = DateTime.UtcNow;
            var reason = ParseReason(body?.Reason) ?? HandoffReason.PatientRequest;
            conversation.Status = ConversationStatus.Handoff;
            conversation.State = ConversationState.Handoff;
            conversation.HandoffReason = reason;
            conversation.HandoffAt = now;
            conversation.UpdatedAt = now;
            _db.ConversationEvents.Add(new ConversationEvent
            {
                Id = UuidV7.NewGuid(), ConversationId = conversation.Id, Type = ConversationEventType.Handoff,
                ToState = ConversationState.Handoff.ToString(),
                Detail = JsonSerializer.Serialize(new { reason = DashboardMap.Snake(reason), by = "agent" }), CreatedAt = now,
            });
            await _db.SaveChangesAsync(ct);
        }

        return Ok(new
        {
            id = conversation.Id,
            status = DashboardMap.Snake(conversation.Status),
            state = conversation.State.ToString(),
            handoffAt = conversation.HandoffAt is null ? null : Iso(conversation.HandoffAt.Value),
        });
    }

    // 5.4 POST /api/conversations/{id}/reply
    [HttpPost("{id}/reply")]
    public async Task<IActionResult> Reply(string id, [FromBody] ReplyRequest? body, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var convId))
        {
            return ApiErrors.Validation("id must be a uuid");
        }

        var text = body?.Text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 1000)
        {
            return ApiErrors.Validation("text must be 1–1000 characters");
        }

        var conversation = await _db.Conversations.FirstOrDefaultAsync(c => c.Id == convId, ct);
        if (conversation is null)
        {
            return ApiErrors.NotFound();
        }

        if (conversation.Status != ConversationStatus.Handoff)
        {
            return ApiErrors.InvalidState("a manual reply is only allowed while handed off");
        }

        if (!ReplyLimiter.TryAcquire())
        {
            return ApiErrors.Problem(429, "rate_limited", "Rate limited", "at most 60 replies per minute");
        }

        var patient = await _db.Patients.FirstAsync(p => p.Id == conversation.PatientId, ct);
        var now = DateTime.UtcNow;
        var send = await _sender.SendAsync(patient.UserId, patient.WaId, new TextMessage(text), ct);

        var message = new Message
        {
            Id = UuidV7.NewGuid(), ConversationId = conversation.Id, Direction = MessageDirection.Out, Type = MessageType.Text,
            Body = text, DeliveryStatus = send.Success ? DeliveryStatus.Sent : DeliveryStatus.Failed,
            WaMessageId = send.WaMessageId, ErrorCode = send.ErrorCode, SentBy = SentBy.Agent, CreatedAt = now,
        };
        _db.Messages.Add(message);
        _db.ConversationEvents.Add(new ConversationEvent
        {
            Id = UuidV7.NewGuid(), ConversationId = conversation.Id, Type = ConversationEventType.AgentReply,
            Detail = JsonSerializer.Serialize(new { length = text.Length }), CreatedAt = now,
        });
        conversation.LastOutboundAt = now;
        conversation.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);

        if (!send.Success)
        {
            var problem = ApiErrors.Problem(502, "whatsapp_send_failed", "WhatsApp send failed", "Meta rejected the message");
            ((ProblemDetails)problem.Value!).Extensions["metaCode"] = send.ErrorCode;
            return problem;
        }

        return Ok(new
        {
            messageId = message.Id,
            waMessageId = send.WaMessageId,
            deliveryStatus = DashboardMap.Snake(message.DeliveryStatus),
            at = Iso(now),
        });
    }

    // 5.5 POST /api/conversations/{id}/resume-bot
    [HttpPost("{id}/resume-bot")]
    public async Task<IActionResult> ResumeBot(string id, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var convId))
        {
            return ApiErrors.Validation("id must be a uuid");
        }

        var conversation = await _db.Conversations.FirstOrDefaultAsync(c => c.Id == convId, ct);
        if (conversation is null)
        {
            return ApiErrors.NotFound();
        }

        if (conversation.Status != ConversationStatus.Handoff)
        {
            return ApiErrors.InvalidState("resume is only allowed while handed off");
        }

        var now = DateTime.UtcNow;
        conversation.Status = ConversationStatus.Bot;
        conversation.State = ConversationState.AwaitingService; // a safe re-entry point for the bot
        conversation.HandoffReason = null;
        conversation.HandoffAt = null;
        conversation.UpdatedAt = now;
        _db.ConversationEvents.Add(new ConversationEvent
        {
            Id = UuidV7.NewGuid(), ConversationId = conversation.Id, Type = ConversationEventType.StateTransition,
            FromState = ConversationState.Handoff.ToString(), ToState = ConversationState.AwaitingService.ToString(),
            Detail = JsonSerializer.Serialize(new { resumed = true }), CreatedAt = now,
        });
        await _db.SaveChangesAsync(ct);

        return Ok(new { id = conversation.Id, status = DashboardMap.Snake(conversation.Status), state = conversation.State.ToString() });
    }

    private static HandoffReason? ParseReason(string? reason) => reason switch
    {
        "patient_request" => HandoffReason.PatientRequest,
        "emergency" => HandoffReason.Emergency,
        "medical_question" => HandoffReason.MedicalQuestion,
        "unknown_twice" => HandoffReason.UnknownTwice,
        "no_availability" => HandoffReason.NoAvailability,
        "send_failure" => HandoffReason.SendFailure,
        _ => null,
    };

    // 5.1 GET /api/conversations?status=&page=&pageSize=
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        if (page < 1)
        {
            page = 1;
        }

        pageSize = Math.Clamp(pageSize, 1, 100);

        var clinic = await _db.Clinics.FirstOrDefaultAsync(c => c.Slug == _slug, ct);
        if (clinic is null)
        {
            return Ok(new { page, pageSize, total = 0, items = Array.Empty<object>() });
        }

        var query = _db.Conversations.Where(c => c.ClinicId == clinic.Id);
        if (TryParseStatus(status, out var wanted))
        {
            query = query.Where(c => c.Status == wanted);
        }

        var total = await query.CountAsync(ct);
        var conversations = await query
            .OrderByDescending(c => c.UpdatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        var convIds = conversations.Select(c => c.Id).ToList();
        var patientIds = conversations.Select(c => c.PatientId).ToList();
        var patients = await _db.Patients.Where(p => patientIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var messages = await _db.Messages.Where(m => convIds.Contains(m.ConversationId)).ToListAsync(ct);
        var lastByConversation = messages
            .GroupBy(m => m.ConversationId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.CreatedAt).First());

        var items = conversations.Select(c =>
        {
            patients.TryGetValue(c.PatientId, out var patient);
            lastByConversation.TryGetValue(c.Id, out var last);
            return new
            {
                id = c.Id,
                patient = new
                {
                    waId = patient?.WaId,
                    maskedPhone = ClinicDisplay.MaskPhone(patient?.WaId),
                    name = patient?.Username ?? patient?.ProfileName,
                },
                state = c.State.ToString(),
                status = DashboardMap.Snake(c.Status),
                language = c.Language,
                lastMessage = last is null
                    ? null
                    : new { direction = DashboardMap.Snake(last.Direction), body = last.Body, at = Iso(last.CreatedAt) },
                updatedAt = Iso(c.UpdatedAt),
                displayUpdatedAt = ClinicDisplay.DateTimeAr(c.UpdatedAt, clinic),
            };
        });

        return Ok(new { page, pageSize, total, items });
    }

    // 5.2 GET /api/conversations/{id}
    [HttpGet("{id}")]
    public async Task<IActionResult> Detail(string id, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var convId))
        {
            return ApiErrors.Validation("id must be a uuid");
        }

        var conversation = await _db.Conversations.FirstOrDefaultAsync(c => c.Id == convId, ct);
        if (conversation is null)
        {
            return ApiErrors.NotFound();
        }

        var clinic = await _db.Clinics.FirstAsync(c => c.Id == conversation.ClinicId, ct);
        var patient = await _db.Patients.FirstOrDefaultAsync(p => p.Id == conversation.PatientId, ct);
        var messages = await _db.Messages.Where(m => m.ConversationId == convId).OrderBy(m => m.CreatedAt).ToListAsync(ct);
        var appointments = await _db.Appointments.Where(a => a.ConversationId == convId).OrderBy(a => a.StartsAt).ToListAsync(ct);
        var timeline = await _db.ConversationEvents.Where(e => e.ConversationId == convId).OrderBy(e => e.CreatedAt).ToListAsync(ct);

        return Ok(new
        {
            id = conversation.Id,
            patient = patient is null ? null : new
            {
                waId = patient.WaId,
                maskedPhone = ClinicDisplay.MaskPhone(patient.WaId),
                name = patient.Username ?? patient.ProfileName,
                preferredLanguage = patient.PreferredLanguage,
            },
            state = conversation.State.ToString(),
            status = DashboardMap.Snake(conversation.Status),
            language = conversation.Language,
            handoffReason = conversation.HandoffReason is null ? null : DashboardMap.Snake(conversation.HandoffReason.Value),
            messages = messages.Select(m => new
            {
                id = m.Id,
                direction = DashboardMap.Snake(m.Direction),
                type = DashboardMap.Snake(m.Type),
                body = m.Body,
                deliveryStatus = DashboardMap.Snake(m.DeliveryStatus),
                sentBy = m.Direction == MessageDirection.Out ? DashboardMap.Snake(m.SentBy) : null,
                at = Iso(m.CreatedAt),
            }),
            appointments = appointments.Select(a => new
            {
                id = a.Id,
                bookingNumber = a.BookingNumber,
                startsAt = Iso(a.StartsAt),
                displayStart = ClinicDisplay.StartLabelAr(a.StartsAt, clinic),
                status = DashboardMap.Snake(a.Status),
                calendarSync = DashboardMap.Snake(a.CalendarSync),
            }),
            timeline = timeline.Select(e => new
            {
                type = DashboardMap.Snake(e.Type),
                from = e.FromState,
                to = e.ToState,
                detail = DashboardMap.Json(e.Detail),
                at = Iso(e.CreatedAt),
            }),
        });
    }

    private static bool TryParseStatus(string? status, out ConversationStatus result)
    {
        switch (status)
        {
            case "bot": result = ConversationStatus.Bot; return true;
            case "handoff": result = ConversationStatus.Handoff; return true;
            case "closed": result = ConversationStatus.Closed; return true;
            default: result = default; return false;
        }
    }

    private static string Iso(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ");
}
