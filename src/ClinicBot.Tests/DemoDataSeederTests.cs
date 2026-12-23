using System.Text.Json;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure;
using ClinicBot.Infrastructure.Persistence;
using ClinicBot.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClinicBot.Tests;

/// <summary>
/// The demo-scenario seeder against the local PostgreSQL, inside a rolled-back
/// transaction. A unique slug isolates it. Skips when no DB is configured.
/// </summary>
public class DemoDataSeederTests
{
    private const string Slug = "demo-data-test-clinic";

    private static string? GetConnectionString()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "UserSecrets", "clinicbot-api", "secrets.json");
        if (!File.Exists(path)) return null;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.TryGetProperty("ConnectionStrings:Postgres", out var c) ? c.GetString() : null;
    }

    private static AppDbContext NewContext(string conn)
        => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(conn).UseSnakeCaseNamingConvention().Options);

    [Fact]
    public async Task Seeds_booked_and_handoff_scenarios_idempotently()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var now = DateTime.UtcNow;

        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = Slug, NameAr = "سمايل", NameEn = "SmileLine", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+971 4 123 4567", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 2, IsDemo = true, CreatedAt = now,
        };
        db.Clinics.Add(clinic);
        db.Services.Add(new Service { Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "whitening", NameAr = "تبييض", NameEn = "Whitening", DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 60, PriceAmount = 900m, IsActive = true, SortOrder = 2, CreatedAt = now });
        db.Services.Add(new Service { Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف", NameEn = "Cleaning", DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m, IsActive = true, SortOrder = 1, CreatedAt = now });

        // Open Saturday to Thursday, closed Friday (5) — the real clinic's week, so the
        // guard has something to validate against.
        foreach (short day in new short[] { 0, 1, 2, 3, 4, 6 })
        {
            db.WorkingHours.Add(new WorkingHour
            {
                Id = Guid.NewGuid(), ClinicId = clinic.Id, DayOfWeek = day, IsClosed = false,
                OpensAt = new TimeOnly(9, 0), ClosesAt = new TimeOnly(18, 0),
            });
        }

        db.WorkingHours.Add(new WorkingHour { Id = Guid.NewGuid(), ClinicId = clinic.Id, DayOfWeek = 5, IsClosed = true });
        await db.SaveChangesAsync();

        var seeder = new DemoDataSeeder(db, Options.Create(new BotOptions { ClinicSlug = Slug }), NullLogger<DemoDataSeeder>.Instance);
        await seeder.SeedAsync();

        var appts = await db.Appointments.AsNoTracking().Where(a => a.ClinicId == clinic.Id).ToListAsync();
        Assert.Equal(2, appts.Count);
        Assert.Contains(appts, a => a.BookingNumber == "SL-1001");
        Assert.Contains(appts, a => a.BookingNumber == "SL-1002");
        Assert.All(appts, a => Assert.Equal(CalendarSync.Synced, a.CalendarSync));
        Assert.All(appts, a => Assert.True(a.StartsAt > now)); // future bookings

        // THE GUARD: no seeded appointment may fall on a closed day or outside working
        // hours. An impossible appointment is what gets noticed on camera.
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dubai");
        foreach (var a in appts)
        {
            var startLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(a.StartsAt, DateTimeKind.Utc), tz);
            var endLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(a.EndsAt, DateTimeKind.Utc), tz);
            Assert.NotEqual(DayOfWeek.Friday, startLocal.DayOfWeek);          // the closed day
            Assert.True(startLocal.TimeOfDay >= new TimeSpan(9, 0, 0), $"{a.BookingNumber} starts before opening");
            Assert.True(endLocal.TimeOfDay <= new TimeSpan(18, 0, 0), $"{a.BookingNumber} ends after closing");
            Assert.Equal(0, startLocal.Minute % clinic.SlotMinutes);          // on the slot grid
            Assert.Equal(startLocal.Date, endLocal.Date);                      // never spans midnight
        }

        // And the two never overlap each other.
        var ordered = appts.OrderBy(a => a.StartsAt).ToList();
        Assert.True(ordered[0].EndsAt <= ordered[1].StartsAt, "the two demo bookings overlap");

        var convos = await db.Conversations.AsNoTracking().Where(c => c.ClinicId == clinic.Id).ToListAsync();
        Assert.Equal(3, convos.Count);
        Assert.Contains(convos, c => c.Status == ConversationStatus.Handoff && c.HandoffReason == HandoffReason.MedicalQuestion);
        Assert.Contains(convos, c => c.State == ConversationState.Booked);

        var convIds = convos.Select(c => c.Id).ToList();
        Assert.True(await db.Messages.AnyAsync(m => convIds.Contains(m.ConversationId)));
        Assert.True(await db.ConversationEvents.AnyAsync(e => e.Type == ConversationEventType.Booking && convIds.Contains(e.ConversationId)));
        Assert.True(await db.ConversationEvents.AnyAsync(e => e.Type == ConversationEventType.Handoff && convIds.Contains(e.ConversationId)));

        // Idempotent: a second run adds nothing.
        await seeder.SeedAsync();
        Assert.Equal(2, await db.Appointments.CountAsync(a => a.ClinicId == clinic.Id));
        Assert.Equal(3, await db.Conversations.CountAsync(c => c.ClinicId == clinic.Id));

        await tx.RollbackAsync();
    }
}
