using System.Runtime.CompilerServices;
using System.Text.Json;
using ClinicBot.Api.Controllers;
using ClinicBot.Api.Dashboard;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure;
using ClinicBot.Domain.Messaging;
using ClinicBot.Infrastructure.Calendar;
using ClinicBot.Infrastructure.Persistence;
using ClinicBot.Infrastructure.Queue;
using ClinicBot.Infrastructure.WhatsApp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClinicBot.Tests;

/// <summary>
/// Dashboard endpoints against the local PostgreSQL, inside a rolled-back transaction.
/// A unique clinic slug isolates each run from other data. Skips when no DB.
/// </summary>
public class DashboardTests
{
    private const string Slug = "dash-test-clinic";
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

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

    private static IOptions<BotOptions> Bot() => Options.Create(new BotOptions { ClinicSlug = Slug });

    private static ConversationsController Convos(AppDbContext db, IWhatsAppSender? sender = null)
        => new(db, sender ?? new LoggingWhatsAppSender(NullLogger<LoggingWhatsAppSender>.Instance), Bot());

    private sealed class FailingSender : IWhatsAppSender
    {
        public Task<SendResult> SendAsync(string userId, string? waId, OutboundMessage message, CancellationToken ct = default)
            => Task.FromResult(new SendResult(false, null, "131030"));
    }

    private static JsonElement Body(IActionResult result)
        => JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<ObjectResult>(result).Value, Json);

    private static int Status(IActionResult result) => Assert.IsAssignableFrom<ObjectResult>(result).StatusCode ?? 0;

    [Fact]
    public async Task Handoff_moves_bot_to_handoff_and_is_idempotent()
    {
        var conn = GetConnectionString();
        if (conn is null) return;
        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var seed = await SeedAsync(db, DateTime.UtcNow);

        var body = Body(await Convos(db).Handoff(seed.ConversationId.ToString(), new ConversationsController.HandoffRequest("patient_request")));
        Assert.Equal("handoff", body.GetProperty("status").GetString());
        Assert.Equal("Handoff", body.GetProperty("state").GetString());
        Assert.NotEqual(JsonValueKind.Null, body.GetProperty("handoffAt").ValueKind);

        var again = Body(await Convos(db).Handoff(seed.ConversationId.ToString(), null)); // idempotent
        Assert.Equal("handoff", again.GetProperty("status").GetString());

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Handoff_on_closed_is_422()
    {
        var conn = GetConnectionString();
        if (conn is null) return;
        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var seed = await SeedAsync(db, DateTime.UtcNow, ConversationStatus.Closed);
        Assert.Equal(422, Status(await Convos(db).Handoff(seed.ConversationId.ToString(), null)));
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Reply_needs_handoff_then_sends_and_stores_as_agent()
    {
        var conn = GetConnectionString();
        if (conn is null) return;
        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var seed = await SeedAsync(db, DateTime.UtcNow); // status = bot

        Assert.Equal(422, Status(await Convos(db).Reply(seed.ConversationId.ToString(), new ConversationsController.ReplyRequest("hi"))));

        await Convos(db).Handoff(seed.ConversationId.ToString(), null);
        var body = Body(await Convos(db).Reply(seed.ConversationId.ToString(), new ConversationsController.ReplyRequest("أهلاً، معك سارة")));
        Assert.Equal("sent", body.GetProperty("deliveryStatus").GetString());

        var msg = await db.Messages.AsNoTracking()
            .FirstAsync(m => m.ConversationId == seed.ConversationId && m.SentBy == SentBy.Agent);
        Assert.Equal("أهلاً، معك سارة", msg.Body);
        Assert.Equal(MessageDirection.Out, msg.Direction);
        Assert.True(await db.ConversationEvents.AnyAsync(e => e.ConversationId == seed.ConversationId && e.Type == ConversationEventType.AgentReply));

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Reply_meta_failure_is_502_and_stores_failed()
    {
        var conn = GetConnectionString();
        if (conn is null) return;
        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var seed = await SeedAsync(db, DateTime.UtcNow, ConversationStatus.Handoff);

        Assert.Equal(502, Status(await Convos(db, new FailingSender()).Reply(seed.ConversationId.ToString(), new ConversationsController.ReplyRequest("hi"))));
        var msg = await db.Messages.AsNoTracking().FirstAsync(m => m.ConversationId == seed.ConversationId && m.SentBy == SentBy.Agent);
        Assert.Equal(DeliveryStatus.Failed, msg.DeliveryStatus);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Resume_bot_needs_handoff_and_returns_to_awaiting_service()
    {
        var conn = GetConnectionString();
        if (conn is null) return;
        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var seed = await SeedAsync(db, DateTime.UtcNow); // bot

        Assert.Equal(422, Status(await Convos(db).ResumeBot(seed.ConversationId.ToString())));

        await Convos(db).Handoff(seed.ConversationId.ToString(), null);
        var body = Body(await Convos(db).ResumeBot(seed.ConversationId.ToString()));
        Assert.Equal("bot", body.GetProperty("status").GetString());
        Assert.Equal("AwaitingService", body.GetProperty("state").GetString());

        await tx.RollbackAsync();
    }

    private sealed record Seeded(Guid ClinicId, Guid ConversationId);

    private static async Task<Seeded> SeedAsync(AppDbContext db, DateTime now, ConversationStatus status = ConversationStatus.Bot)
    {
        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = Slug, NameAr = "سمايل", NameEn = "SmileLine", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+971 4 123 4567", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 2, IsDemo = true, CreatedAt = now,
        };
        var service = new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف الأسنان", NameEn = "Scaling & polishing",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m, IsActive = true, SortOrder = 1, CreatedAt = now,
        };
        var patient = new Patient
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, UserId = "EG.DASH.TEST", WaId = "201000000000",
            Username = "Mahmood", PreferredLanguage = "ar", FirstSeenAt = now, LastSeenAt = now,
        };
        var conversation = new Conversation
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id, State = ConversationState.Booked,
            Language = "ar", Status = status, HandoffReason = status == ConversationStatus.Handoff ? HandoffReason.PatientRequest : null,
            CreatedAt = now, UpdatedAt = now,
        };
        var startUtc = DateTime.SpecifyKind(now.Date.AddDays(1).AddHours(6), DateTimeKind.Utc);
        var appointment = new Appointment
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id, ConversationId = conversation.Id,
            ServiceId = service.Id, BookingNumber = "SL-DASH", StartsAt = startUtc, EndsAt = startUtc.AddMinutes(30),
            Status = AppointmentStatus.Booked, PriceAmount = 250m, Currency = "AED", CalendarSync = CalendarSync.Synced,
            GoogleEventId = "evt-1", ReminderSentAt = null, CreatedAt = now, UpdatedAt = now,
        };
        db.AddRange(clinic, service, patient, conversation, appointment);
        db.Messages.Add(new Message
        {
            Id = Guid.NewGuid(), ConversationId = conversation.Id, Direction = MessageDirection.In, Type = MessageType.Text,
            Body = "مرحبا", DeliveryStatus = DeliveryStatus.Read, SentBy = SentBy.Bot, CreatedAt = now,
        });
        db.Messages.Add(new Message
        {
            Id = Guid.NewGuid(), ConversationId = conversation.Id, Direction = MessageDirection.Out, Type = MessageType.Interactive,
            Body = "اختر الخدمة", DeliveryStatus = DeliveryStatus.Sent, SentBy = SentBy.Bot, CreatedAt = now.AddSeconds(1),
        });
        db.ConversationEvents.Add(new ConversationEvent
        {
            Id = Guid.NewGuid(), ConversationId = conversation.Id, Type = ConversationEventType.StateTransition,
            FromState = "New", ToState = "AwaitingService", CreatedAt = now,
        });
        await db.SaveChangesAsync();
        return new Seeded(clinic.Id, conversation.Id);
    }

    [Fact]
    public async Task Conversations_list_shows_the_seeded_conversation_with_masked_phone()
    {
        var conn = GetConnectionString();
        if (conn is null) return;
        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var seed = await SeedAsync(db, DateTime.UtcNow);

        var body = Body(await Convos(db).List(null));

        Assert.Equal(1, body.GetProperty("total").GetInt32()); // slug isolates to this clinic
        var item = body.GetProperty("items")[0];
        Assert.Equal("Booked", item.GetProperty("state").GetString());
        Assert.Equal("bot", item.GetProperty("status").GetString());
        Assert.StartsWith("+", item.GetProperty("patient").GetProperty("maskedPhone").GetString());
        Assert.Contains("••••", item.GetProperty("patient").GetProperty("maskedPhone").GetString());
        Assert.Equal("اختر الخدمة", item.GetProperty("lastMessage").GetProperty("body").GetString());

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Conversation_detail_returns_messages_timeline_and_appointments()
    {
        var conn = GetConnectionString();
        if (conn is null) return;
        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var seed = await SeedAsync(db, DateTime.UtcNow);

        var body = Body(await Convos(db).Detail(seed.ConversationId.ToString()));

        var messages = body.GetProperty("messages");
        Assert.Equal(2, messages.GetArrayLength());
        Assert.Equal("in", messages[0].GetProperty("direction").GetString());
        Assert.Equal("out", messages[1].GetProperty("direction").GetString());
        Assert.Equal("bot", messages[1].GetProperty("sentBy").GetString());
        Assert.Equal(1, body.GetProperty("appointments").GetArrayLength());
        Assert.Equal("SL-DASH", body.GetProperty("appointments")[0].GetProperty("bookingNumber").GetString());
        var tl = body.GetProperty("timeline")[0];
        Assert.Equal("state_transition", tl.GetProperty("type").GetString());
        Assert.Equal("AwaitingService", tl.GetProperty("to").GetString());

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Conversation_detail_404_and_400()
    {
        var conn = GetConnectionString();
        if (conn is null) return;
        await using var db = NewContext(conn);
        var controller = Convos(db);

        Assert.Equal(404, Assert.IsAssignableFrom<ObjectResult>(await controller.Detail(Guid.NewGuid().ToString())).StatusCode);
        Assert.Equal(400, Assert.IsAssignableFrom<ObjectResult>(await controller.Detail("not-a-guid")).StatusCode);
    }

    [Fact]
    public async Task Appointments_and_services_list()
    {
        var conn = GetConnectionString();
        if (conn is null) return;
        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        await SeedAsync(db, DateTime.UtcNow);

        var appts = Body(await new AppointmentsController(db, Bot()).List(null, null));
        var a = appts.GetProperty("items")[0];
        Assert.Equal("SL-DASH", a.GetProperty("bookingNumber").GetString());
        Assert.Equal("synced", a.GetProperty("calendarSync").GetString());
        Assert.Equal("cleaning", a.GetProperty("service").GetProperty("code").GetString());

        var svcs = Body(await new ServicesController(db, Bot()).List());
        Assert.Equal("cleaning", svcs.GetProperty("items")[0].GetProperty("code").GetString());
        Assert.Equal("AED", svcs.GetProperty("items")[0].GetProperty("currency").GetString());

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Summary_counts_today()
    {
        var conn = GetConnectionString();
        if (conn is null) return;
        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        await SeedAsync(db, DateTime.UtcNow, ConversationStatus.Handoff);

        var body = Body(await new SummaryController(db, Bot()).Get());
        Assert.Equal(1, body.GetProperty("conversationsToday").GetInt32());
        Assert.Equal(1, body.GetProperty("bookingsToday").GetInt32());
        Assert.Equal(1, body.GetProperty("handoffs").GetInt32());
        Assert.True(body.GetProperty("avgFirstResponseMs").GetInt64() >= 0);

        await tx.RollbackAsync();
    }

    private sealed class FakeQueue : IInboundQueue
    {
        public int Count => 0;
        public ValueTask EnqueueAsync(InboundMessage message, CancellationToken ct = default) => ValueTask.CompletedTask;
        public async IAsyncEnumerable<InboundMessage> ReadAllAsync([EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            yield break;
        }
    }

    [Fact]
    public async Task Health_reports_ok_when_db_and_calendar_are_up()
    {
        var conn = GetConnectionString();
        if (conn is null) return;
        await using var db = NewContext(conn);

        var controller = new HealthController(db, new NullCalendarService(NullLogger<NullCalendarService>.Instance), new FakeQueue());
        var body = Body(await controller.Get());

        Assert.Equal("ok", body.GetProperty("status").GetString());
        Assert.True(body.GetProperty("db").GetBoolean());
        Assert.True(body.GetProperty("calendar").GetBoolean());
        Assert.Equal("1.0.0", body.GetProperty("version").GetString());
    }

    [Fact]
    public async Task Demo_key_middleware_blocks_api_without_the_key_and_passes_with_it()
    {
        var options = Options.Create(new DashboardOptions { ApiKey = "the-key" });

        var blocked = new DefaultHttpContext();
        blocked.Request.Path = "/api/conversations";
        var reached = false;
        await new DemoKeyMiddleware(_ => { reached = true; return Task.CompletedTask; }, options).InvokeAsync(blocked);
        Assert.False(reached);
        Assert.Equal(401, blocked.Response.StatusCode);

        var allowed = new DefaultHttpContext();
        allowed.Request.Path = "/api/conversations";
        allowed.Request.Headers["X-Demo-Key"] = "the-key";
        var passed = false;
        await new DemoKeyMiddleware(_ => { passed = true; return Task.CompletedTask; }, options).InvokeAsync(allowed);
        Assert.True(passed);

        // /health is not under /api — always open.
        var open = new DefaultHttpContext();
        open.Request.Path = "/health";
        var healthReached = false;
        await new DemoKeyMiddleware(_ => { healthReached = true; return Task.CompletedTask; }, options).InvokeAsync(open);
        Assert.True(healthReached);
    }
}
