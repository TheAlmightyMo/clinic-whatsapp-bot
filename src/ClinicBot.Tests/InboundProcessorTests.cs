using System.Text.Json;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Conversation;
using ClinicBot.Infrastructure;
using ClinicBot.Infrastructure.Persistence;
using ClinicBot.Infrastructure.Queue;
using ClinicBot.Infrastructure.WhatsApp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClinicBot.Tests;

/// <summary>
/// Integration test against the local PostgreSQL the API uses; every change runs
/// inside a transaction that is rolled back, so the dev database is left clean.
/// Skips (no-op) when the connection string isn't configured locally.
/// </summary>
public class InboundProcessorTests
{
    private const string PhoneId = "1427853883755148";
    private const string Slug = "proc-test-clinic";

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

    private static InboundMessage Message(string id = "wamid.PROC_TEST") => new()
    {
        PhoneNumberId = PhoneId,
        UserId = "EG.PROC.TEST",
        WaId = null,
        Username = "Proc_Tester",
        ProfileName = "Proc Tester",
        WaMessageId = id,
        Type = MessageType.Text,
        Text = "hello",
        RawPayload = "{\"type\":\"text\",\"text\":{\"body\":\"hello\"}}",
        Timestamp = DateTimeOffset.UtcNow,
    };

    private static InboundProcessor Processor(AppDbContext db)
        => new(
            db,
            Options.Create(new BotOptions { ClinicSlug = Slug }),
            Options.Create(new WhatsAppOptions { PhoneNumberId = PhoneId }),
            new RuleBasedIntentInterpreter(),
            new ConversationStateMachine(new ClinicBot.Domain.Booking.SlotService()),
            new LoggingWhatsAppSender(NullLogger<LoggingWhatsAppSender>.Instance),
            NullLogger<InboundProcessor>.Instance);

    [Fact]
    public async Task New_message_creates_patient_conversation_message_and_is_idempotent()
    {
        var conn = GetConnectionString();
        if (conn is null) return; // local DB not configured — skip

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();

        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = Slug, NameAr = "ع", NameEn = "C", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+000", AddressAr = "a", AddressEn = "a",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 1440,
            IsDemo = true, CreatedAt = DateTime.UtcNow,
        };
        db.Clinics.Add(clinic);
        await db.SaveChangesAsync();

        var processor = Processor(db);
        await processor.ProcessAsync(Message());
        await processor.ProcessAsync(Message()); // same wa_message_id -> must not duplicate

        Assert.Equal(1, await db.Patients.CountAsync(p => p.ClinicId == clinic.Id));
        Assert.Equal(1, await db.Conversations.CountAsync(c => c.ClinicId == clinic.Id));
        Assert.Equal(1, await db.Messages.CountAsync(m => m.WaMessageId == "wamid.PROC_TEST"));

        var patient = await db.Patients.FirstAsync(p => p.ClinicId == clinic.Id);
        Assert.Equal("EG.PROC.TEST", patient.UserId);
        Assert.Null(patient.WaId);
        Assert.Equal("Proc_Tester", patient.Username);

        var conversation = await db.Conversations.FirstAsync(c => c.ClinicId == clinic.Id);
        Assert.Equal(ConversationState.AwaitingService, conversation.State); // T1 ran
        Assert.Equal(ConversationStatus.Bot, conversation.Status);

        // The bot replied once; the duplicate delivery did not add a second reply.
        Assert.Equal(1, await db.Messages.CountAsync(
            m => m.ConversationId == conversation.Id && m.Direction == MessageDirection.Out));

        await tx.RollbackAsync();
    }
}
