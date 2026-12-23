using System.Text.Json;
using ClinicBot.Domain.Calendar;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Conversation;
using ClinicBot.Domain.Messaging;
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

    private sealed class StubComposer : IReplyComposer
    {
        private readonly string? _text;
        public StubComposer(string? text) => _text = text;

        public Task<string?> ComposeAsync(ReplyFacts facts, string fallback, string language, CancellationToken ct = default)
            => Task.FromResult(_text);
    }

    /// <summary>Records calendar deletions, and can be told to fail like Google would.</summary>
    private sealed class RecordingCalendar : ICalendarService
    {
        private readonly string? _deleteError;
        public readonly List<string> Deleted = new();

        public RecordingCalendar(string? deleteError = null) => _deleteError = deleteError;

        public Task<CalendarSyncResult> CreateEventAsync(CalendarEvent calendarEvent, CancellationToken ct = default)
            => Task.FromResult(CalendarSyncResult.Synced("evt-" + calendarEvent.BookingNumber));

        public Task<CalendarSyncResult> DeleteEventAsync(string eventId, CancellationToken ct = default)
        {
            Deleted.Add(eventId);
            return Task.FromResult(_deleteError is null
                ? CalendarSyncResult.Synced(eventId)
                : CalendarSyncResult.Failed(_deleteError));
        }

        public Task<bool> IsHealthyAsync(CancellationToken ct = default) => Task.FromResult(true);
    }

    /// <summary>Captures who each message went to, so the clinic's own copy can be told
    /// apart from the patient's. Can be made to fail like the Graph API would.</summary>
    private sealed class RecordingSender : IWhatsAppSender
    {
        private readonly string? _failFor;
        public readonly List<(string Recipient, string? WaId, string Body)> Sent = new();

        public RecordingSender(string? failForRecipient = null) => _failFor = failForRecipient;

        public Task<SendResult> SendAsync(
            string recipientUserId, string? recipientWaId, OutboundMessage message, CancellationToken ct = default)
        {
            var body = message switch
            {
                TextMessage t => t.Body,
                ButtonMessage b => b.Body,
                ListMessage l => l.Body,
                _ => string.Empty,
            };

            Sent.Add((recipientUserId, recipientWaId, body));
            return Task.FromResult(_failFor is not null && recipientUserId == _failFor
                ? new SendResult(false, null, "131047")
                : new SendResult(true, "wamid.OUT." + Sent.Count, null));
        }
    }

    private static InboundProcessor Processor(
        AppDbContext db, IReplyComposer? composer = null, ICalendarService? calendar = null,
        IWhatsAppSender? sender = null, string? notifyClinicNumber = null)
        => new(
            db,
            Options.Create(new BotOptions { ClinicSlug = Slug, NotifyClinicNumber = notifyClinicNumber }),
            Options.Create(new WhatsAppOptions { PhoneNumberId = PhoneId }),
            new RuleBasedIntentInterpreter(),
            new ConversationStateMachine(new ClinicBot.Domain.Booking.SlotService()),
            sender ?? new LoggingWhatsAppSender(NullLogger<LoggingWhatsAppSender>.Instance),
            composer ?? new NullReplyComposer(), // default: the specified wording, verbatim
            calendar ?? new RecordingCalendar(),
            new ClinicBot.Domain.Booking.SlotService(),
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

    private static InboundMessage ButtonReply(string replyId, string id) => new()
    {
        PhoneNumberId = PhoneId, UserId = "EG.PROC.TEST", WaId = null,
        Username = "Proc_Tester", ProfileName = "Proc Tester", WaMessageId = id,
        Type = MessageType.Interactive, Text = null, ReplyId = replyId,
        RawPayload = "{\"type\":\"interactive\"}", Timestamp = DateTimeOffset.UtcNow,
    };

    private static InboundMessage TextMsg(string text, string id) => new()
    {
        PhoneNumberId = PhoneId, UserId = "EG.PROC.TEST", WaId = null,
        Username = "Proc_Tester", ProfileName = "Proc Tester", WaMessageId = id,
        Type = MessageType.Text, Text = text, ReplyId = null,
        RawPayload = "{\"type\":\"text\"}", Timestamp = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Confirm_writes_the_appointment_the_reminder_and_a_numbered_confirmation()
    {
        var conn = GetConnectionString();
        if (conn is null) return; // local DB not configured — skip

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();

        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = Slug, NameAr = "ع", NameEn = "C", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+000", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 2,
            IsDemo = true, CreatedAt = DateTime.UtcNow,
        };
        db.Clinics.Add(clinic);

        var service = new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف", NameEn = "Cleaning",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m,
            IsActive = true, SortOrder = 1, CreatedAt = DateTime.UtcNow,
        };
        db.Services.Add(service);

        var patient = new Patient
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, UserId = "EG.PROC.TEST", WaId = "201234567890",
            Username = "Proc_Tester", PreferredLanguage = "ar", FirstSeenAt = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow,
        };
        db.Patients.Add(patient);

        var startUtc = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(2).AddHours(8), DateTimeKind.Utc);
        var chosen = new[] { new OfferedSlot(startUtc, "السبت ١٠:٠٠", "Sat 10:00", "السبت ١٠:٠٠", "Sat 10:00") };
        var conversation = new Conversation
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id,
            State = ConversationState.AwaitingConfirm, Language = "ar", Status = ConversationStatus.Bot,
            PendingServiceId = service.Id, OfferedSlots = JsonSerializer.Serialize(chosen),
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Conversations.Add(conversation);
        await db.SaveChangesAsync();

        await Processor(db).ProcessAsync(ButtonReply("book:confirm", "wamid.CONFIRM"));

        var appointment = await db.Appointments.SingleAsync(a => a.ClinicId == clinic.Id);
        Assert.StartsWith("SL-", appointment.BookingNumber);
        Assert.Equal(AppointmentStatus.Booked, appointment.Status);
        Assert.Equal(startUtc, appointment.StartsAt);
        Assert.Equal(startUtc.AddMinutes(30), appointment.EndsAt);
        Assert.Equal(250m, appointment.PriceAmount);
        Assert.Equal("AED", appointment.Currency);

        var reminder = await db.ReminderOutbox.SingleAsync(r => r.AppointmentId == appointment.Id);
        Assert.Equal(startUtc.AddMinutes(-2), reminder.DueAt); // reminder_offset_minutes = 2

        var updated = await db.Conversations.FirstAsync(c => c.Id == conversation.Id);
        Assert.Equal(ConversationState.Booked, updated.State);

        var confirmation = await db.Messages.FirstAsync(
            m => m.ConversationId == conversation.Id && m.Direction == MessageDirection.Out);
        Assert.Contains(appointment.BookingNumber, confirmation.Body!);
        Assert.DoesNotContain("{booking_number}", confirmation.Body!); // placeholder was filled

        Assert.Equal(1, await db.ConversationEvents.CountAsync(
            e => e.ConversationId == conversation.Id && e.Type == ConversationEventType.Booking));

        // T20: the confirmation told the patient to type "موعدي" — it must now find this booking.
        await Processor(db).ProcessAsync(TextMsg("موعدي", "wamid.MINE"));
        Assert.True(await db.Messages.AnyAsync(m =>
            m.ConversationId == conversation.Id && m.Direction == MessageDirection.Out &&
            m.Body!.Contains("أقرب موعد") && m.Body.Contains(appointment.BookingNumber)));

        await tx.RollbackAsync();
    }

    /// <summary>
    /// The exact sequence from the phone: book a slot, cancel it, then ask "حجزت؟".
    /// The cancelled booking must be gone from the row AND from the lookup — it must
    /// never come back as "أقرب موعد ليك".
    /// </summary>
    [Fact]
    public async Task Book_then_cancel_then_ask_never_returns_the_cancelled_booking()
    {
        var conn = GetConnectionString();
        if (conn is null) return; // local DB not configured — skip

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();

        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = Slug, NameAr = "ع", NameEn = "C", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+000", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 2,
            IsDemo = true, CreatedAt = DateTime.UtcNow,
        };
        db.Clinics.Add(clinic);

        var service = new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف", NameEn = "Cleaning",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m,
            IsActive = true, SortOrder = 1, CreatedAt = DateTime.UtcNow,
        };
        db.Services.Add(service);

        var patient = new Patient
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, UserId = "EG.PROC.TEST", WaId = "201234567890",
            Username = "Proc_Tester", PreferredLanguage = "ar", FirstSeenAt = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow,
        };
        db.Patients.Add(patient);

        var startUtc = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(2).AddHours(8), DateTimeKind.Utc);
        var chosen = new[] { new OfferedSlot(startUtc, "السبت ١٠:٠٠", "Sat 10:00", "السبت ١٠:٠٠", "Sat 10:00") };
        var conversation = new Conversation
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id,
            State = ConversationState.AwaitingConfirm, Language = "ar", Status = ConversationStatus.Bot,
            PendingServiceId = service.Id, OfferedSlots = JsonSerializer.Serialize(chosen),
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Conversations.Add(conversation);
        await db.SaveChangesAsync();

        // 1. book
        await Processor(db).ProcessAsync(ButtonReply("book:confirm", "wamid.SEQ1"));
        var appointment = await db.Appointments.SingleAsync(a => a.ClinicId == clinic.Id);
        Assert.Equal(AppointmentStatus.Booked, appointment.Status);

        // 2. cancel — the reply must name the booking, not claim "no booking"
        await Processor(db).ProcessAsync(TextMsg("الغي الحجز", "wamid.SEQ2"));
        await db.Entry(appointment).ReloadAsync();
        Assert.Equal(AppointmentStatus.Cancelled, appointment.Status);
        var cancelReply = await db.Messages
            .Where(m => m.ConversationId == conversation.Id && m.Direction == MessageDirection.Out)
            .OrderByDescending(m => m.CreatedAt).Select(m => m.Body).FirstAsync();
        Assert.Contains(appointment.BookingNumber, cancelReply!);

        // its reminder must not fire for a cancelled visit
        Assert.False(await db.ReminderOutbox.AnyAsync(r => r.AppointmentId == appointment.Id && r.ProcessedAt == null));

        // 3. "حجزت؟" must say there is none, never the cancelled row
        await Processor(db).ProcessAsync(TextMsg("موعدي", "wamid.SEQ3"));
        var lookupReply = await db.Messages
            .Where(m => m.ConversationId == conversation.Id && m.Direction == MessageDirection.Out)
            .OrderByDescending(m => m.CreatedAt).Select(m => m.Body).FirstAsync();
        Assert.Equal(ClinicBot.Domain.Messaging.BotMessages.Get("my_appointment_none", "ar"), lookupReply);
        Assert.DoesNotContain(appointment.BookingNumber, lookupReply!);

        await tx.RollbackAsync();
    }

    /// <summary>
    /// Cancelling removes the clinic's calendar event, so the slot does not stay blocked
    /// and get double-booked. When Google fails, the cancellation still stands locally
    /// and the failure is recorded.
    /// </summary>
    [Theory]
    [InlineData(null)]                 // Google accepts the delete
    [InlineData("calendar unreachable")] // Google fails
    public async Task Cancelling_removes_the_calendar_event_and_stands_even_if_that_fails(string? deleteError)
    {
        var conn = GetConnectionString();
        if (conn is null) return; // local DB not configured — skip

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();

        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = Slug, NameAr = "ع", NameEn = "C", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+000", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 2,
            IsDemo = true, CreatedAt = DateTime.UtcNow,
        };
        db.Clinics.Add(clinic);

        var service = new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف", NameEn = "Cleaning",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m,
            IsActive = true, SortOrder = 1, CreatedAt = DateTime.UtcNow,
        };
        db.Services.Add(service);

        var patient = new Patient
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, UserId = "EG.PROC.TEST", WaId = "201234567890",
            Username = "Proc_Tester", PreferredLanguage = "ar", FirstSeenAt = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow,
        };
        db.Patients.Add(patient);

        var conversation = new Conversation
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id,
            State = ConversationState.Booked, Language = "ar", Status = ConversationStatus.Bot,
            PendingServiceId = service.Id, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Conversations.Add(conversation);

        var startUtc = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(2).AddHours(8), DateTimeKind.Utc);
        var appointment = new Appointment
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id, ConversationId = conversation.Id,
            ServiceId = service.Id, BookingNumber = "SL-9001", StartsAt = startUtc, EndsAt = startUtc.AddMinutes(30),
            Status = AppointmentStatus.Booked, PriceAmount = 250m, Currency = "AED",
            GoogleEventId = "evt-SL-9001", CalendarSync = CalendarSync.Synced,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();

        var calendar = new RecordingCalendar(deleteError);
        await Processor(db, calendar: calendar).ProcessAsync(TextMsg("الغي الحجز", "wamid.CAL1"));
        await db.Entry(appointment).ReloadAsync();

        Assert.Equal("evt-SL-9001", Assert.Single(calendar.Deleted)); // the event was removed
        Assert.Equal(AppointmentStatus.Cancelled, appointment.Status); // cancellation stands either way

        if (deleteError is null)
        {
            Assert.Null(appointment.GoogleEventId);
            Assert.Equal(CalendarSync.Synced, appointment.CalendarSync);
            Assert.Null(appointment.CalendarError);
        }
        else
        {
            Assert.Equal(CalendarSync.Failed, appointment.CalendarSync);
            Assert.Equal(deleteError, appointment.CalendarError); // recorded for a retry
        }

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task A_composed_reply_replaces_the_botmessages_wording_on_the_wire()
    {
        var conn = GetConnectionString();
        if (conn is null) return; // local DB not configured — skip

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();

        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = Slug, NameAr = "ع", NameEn = "C", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+000", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 2,
            IsDemo = true, CreatedAt = DateTime.UtcNow,
        };
        db.Clinics.Add(clinic);

        var service = new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف", NameEn = "Cleaning",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m,
            IsActive = true, SortOrder = 1, CreatedAt = DateTime.UtcNow,
        };
        db.Services.Add(service);

        var patient = new Patient
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, UserId = "EG.PROC.TEST", WaId = "201234567890",
            Username = "Proc_Tester", PreferredLanguage = "ar", FirstSeenAt = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow,
        };
        db.Patients.Add(patient);

        var startUtc = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(2).AddHours(8), DateTimeKind.Utc);
        var chosen = new[] { new OfferedSlot(startUtc, "السبت ١٠:٠٠", "Sat 10:00", "السبت ١٠:٠٠", "Sat 10:00") };
        var conversation = new Conversation
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id,
            State = ConversationState.AwaitingConfirm, Language = "ar", Status = ConversationStatus.Bot,
            PendingServiceId = service.Id, OfferedSlots = JsonSerializer.Serialize(chosen),
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Conversations.Add(conversation);
        await db.SaveChangesAsync();

        const string Composed = "تمام، الحجز اتأكد.";
        await Processor(db, new StubComposer(Composed)).ProcessAsync(ButtonReply("book:confirm", "wamid.COMPOSE"));

        var sent = await db.Messages
            .Where(m => m.ConversationId == conversation.Id && m.Direction == MessageDirection.Out)
            .OrderBy(m => m.CreatedAt).Select(m => m.Body).FirstAsync();
        Assert.Equal(Composed, sent);

        // The booking itself is unaffected by the wording.
        Assert.Equal(1, await db.Appointments.CountAsync(a => a.ClinicId == clinic.Id));

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task The_same_reply_is_never_sent_twice_in_a_row()
    {
        var conn = GetConnectionString();
        if (conn is null) return; // local DB not configured — skip

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();

        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = Slug, NameAr = "ع", NameEn = "C", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+000", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 2,
            IsDemo = true, CreatedAt = DateTime.UtcNow,
        };
        db.Clinics.Add(clinic);

        var service = new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف", NameEn = "Cleaning",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m,
            IsActive = true, SortOrder = 1, CreatedAt = DateTime.UtcNow,
        };
        db.Services.Add(service);

        var patient = new Patient
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, UserId = "EG.PROC.TEST", WaId = "201234567890",
            Username = "Proc_Tester", PreferredLanguage = "ar", FirstSeenAt = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow,
        };
        db.Patients.Add(patient);

        var startUtc = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(2).AddHours(8), DateTimeKind.Utc);
        var chosen = new[] { new OfferedSlot(startUtc, "السبت ١٠:٠٠", "Sat 10:00", "السبت ١٠:٠٠", "Sat 10:00") };
        var conversation = new Conversation
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id,
            State = ConversationState.AwaitingConfirm, Language = "ar", Status = ConversationStatus.Bot,
            PendingServiceId = service.Id, OfferedSlots = JsonSerializer.Serialize(chosen),
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Conversations.Add(conversation);
        await db.SaveChangesAsync();

        // Two different unrecognized messages both plan the same "options" reply. The
        // repeat must not be sent — but the turn must not end in silence either, so a
        // different fallback goes out instead (instinct #7).
        await Processor(db).ProcessAsync(TextMsg("ممم", "wamid.DUP1"));
        await Processor(db).ProcessAsync(TextMsg("ااا", "wamid.DUP2"));

        var outbound = await db.Messages
            .Where(m => m.ConversationId == conversation.Id && m.Direction == MessageDirection.Out)
            .OrderBy(m => m.CreatedAt).Select(m => m.Body).ToListAsync();
        Assert.Equal(2, outbound.Count);                                   // never silent
        Assert.NotEqual(outbound[0], outbound[1]);                         // never a repeat
        Assert.Equal(BotMessages.Get("still_here", "ar"), outbound[1]);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task No_phone_on_file_asks_for_the_number_then_books_when_it_is_sent()
    {
        var conn = GetConnectionString();
        if (conn is null) return; // local DB not configured — skip

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();

        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = Slug, NameAr = "ع", NameEn = "C", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+000", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 2,
            IsDemo = true, CreatedAt = DateTime.UtcNow,
        };
        db.Clinics.Add(clinic);

        var service = new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف", NameEn = "Cleaning",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m,
            IsActive = true, SortOrder = 1, CreatedAt = DateTime.UtcNow,
        };
        db.Services.Add(service);

        // No phone from the webhook (new privacy identity): WaId is null. The UserId
        // must match the one the ButtonReply/TextMsg helpers send ("EG.PROC.TEST").
        var patient = new Patient
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, UserId = "EG.PROC.TEST", Username = "Proc_Tester",
            PreferredLanguage = "ar", FirstSeenAt = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow,
        };
        db.Patients.Add(patient);

        var startUtc = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(2).AddHours(8), DateTimeKind.Utc);
        var chosen = new[] { new OfferedSlot(startUtc, "السبت ١٠:٠٠", "Sat 10:00", "السبت ١٠:٠٠", "Sat 10:00") };
        var conversation = new Conversation
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id,
            State = ConversationState.AwaitingConfirm, Language = "ar", Status = ConversationStatus.Bot,
            PendingServiceId = service.Id, OfferedSlots = JsonSerializer.Serialize(chosen),
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Conversations.Add(conversation);
        await db.SaveChangesAsync();

        // Confirm with no phone on file -> the bot asks, nothing is booked yet.
        await Processor(db).ProcessAsync(ButtonReply("book:confirm", "wamid.NOPHONE1"));
        Assert.Equal(0, await db.Appointments.CountAsync(a => a.ClinicId == clinic.Id));
        var asked = await db.Messages
            .Where(m => m.ConversationId == conversation.Id && m.Direction == MessageDirection.Out)
            .OrderByDescending(m => m.CreatedAt).FirstAsync();
        Assert.Equal(ClinicBot.Domain.Messaging.BotMessages.Get("ask_phone", "ar"), asked.Body);

        // The patient sends the number -> it is stored and the booking completes.
        await Processor(db).ProcessAsync(TextMsg("201234567890", "wamid.NOPHONE2"));
        var appointment = await db.Appointments.SingleAsync(a => a.ClinicId == clinic.Id);
        Assert.Equal(AppointmentStatus.Booked, appointment.Status);
        Assert.Equal("201234567890", (await db.Patients.FirstAsync(p => p.Id == patient.Id)).WaId);

        await tx.RollbackAsync();
    }

    // --- the clinic's own copy, and the slot race ---

    private sealed record Fixture(Clinic Clinic, Service Service, Patient Patient, Conversation Conversation, DateTime StartUtc);

    /// <summary>A patient one tap away from a booking: the slot is already chosen and the
    /// conversation is waiting on the confirmation.</summary>
    private static async Task<Fixture> ReadyToConfirmAsync(AppDbContext db)
    {
        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = Slug, NameAr = "ع", NameEn = "C", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+000", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 2,
            IsDemo = true, CreatedAt = DateTime.UtcNow,
        };
        db.Clinics.Add(clinic);

        var service = new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف", NameEn = "Cleaning",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m,
            IsActive = true, SortOrder = 1, CreatedAt = DateTime.UtcNow,
        };
        db.Services.Add(service);

        // Open every day, so the replacement offer always has somewhere to go.
        for (short day = 0; day < 7; day++)
        {
            db.WorkingHours.Add(new WorkingHour
            {
                Id = Guid.NewGuid(), ClinicId = clinic.Id, DayOfWeek = day, IsClosed = false,
                OpensAt = new TimeOnly(9, 0), ClosesAt = new TimeOnly(18, 0),
            });
        }

        var patient = new Patient
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, UserId = "EG.PROC.TEST", WaId = "201234567890",
            Username = "Proc_Tester", ProfileName = "Proc Tester", PreferredLanguage = "ar",
            FirstSeenAt = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow,
        };
        db.Patients.Add(patient);

        // Two days out at 10:00 Dubai: inside working hours and past the lead window.
        var startUtc = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(2).AddHours(6), DateTimeKind.Utc);
        var chosen = new[] { new OfferedSlot(startUtc, "١٠:٠٠", "10:00", "١٠:٠٠", "10:00") };
        var conversation = new Conversation
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id,
            State = ConversationState.AwaitingConfirm, Language = "ar", Status = ConversationStatus.Bot,
            PendingServiceId = service.Id, OfferedSlots = JsonSerializer.Serialize(chosen),
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Conversations.Add(conversation);
        await db.SaveChangesAsync();

        return new Fixture(clinic, service, patient, conversation, startUtc);
    }

    private const string ClinicNumber = "97141234567";

    [Fact]
    public async Task A_booking_tells_the_clinic_on_its_own_number()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await ReadyToConfirmAsync(db);

        var sender = new RecordingSender();
        await Processor(db, sender: sender, notifyClinicNumber: ClinicNumber)
            .ProcessAsync(ButtonReply("book:confirm", "wamid.NOTIFY1"));

        var appointment = await db.Appointments.SingleAsync(a => a.ClinicId == f.Clinic.Id);

        // The patient's confirmation AND the clinic's copy, to different recipients.
        var toClinic = Assert.Single(sender.Sent.Where(s => s.Recipient == ClinicNumber));
        Assert.Contains(appointment.BookingNumber, toClinic.Body);
        Assert.Contains("تنظيف", toClinic.Body);
        Assert.Contains("Proc Tester", toClinic.Body);
        Assert.Contains(sender.Sent, s => s.Recipient == f.Patient.UserId); // the patient still got theirs

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task A_handoff_tells_the_clinic_on_its_own_number()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await ReadyToConfirmAsync(db);

        var sender = new RecordingSender();
        // A medical question: the bot promises the patient that the team will reply.
        await Processor(db, sender: sender, notifyClinicNumber: ClinicNumber)
            .ProcessAsync(TextMsg("عندي ألم، محتاج مضاد حيوي؟", "wamid.NOTIFY2"));

        Assert.Equal(ConversationStatus.Handoff,
            (await db.Conversations.FirstAsync(c => c.Id == f.Conversation.Id)).Status);

        var toClinic = Assert.Single(sender.Sent.Where(s => s.Recipient == ClinicNumber));
        Assert.Contains("Proc Tester", toClinic.Body);
        Assert.Contains("مضاد حيوي", toClinic.Body); // the clinic sees what was actually asked

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task No_clinic_number_configured_sends_the_clinic_nothing()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await ReadyToConfirmAsync(db);

        var sender = new RecordingSender();
        await Processor(db, sender: sender).ProcessAsync(ButtonReply("book:confirm", "wamid.NOTIFY3"));

        Assert.NotEmpty(await db.Appointments.Where(a => a.ClinicId == f.Clinic.Id).ToListAsync());
        Assert.All(sender.Sent, s => Assert.Equal(f.Patient.UserId, s.Recipient));

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task A_failed_clinic_notification_never_costs_the_patient_their_booking()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await ReadyToConfirmAsync(db);

        // The clinic's number is outside the 24-hour window, so Meta refuses that send.
        var sender = new RecordingSender(failForRecipient: ClinicNumber);
        await Processor(db, sender: sender, notifyClinicNumber: ClinicNumber)
            .ProcessAsync(ButtonReply("book:confirm", "wamid.NOTIFY4"));

        var appointment = await db.Appointments.SingleAsync(a => a.ClinicId == f.Clinic.Id);
        Assert.Equal(AppointmentStatus.Booked, appointment.Status);
        var confirmation = await db.Messages.FirstAsync(
            m => m.ConversationId == f.Conversation.Id && m.Direction == MessageDirection.Out);
        Assert.Contains(appointment.BookingNumber, confirmation.Body!);

        await tx.RollbackAsync();
    }

    /// <summary>
    /// THE RULE, on the cancellation path: the bot says "booking SL-xxxx is cancelled",
    /// which is a claim about a committed row. The row must already read Cancelled by the
    /// time that message goes out — a patient told their booking is gone while it is still
    /// live is the same failure as a confirmation for a booking that was never written.
    /// </summary>
    [Fact]
    public async Task The_cancellation_is_committed_before_the_patient_is_told()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await ReadyToConfirmAsync(db);

        await Processor(db).ProcessAsync(ButtonReply("book:confirm", "wamid.RULE1"));
        var appointment = await db.Appointments.SingleAsync(a => a.ClinicId == f.Clinic.Id);

        // The status is read from the database at the moment the send happens, so the
        // assertion is about ordering, not about the final state.
        AppointmentStatus? statusWhenTold = null;
        var sender = new InspectingSender(body =>
        {
            if (body.Contains(appointment.BookingNumber, StringComparison.Ordinal)
                && body.Contains("تم إلغاء حجزك", StringComparison.Ordinal))
            {
                statusWhenTold = db.Appointments.AsNoTracking().Single(a => a.Id == appointment.Id).Status;
            }
        });

        await Processor(db, sender: sender).ProcessAsync(TextMsg("الغي الحجز", "wamid.RULE2"));

        Assert.Equal(AppointmentStatus.Cancelled, statusWhenTold); // already cancelled when claimed
        Assert.Equal(AppointmentStatus.Cancelled,
            (await db.Appointments.AsNoTracking().FirstAsync(a => a.Id == appointment.Id)).Status);

        await tx.RollbackAsync();
    }

    /// <summary>
    /// Book, then reschedule. Exactly ONE live booking may exist afterwards and the old
    /// slot must be free again — a patient holding two appointments holds two slots and
    /// gets two reminders, and turns up for whichever they remember. Found by the random
    /// walk (I1), not by anyone writing this scenario down.
    /// </summary>
    [Fact]
    public async Task Rescheduling_releases_the_previous_booking_and_frees_its_slot()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await ReadyToConfirmAsync(db);

        var calendar = new RecordingCalendar();
        await Processor(db, calendar: calendar).ProcessAsync(ButtonReply("book:confirm", "wamid.RB1"));
        var first = await db.Appointments.AsNoTracking().SingleAsync(a => a.ClinicId == f.Clinic.Id);
        Assert.Equal(AppointmentStatus.Booked, first.Status);

        // Give it a calendar event, as the sync worker would, so the release has one to remove.
        (await db.Appointments.FirstAsync(a => a.Id == first.Id)).GoogleEventId = "evt-" + first.BookingNumber;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // Reschedule: ask for a different time, take the first offer, confirm it.
        await Processor(db, calendar: calendar).ProcessAsync(TextMsg("عايز اغير الميعاد", "wamid.RB2"));
        await Processor(db, calendar: calendar).ProcessAsync(ButtonReply("slot:1", "wamid.RB3"));
        await Processor(db, calendar: calendar).ProcessAsync(ButtonReply("book:confirm", "wamid.RB4"));
        db.ChangeTracker.Clear();

        var all = await db.Appointments.AsNoTracking().Where(a => a.ClinicId == f.Clinic.Id).ToListAsync();
        var liveNow = all.Where(a => a.Status == AppointmentStatus.Booked).ToList();

        // Exactly one live booking, and it is not the original.
        var only = Assert.Single(liveNow);
        Assert.NotEqual(first.Id, only.Id);
        Assert.NotEqual(first.StartsAt, only.StartsAt);

        // The old one is cancelled, its slot is free, its reminder is stopped and its
        // calendar event is gone.
        var old = all.Single(a => a.Id == first.Id);
        Assert.Equal(AppointmentStatus.Cancelled, old.Status);
        Assert.DoesNotContain(all, a => a.Status == AppointmentStatus.Booked && a.StartsAt == first.StartsAt);
        Assert.False(await db.ReminderOutbox.AsNoTracking()
            .AnyAsync(r => r.AppointmentId == first.Id && r.ProcessedAt == null));
        Assert.Contains("evt-" + first.BookingNumber, calendar.Deleted);
        Assert.Null(old.GoogleEventId);

        // And the patient was told the old time is no longer held.
        var confirmation = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == f.Conversation.Id && m.Direction == MessageDirection.Out)
            .OrderByDescending(m => m.CreatedAt).FirstAsync();
        Assert.Contains(first.BookingNumber, confirmation.Body!);
        Assert.Contains("مابقاش محجوز", confirmation.Body!);

        await tx.RollbackAsync();
    }

    /// <summary>
    /// The booking number must not be derived from the rows. Counting them is a
    /// read-then-write: two patients booking different times at the same instant compute
    /// the same number, the unique index refuses the loser, and that turn ends in
    /// silence. Deleting a row is the deterministic stand-in for that race — under
    /// counting the next booking reuses the number, under a sequence it cannot.
    /// </summary>
    [Fact]
    public async Task Booking_numbers_never_repeat_even_when_the_rows_change_underneath()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await ReadyToConfirmAsync(db);
        var chosen = f.Conversation.OfferedSlots!;

        await Processor(db).ProcessAsync(ButtonReply("book:confirm", "wamid.SEQ1"));
        var first = (await db.Appointments.AsNoTracking().SingleAsync(a => a.ClinicId == f.Clinic.Id)).BookingNumber;

        // Take the row away entirely, so a count-based number would start over.
        await db.Database.ExecuteSqlRawAsync(
            "DELETE FROM reminder_outbox WHERE appointment_id IN (SELECT id FROM appointments WHERE clinic_id = {0})",
            f.Clinic.Id);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM appointments WHERE clinic_id = {0}", f.Clinic.Id);
        db.ChangeTracker.Clear();

        var conversation = await db.Conversations.FirstAsync(c => c.Id == f.Conversation.Id);
        conversation.State = ConversationState.AwaitingConfirm;
        conversation.OfferedSlots = chosen;
        conversation.PendingServiceId = f.Service.Id;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await Processor(db).ProcessAsync(ButtonReply("book:confirm", "wamid.SEQ2"));
        var second = (await db.Appointments.AsNoTracking().SingleAsync(a => a.ClinicId == f.Clinic.Id)).BookingNumber;

        Assert.NotEqual(first, second);
        Assert.True(
            int.Parse(second["SL-".Length..]) > int.Parse(first["SL-".Length..]),
            $"{second} should come after {first}: the number must advance, not be recomputed");

        await tx.RollbackAsync();
    }

    /// <summary>Lets a test look at the database at the exact moment a message is sent.</summary>
    private sealed class InspectingSender : IWhatsAppSender
    {
        private readonly Action<string> _onSend;
        public InspectingSender(Action<string> onSend) => _onSend = onSend;

        public Task<SendResult> SendAsync(
            string recipientUserId, string? recipientWaId, OutboundMessage message, CancellationToken ct = default)
        {
            _onSend(message switch
            {
                TextMessage t => t.Body,
                ButtonMessage b => b.Body,
                ListMessage l => l.Body,
                _ => string.Empty,
            });

            return Task.FromResult(new SendResult(true, "wamid.INSPECT", null));
        }
    }

    /// <summary>
    /// THE RACE. Another patient takes the slot between the availability read and the
    /// write, so the unique index refuses the row. The loser must be told the time was
    /// just taken and offered real alternatives — never silence, and never a confirmation
    /// for a booking that was never saved.
    /// </summary>
    [Fact]
    public async Task Losing_the_slot_race_tells_the_patient_instead_of_confirming_nothing()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await ReadyToConfirmAsync(db);

        // The competing booking appears only once, and only after the processor has read
        // availability — which is exactly when a real race happens.
        var raced = false;
        db.SavingChanges += (_, _) =>
        {
            if (raced)
            {
                return;
            }

            raced = true;
            db.Database.ExecuteSqlRaw(
                """
                INSERT INTO appointments
                    (id, clinic_id, patient_id, conversation_id, service_id, booking_number,
                     starts_at, ends_at, status, price_amount, currency, calendar_sync, created_at, updated_at)
                VALUES
                    ({0}, {1}, {2}, {3}, {4}, 'SL-RACE', {5}, {6}, 'booked', 250, 'AED', 'pending', now(), now())
                """,
                Guid.NewGuid(), f.Clinic.Id, f.Patient.Id, f.Conversation.Id, f.Service.Id,
                f.StartUtc, f.StartUtc.AddMinutes(30));
        };

        var sender = new RecordingSender();
        await Processor(db, sender: sender).ProcessAsync(ButtonReply("book:confirm", "wamid.RACE"));

        Assert.True(raced, "the competing booking was never inserted");

        // The winner's row is the only one at that time; the loser got no appointment.
        var atThatTime = await db.Appointments
            .Where(a => a.ClinicId == f.Clinic.Id && a.StartsAt == f.StartUtc).ToListAsync();
        Assert.Equal("SL-RACE", Assert.Single(atThatTime).BookingNumber);
        Assert.Empty(await db.ReminderOutbox.Where(r => r.AppointmentId != atThatTime[0].Id).ToListAsync());

        // And the loser was told, with fresh slots to pick from — not silence.
        var reply = Assert.Single(sender.Sent);
        Assert.Contains(BotMessages.Get("slot_taken", "ar"), reply.Body); // after the "يا {name}" prefix
        Assert.DoesNotContain("تم تأكيد حجزك", reply.Body);

        var after = await db.Conversations.FirstAsync(c => c.Id == f.Conversation.Id);
        Assert.Equal(ConversationState.AwaitingSlot, after.State);

        await tx.RollbackAsync();
    }
}
