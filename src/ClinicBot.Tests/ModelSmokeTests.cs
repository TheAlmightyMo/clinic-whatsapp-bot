using ClinicBot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClinicBot.Tests;

/// <summary>
/// Session 1 sanity: the model builds with every configuration applied and maps
/// exactly the ten tables from DATA_MODEL.md. This does not touch a database —
/// building the model is offline. Behavioural tests arrive in later sessions.
/// </summary>
public class ModelSmokeTests
{
    private static AppDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=clinicbot;Username=postgres")
            .UseSnakeCaseNamingConvention()
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public void Model_maps_the_ten_tables()
    {
        using var context = NewContext();

        var tables = context.Model.GetEntityTypes()
            .Select(e => e.GetTableName())
            .Where(name => name is not null)
            .ToHashSet();

        string[] expected =
        {
            "clinics",
            "working_hours",
            "services",
            "patients",
            "conversations",
            "messages",
            "appointments",
            "reminder_outbox",
            "webhook_events",
            "conversation_events"
        };

        Assert.All(expected, name => Assert.Contains(name, tables));
        Assert.Equal(expected.Length, tables.Count);
    }
}
