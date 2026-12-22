using System.Text.Json;
using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Calendar;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure.Calendar;
using ClinicBot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ClinicBot.Tests;

/// <summary>
/// Integration test for the Google Calendar sweep against the local PostgreSQL, inside
/// a rolled-back transaction. A fake ICalendarService stands in for Google. Skips when
/// the connection string isn't configured.
/// </summary>
public class CalendarDispatcherTests
{
    private sealed class FakeCalendar : ICalendarService
    {
        private readonly CalendarSyncResult _result;
        public readonly List<CalendarEvent> Events = new();
        public readonly List<string> Deleted = new();

        public FakeCalendar(CalendarSyncResult result) => _result = result;

        public Task<CalendarSyncResult> CreateEventAsync(CalendarEvent calendarEvent, CancellationToken ct = default)
        {
            Events.Add(calendarEvent);
            return Task.FromResult(_result);
        }

        public Task<CalendarSyncResult> DeleteEventAsync(string eventId, CancellationToken ct = default)
        {
            Deleted.Add(eventId);
            return Task.FromResult(_result);
        }

        public Task<bool> IsHealthyAsync(CancellationToken ct = default) => Task.FromResult(true);
    }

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

    private static async Task<(Guid ApptId, Guid ConvId)> SeedBookingAsync(AppDbContext db, DateTime now)
    {
        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = "calendar-test-clinic", NameAr = "ع", NameEn = "C", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+000", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 2, IsDemo = true, CreatedAt = now,
        };
        var service = new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف", NameEn = "Cleaning",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m, IsActive = true, SortOrder = 1, CreatedAt = now,
        };
        var patient = new Patient
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, UserId = "EG.CAL.TEST", WaId = "201000000000",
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
            ServiceId = service.Id, BookingNumber = "SL-CAL", StartsAt = startUtc, EndsAt = startUtc.AddMinutes(30),
            Status = AppointmentStatus.Booked, PriceAmount = 250m, Currency = "AED",
            CalendarSync = CalendarSync.Pending, GoogleEventId = null, CreatedAt = now, UpdatedAt = now,
        };
        db.AddRange(clinic, service, patient, conversation, appointment);
        await db.SaveChangesAsync();
        return (appointment.Id, conversation.Id);
    }

    private static CalendarDispatcher Dispatcher(AppDbContext db, ICalendarService calendar)
        => new(db, calendar, new SlotService(), NullLogger<CalendarDispatcher>.Instance);

    [Fact]
    public async Task Pending_booking_is_synced_and_stamped_with_the_event_id()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var now = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
        var (apptId, convId) = await SeedBookingAsync(db, now);

        var calendar = new FakeCalendar(CalendarSyncResult.Synced("google-event-123"));
        var synced = await Dispatcher(db, calendar).DispatchPendingAsync(now);

        Assert.True(synced >= 1); // this booking, plus any other pending ones already in the dev DB
        Assert.Contains(calendar.Events, e => e.BookingNumber == "SL-CAL" && e.Description.Contains("SL-CAL"));

        var appt = await db.Appointments.AsNoTracking().FirstAsync(a => a.Id == apptId);
        Assert.Equal(CalendarSync.Synced, appt.CalendarSync);
        Assert.Equal("google-event-123", appt.GoogleEventId);
        Assert.Null(appt.CalendarError);

        var evt = await db.ConversationEvents.AsNoTracking()
            .FirstAsync(e => e.ConversationId == convId && e.Type == ConversationEventType.Calendar);
        Assert.Contains("synced", evt.Detail!);
        Assert.Contains("google-event-123", evt.Detail!);

        // A second sweep finds nothing (already synced, has an event id).
        Assert.Equal(0, await Dispatcher(db, calendar).DispatchPendingAsync(now));

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Google_failure_marks_failed_but_keeps_the_booking()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var now = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
        var (apptId, convId) = await SeedBookingAsync(db, now);

        var synced = await Dispatcher(db, new FakeCalendar(CalendarSyncResult.Failed("403 insufficientPermissions")))
            .DispatchPendingAsync(now);

        Assert.Equal(0, synced);

        var appt = await db.Appointments.AsNoTracking().FirstAsync(a => a.Id == apptId);
        Assert.Equal(AppointmentStatus.Booked, appt.Status);             // booking stands (AC-03.3)
        Assert.Equal(CalendarSync.Failed, appt.CalendarSync);
        Assert.Null(appt.GoogleEventId);
        Assert.Contains("403", appt.CalendarError!);

        var evt = await db.ConversationEvents.AsNoTracking()
            .FirstAsync(e => e.ConversationId == convId && e.Type == ConversationEventType.Calendar);
        Assert.Contains("failed", evt.Detail!);

        await tx.RollbackAsync();
    }

    // --- the retry sweep: a stale calendar event is a double-booked slot ---

    [Fact]
    public async Task A_failed_create_is_retried_and_repaired()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var now = DateTime.UtcNow;
        var (apptId, _) = await SeedBookingAsync(db, now);

        // first sweep fails
        await Dispatcher(db, new FakeCalendar(CalendarSyncResult.Failed("boom"))).DispatchPendingAsync(now);
        var appointment = await db.Appointments.FirstAsync(a => a.Id == apptId);
        Assert.Equal(CalendarSync.Failed, appointment.CalendarSync);

        // the retry sweep puts it right
        var repaired = await Dispatcher(db, new FakeCalendar(CalendarSyncResult.Synced("evt-1"))).RetryFailedAsync(now);
        await db.Entry(appointment).ReloadAsync();

        Assert.Equal(1, repaired);
        Assert.Equal(CalendarSync.Synced, appointment.CalendarSync);
        Assert.Equal("evt-1", appointment.GoogleEventId);
        Assert.Null(appointment.CalendarError);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task A_failed_delete_on_a_cancelled_booking_is_retried()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var now = DateTime.UtcNow;
        var (apptId, _) = await SeedBookingAsync(db, now);

        // a cancelled booking whose event deletion failed earlier
        var appointment = await db.Appointments.FirstAsync(a => a.Id == apptId);
        appointment.Status = AppointmentStatus.Cancelled;
        appointment.GoogleEventId = "evt-stale";
        appointment.CalendarSync = CalendarSync.Failed;
        appointment.CalendarError = "calendar unreachable";
        await db.SaveChangesAsync();

        var calendar = new FakeCalendar(CalendarSyncResult.Synced("evt-stale"));
        var repaired = await Dispatcher(db, calendar).RetryFailedAsync(now);
        await db.Entry(appointment).ReloadAsync();

        Assert.Equal(1, repaired);
        Assert.Equal("evt-stale", Assert.Single(calendar.Deleted)); // the stale event is gone
        Assert.Null(appointment.GoogleEventId);
        Assert.Equal(CalendarSync.Synced, appointment.CalendarSync);
        Assert.Equal(AppointmentStatus.Cancelled, appointment.Status); // still cancelled

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Retrying_gives_up_after_three_attempts_and_stops()
    {
        var conn = GetConnectionString();
        if (conn is null) return;

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();
        var now = DateTime.UtcNow;
        var (apptId, _) = await SeedBookingAsync(db, now);

        var appointment = await db.Appointments.FirstAsync(a => a.Id == apptId);
        appointment.Status = AppointmentStatus.Cancelled;
        appointment.GoogleEventId = "evt-stale";
        appointment.CalendarSync = CalendarSync.Failed;
        appointment.CalendarError = "calendar unreachable";
        await db.SaveChangesAsync();

        var calendar = new FakeCalendar(CalendarSyncResult.Failed("still unreachable"));
        for (var i = 0; i < 5; i++) // sweep more times than the bound
        {
            await Dispatcher(db, calendar).RetryFailedAsync(now);
        }

        await db.Entry(appointment).ReloadAsync();
        Assert.Equal(CalendarSync.Failed, appointment.CalendarSync);
        Assert.StartsWith("gave up after 3", appointment.CalendarError);
        Assert.Equal(3, calendar.Deleted.Count); // bounded: it stopped trying
        Assert.Equal(AppointmentStatus.Cancelled, appointment.Status);

        await tx.RollbackAsync();
    }
}
