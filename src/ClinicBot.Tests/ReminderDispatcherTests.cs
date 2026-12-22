using System.Text.Json;
using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure.Persistence;
using ClinicBot.Infrastructure.Reminders;
using ClinicBot.Infrastructure.WhatsApp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ClinicBot.Tests;

/// <summary>
/// Integration test for the reminder sweep against the local PostgreSQL, inside a
/// rolled-back transaction. Skips (no-op) when the connection string isn't configured.
/// </summary>
public class ReminderDispatcherTests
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
            .UseNpgsql(conn).UseSnakeCaseNamingConvention().Options);

    private static ReminderDispatcher Dispatcher(AppDbContext db)
        => new(db, new LoggingWhatsAppSender(NullLogger<LoggingWhatsAppSender>.Instance),
            new SlotService(), NullLogger<ReminderDispatcher>.Instance);

    [Fact]
    public async Task Due_reminder_is_sent_marked_processed_and_stamps_the_appointment()
    {
        var conn = GetConnectionString();
        if (conn is null) return; // local DB not configured — skip

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();

        var now = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = "reminder-test-clinic", NameAr = "ع", NameEn = "C", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+000", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 2,
            IsDemo = true, CreatedAt = now,
        };
        var service = new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف الأسنان", NameEn = "Cleaning",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m,
            IsActive = true, SortOrder = 1, CreatedAt = now,
        };
        var patient = new Patient
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, UserId = "EG.REMINDER.TEST", WaId = "201000000000",
            Username = "Tester", PreferredLanguage = "ar", FirstSeenAt = now, LastSeenAt = now,
        };
        var conversation = new Conversation
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id,
            State = ConversationState.Booked, Language = "ar", Status = ConversationStatus.Bot, CreatedAt = now, UpdatedAt = now,
        };
        var startUtc = DateTime.SpecifyKind(now.Date.AddDays(1).AddHours(6), DateTimeKind.Utc);
        var appointment = new Appointment
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id, ConversationId = conversation.Id,
            ServiceId = service.Id, BookingNumber = "SL-TEST", StartsAt = startUtc, EndsAt = startUtc.AddMinutes(30),
            Status = AppointmentStatus.Booked, PriceAmount = 250m, Currency = "AED",
            CalendarSync = CalendarSync.Pending, CreatedAt = now, UpdatedAt = now,
        };
        var reminder = new ReminderOutbox
        {
            Id = Guid.NewGuid(), AppointmentId = appointment.Id, DueAt = now.AddMinutes(-1), CreatedAt = now,
        };
        db.AddRange(clinic, service, patient, conversation, appointment, reminder);
        await db.SaveChangesAsync();

        var sent = await Dispatcher(db).DispatchDueAsync(now);

        Assert.Equal(1, sent);

        var savedReminder = await db.ReminderOutbox.AsNoTracking().FirstAsync(r => r.Id == reminder.Id);
        Assert.NotNull(savedReminder.ProcessedAt);
        Assert.Equal(1, savedReminder.Attempts);

        var savedAppointment = await db.Appointments.AsNoTracking().FirstAsync(a => a.Id == appointment.Id);
        Assert.NotNull(savedAppointment.ReminderSentAt);

        var message = await db.Messages.AsNoTracking()
            .FirstAsync(m => m.ConversationId == conversation.Id && m.Direction == MessageDirection.Out);
        Assert.Equal(DeliveryStatus.Sent, message.DeliveryStatus);
        Assert.Contains("تنظيف الأسنان", message.Body!);  // service name
        Assert.Contains("دبي", message.Body!);            // clinic address
        Assert.Contains("🦷", message.Body!);              // the reminder header

        // A second sweep must not send it again (idempotent on processed_at).
        Assert.Equal(0, await Dispatcher(db).DispatchDueAsync(now.AddMinutes(1)));

        await tx.RollbackAsync();
    }
}
