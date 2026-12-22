using ClinicBot.Api.Dashboard;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure;
using ClinicBot.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClinicBot.Api.Controllers;

/// <summary>Dashboard conversation views (API_CONTRACT.md 5.1, 5.2). Read-only.</summary>
[ApiController]
[Route("api/conversations")]
public sealed class ConversationsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly string? _slug;

    public ConversationsController(AppDbContext db, IOptions<BotOptions> bot)
    {
        _db = db;
        _slug = bot.Value.ClinicSlug;
    }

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
