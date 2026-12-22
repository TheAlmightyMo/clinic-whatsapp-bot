using ClinicBot.Api.Dashboard;
using ClinicBot.Infrastructure;
using ClinicBot.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClinicBot.Api.Controllers;

/// <summary>Dashboard bookings list for a date window (API_CONTRACT.md 5.6).</summary>
[ApiController]
[Route("api/appointments")]
public sealed class AppointmentsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly string? _slug;

    public AppointmentsController(AppDbContext db, IOptions<BotOptions> bot)
    {
        _db = db;
        _slug = bot.Value.ClinicSlug;
    }

    // 5.6 GET /api/appointments?from=&to=  (defaults: start of today clinic-tz, +7 days)
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct = default)
    {
        var clinic = await _db.Clinics.FirstOrDefaultAsync(c => c.Slug == _slug, ct);
        if (clinic is null)
        {
            return Ok(new { items = Array.Empty<object>() });
        }

        var fromUtc = from is null ? ClinicDisplay.StartOfTodayUtc(clinic) : DateTime.SpecifyKind(from.Value, DateTimeKind.Utc);
        var toUtc = to is null ? fromUtc.AddDays(7) : DateTime.SpecifyKind(to.Value, DateTimeKind.Utc);

        var appointments = await _db.Appointments
            .Where(a => a.ClinicId == clinic.Id && a.StartsAt >= fromUtc && a.StartsAt < toUtc)
            .OrderBy(a => a.StartsAt)
            .ToListAsync(ct);

        var services = await _db.Services
            .Where(s => appointments.Select(a => a.ServiceId).Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var patients = await _db.Patients
            .Where(p => appointments.Select(a => a.PatientId).Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        var items = appointments.Select(a =>
        {
            services.TryGetValue(a.ServiceId, out var service);
            patients.TryGetValue(a.PatientId, out var patient);
            return new
            {
                id = a.Id,
                bookingNumber = a.BookingNumber,
                startsAt = Iso(a.StartsAt),
                endsAt = Iso(a.EndsAt),
                displayStart = ClinicDisplay.StartLabelAr(a.StartsAt, clinic),
                status = DashboardMap.Snake(a.Status),
                calendarSync = DashboardMap.Snake(a.CalendarSync),
                service = service is null ? null : new { code = service.Code, nameAr = service.NameAr, nameEn = service.NameEn },
                patient = new { waId = patient?.WaId, maskedPhone = ClinicDisplay.MaskPhone(patient?.WaId) },
                reminderSentAt = a.ReminderSentAt is null ? null : Iso(a.ReminderSentAt.Value),
            };
        });

        return Ok(new { items });
    }

    private static string Iso(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ");
}
