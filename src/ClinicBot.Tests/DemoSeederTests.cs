using System.Text.Json;
using ClinicBot.Infrastructure.Persistence;
using ClinicBot.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ClinicBot.Tests;

/// <summary>
/// Loads the real seed file against the local PostgreSQL inside a rolled-back
/// transaction. Skips (no-op) when the connection string isn't configured.
/// </summary>
public class DemoSeederTests
{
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
        => new(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(conn)
            .UseSnakeCaseNamingConvention()
            .Options);

    [Fact]
    public async Task Seeds_clinic_services_and_hours_with_video_prices_and_is_idempotent()
    {
        var conn = GetConnectionString();
        if (conn is null) return; // local DB not configured — skip

        var seedPath = Path.Combine(AppContext.BaseDirectory, "Seeding", "clinic-seed.json");
        Assert.True(File.Exists(seedPath), "seed file should be copied to the test output");
        var json = await File.ReadAllTextAsync(seedPath);

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();

        var seeder = new DemoSeeder(db, NullLogger<DemoSeeder>.Instance);
        await seeder.SeedFromJsonAsync(json);
        await seeder.SeedFromJsonAsync(json); // second run must be a no-op

        var clinic = await db.Clinics.SingleAsync(c => c.Slug == "smileline-dubai");
        Assert.Equal("SmileLine Dental Clinic", clinic.NameEn);
        Assert.Equal("Asia/Dubai", clinic.Timezone);

        Assert.Equal(8, await db.Services.CountAsync(s => s.ClinicId == clinic.Id));
        Assert.Equal(7, await db.WorkingHours.CountAsync(w => w.ClinicId == clinic.Id));

        // Prices shown in DEMO_SCRIPT.md must match the seed.
        Assert.Equal(250m, (await db.Services.SingleAsync(s => s.ClinicId == clinic.Id && s.Code == "cleaning")).PriceAmount);
        Assert.Equal(900m, (await db.Services.SingleAsync(s => s.ClinicId == clinic.Id && s.Code == "whitening")).PriceAmount);

        // Friday (5) closed; Saturday (6) open.
        Assert.True((await db.WorkingHours.SingleAsync(w => w.ClinicId == clinic.Id && w.DayOfWeek == 5)).IsClosed);
        Assert.False((await db.WorkingHours.SingleAsync(w => w.ClinicId == clinic.Id && w.DayOfWeek == 6)).IsClosed);

        await tx.RollbackAsync();
    }
}
