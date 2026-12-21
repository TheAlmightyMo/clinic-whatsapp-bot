using System.Text.Json;
using ClinicBot.Domain.Common;
using ClinicBot.Domain.Entities;
using ClinicBot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ClinicBot.Infrastructure.Seeding;

/// <summary>
/// Loads the demo clinic, services and working hours from a JSON data file
/// (DATA_MODEL.md section 5). Idempotent: if the clinic slug already exists it
/// does nothing. The data lives in Seeding/clinic-seed.json, not in code, so the
/// demo can be changed by editing data. No HasData (relative dates aren't
/// computable there); no fake conversations.
/// </summary>
public sealed class DemoSeeder
{
    public const string SeedFileName = "clinic-seed.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly AppDbContext _db;
    private readonly ILogger<DemoSeeder> _logger;

    public DemoSeeder(AppDbContext db, ILogger<DemoSeeder> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>Reads the seed file from the app's base directory and applies it.</summary>
    public async Task SeedAsync(CancellationToken ct = default)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Seeding", SeedFileName);
        if (!File.Exists(path))
        {
            _logger.LogWarning("Seed file not found at {Path}; skipping seed", path);
            return;
        }

        var json = await File.ReadAllTextAsync(path, ct);
        await SeedFromJsonAsync(json, ct);
    }

    /// <summary>Applies seed data from a JSON string (used by tests too).</summary>
    public async Task SeedFromJsonAsync(string json, CancellationToken ct = default)
    {
        SeedRoot? root;
        try
        {
            root = JsonSerializer.Deserialize<SeedRoot>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Seed file is not valid JSON; skipping seed");
            return;
        }

        if (root?.Clinic is null || string.IsNullOrWhiteSpace(root.Clinic.Slug))
        {
            _logger.LogWarning("Seed data has no clinic; skipping seed");
            return;
        }

        var slug = root.Clinic.Slug;
        if (await _db.Clinics.AnyAsync(c => c.Slug == slug, ct))
        {
            _logger.LogInformation("Clinic '{Slug}' already seeded; nothing to do", slug);
            return;
        }

        var now = DateTimeOffset.UtcNow.UtcDateTime;

        var clinic = root.Clinic;
        clinic.Id = UuidV7.NewGuid();
        clinic.CreatedAt = now;
        _db.Clinics.Add(clinic);

        foreach (var service in root.Services ?? [])
        {
            service.Id = UuidV7.NewGuid();
            service.ClinicId = clinic.Id;
            service.CreatedAt = now;
            _db.Services.Add(service);
        }

        foreach (var hours in root.WorkingHours ?? [])
        {
            hours.Id = UuidV7.NewGuid();
            hours.ClinicId = clinic.Id;
            _db.WorkingHours.Add(hours);
        }

        await _db.SaveChangesAsync(ct);
        _logger.LogInformation(
            "Seeded clinic '{Slug}' with {Services} services and {Hours} working-hour rows",
            slug, root.Services?.Count ?? 0, root.WorkingHours?.Count ?? 0);
    }

    // The data shape; the actual values live in the JSON file.
    private sealed class SeedRoot
    {
        public Clinic? Clinic { get; set; }
        public List<Service>? Services { get; set; }
        public List<WorkingHour>? WorkingHours { get; set; }
    }
}
