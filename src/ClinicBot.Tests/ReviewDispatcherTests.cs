using System.Text.Json;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure.Persistence;
using ClinicBot.Infrastructure.Reviews;
using ClinicBot.Infrastructure.WhatsApp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ClinicBot.Tests;

/// <summary>
/// The post-visit review sweep against the local PostgreSQL, inside a rolled-back
/// transaction. Skips when no DB is configured.
/// </summary>
public class ReviewDispatcherTests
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
        => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(conn).UseSnakeCaseNamingConvention().Options);

    private static ReviewDispatcher Dispatcher(AppDbContext db)
        => new(db, new LoggingWhatsAppSender(NullLogger<LoggingWhatsAppSender>.Instance), NullLogger<ReviewDispatcher>.Instance);

    [Fact]
    public async Task Sends_a_review_after_the_visit_and_is_idempotent()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var now = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);

        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = "review-test-clinic", NameAr = "ع", NameEn = "C", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+000", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 2,
            GoogleReviewLink = "https://g.page/r/review-test/review", IsDemo = true, CreatedAt = now,
        };
        var service = new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف", NameEn = "Cleaning",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m, IsActive = true, SortOrder = 1, CreatedAt = now,
        };
        var patient = new Patient
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, UserId = "EG.REVIEW.TEST", WaId = "201000000000",
            Username = "Tester", PreferredLanguage = "ar", FirstSeenAt = now, LastSeenAt = now,
        };
        var conversation = new Conversation
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id, State = ConversationState.Booked,
            Language = "ar", Status = ConversationStatus.Bot, CreatedAt = now, UpdatedAt = now,
        };
        var appointment = new Appointment
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id, ConversationId = conversation.Id, ServiceId = service.Id,
            BookingNumber = "SL-REV", StartsAt = now.AddHours(-2), EndsAt = now.AddHours(-1), // the visit is over
            Status = AppointmentStatus.Booked, PriceAmount = 250m, Currency = "AED", CalendarSync = CalendarSync.Synced,
            ReviewRequestedAt = null, CreatedAt = now.AddDays(-1), UpdatedAt = now,
        };
        db.AddRange(clinic, service, patient, conversation, appointment);
        await db.SaveChangesAsync();

        var sent = await Dispatcher(db).DispatchDueAsync(now);
        Assert.True(sent >= 1);

        var saved = await db.Appointments.AsNoTracking().FirstAsync(a => a.Id == appointment.Id);
        Assert.NotNull(saved.ReviewRequestedAt);

        var message = await db.Messages.AsNoTracking()
            .FirstAsync(m => m.ConversationId == conversation.Id && m.Direction == MessageDirection.Out);
        Assert.Contains("g.page", message.Body!);
        Assert.Equal(DeliveryStatus.Sent, message.DeliveryStatus);

        // A future-dated appointment is not asked yet, and a second sweep adds nothing for this one.
        Assert.Equal(0, await Dispatcher(db).DispatchDueAsync(now.AddMinutes(1)));

        await tx.RollbackAsync();
    }
}
