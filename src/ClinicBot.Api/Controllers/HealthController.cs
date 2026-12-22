using ClinicBot.Domain.Calendar;
using ClinicBot.Infrastructure.Persistence;
using ClinicBot.Infrastructure.Queue;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClinicBot.Api.Controllers;

/// <summary>
/// Liveness/health (API_CONTRACT.md 5.8): db ping + a cached calendar check + queue
/// depth. 200 with status "ok" or "degraded"; 503 only when the database is down.
/// Public — no X-Demo-Key (it is not under /api).
/// </summary>
[ApiController]
[Route("health")]
public sealed class HealthController : ControllerBase
{
    private const string Version = "1.0.0";

    private readonly AppDbContext _db;
    private readonly ICalendarService _calendar;
    private readonly IInboundQueue _queue;

    public HealthController(AppDbContext db, ICalendarService calendar, IInboundQueue queue)
    {
        _db = db;
        _calendar = calendar;
        _queue = queue;
    }

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct = default)
    {
        bool db;
        try
        {
            db = await _db.Database.CanConnectAsync(ct);
        }
        catch
        {
            db = false;
        }

        bool calendar;
        try
        {
            calendar = await _calendar.IsHealthyAsync(ct);
        }
        catch
        {
            calendar = false;
        }

        var payload = new
        {
            status = db && calendar ? "ok" : "degraded",
            db,
            calendar,
            queueDepth = _queue.Count,
            version = Version,
        };

        return db ? Ok(payload) : StatusCode(StatusCodes.Status503ServiceUnavailable, payload);
    }
}
