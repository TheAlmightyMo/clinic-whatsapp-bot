using ClinicBot.Api.Dashboard;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure;
using ClinicBot.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClinicBot.Api.Controllers;

/// <summary>Headline numbers for the dashboard (API_CONTRACT.md section 6).</summary>
[ApiController]
[Route("api/summary")]
public sealed class SummaryController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly string? _slug;

    public SummaryController(AppDbContext db, IOptions<BotOptions> bot)
    {
        _db = db;
        _slug = bot.Value.ClinicSlug;
    }

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct = default)
    {
        var clinic = await _db.Clinics.FirstOrDefaultAsync(c => c.Slug == _slug, ct);
        if (clinic is null)
        {
            return Ok(new { conversationsToday = 0, bookingsToday = 0, handoffs = 0, avgFirstResponseMs = 0L });
        }

        var since = ClinicDisplay.StartOfTodayUtc(clinic);

        var conversationsToday = await _db.Conversations
            .CountAsync(c => c.ClinicId == clinic.Id && c.CreatedAt >= since, ct);
        var bookingsToday = await _db.Appointments
            .CountAsync(a => a.ClinicId == clinic.Id && a.Status == AppointmentStatus.Booked && a.CreatedAt >= since, ct);
        var handoffs = await _db.Conversations
            .CountAsync(c => c.ClinicId == clinic.Id && c.Status == ConversationStatus.Handoff, ct);

        // Average first-response time: first outbound minus first inbound, per conversation.
        var convIds = await _db.Conversations.Where(c => c.ClinicId == clinic.Id).Select(c => c.Id).ToListAsync(ct);
        var messages = await _db.Messages
            .Where(m => convIds.Contains(m.ConversationId))
            .Select(m => new { m.ConversationId, m.Direction, m.CreatedAt })
            .ToListAsync(ct);

        var responseMs = messages
            .GroupBy(m => m.ConversationId)
            .Select(g => new
            {
                FirstIn = g.Where(x => x.Direction == MessageDirection.In).Select(x => (DateTime?)x.CreatedAt).Min(),
                FirstOut = g.Where(x => x.Direction == MessageDirection.Out).Select(x => (DateTime?)x.CreatedAt).Min(),
            })
            .Where(x => x.FirstIn.HasValue && x.FirstOut.HasValue && x.FirstOut >= x.FirstIn)
            .Select(x => (x.FirstOut!.Value - x.FirstIn!.Value).TotalMilliseconds)
            .ToList();

        var avgFirstResponseMs = responseMs.Count == 0 ? 0L : (long)responseMs.Average();

        return Ok(new { conversationsToday, bookingsToday, handoffs, avgFirstResponseMs });
    }
}
