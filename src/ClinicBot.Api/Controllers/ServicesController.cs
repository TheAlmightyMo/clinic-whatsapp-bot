using ClinicBot.Infrastructure;
using ClinicBot.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClinicBot.Api.Controllers;

/// <summary>The clinic's service list for the dashboard (API_CONTRACT.md 5.7).</summary>
[ApiController]
[Route("api/services")]
public sealed class ServicesController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly string? _slug;

    public ServicesController(AppDbContext db, IOptions<BotOptions> bot)
    {
        _db = db;
        _slug = bot.Value.ClinicSlug;
    }

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct = default)
    {
        var clinic = await _db.Clinics.FirstOrDefaultAsync(c => c.Slug == _slug, ct);
        if (clinic is null)
        {
            return Ok(new { items = Array.Empty<object>() });
        }

        var services = await _db.Services
            .Where(s => s.ClinicId == clinic.Id)
            .OrderBy(s => s.SortOrder)
            .Select(s => new
            {
                code = s.Code,
                nameAr = s.NameAr,
                nameEn = s.NameEn,
                durationMinutes = s.DurationMinutes,
                priceAmount = s.PriceAmount,
                currency = clinic.Currency,
                isActive = s.IsActive,
            })
            .ToListAsync(ct);

        return Ok(new { items = services });
    }
}
