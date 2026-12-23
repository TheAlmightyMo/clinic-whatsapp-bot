using System.Text.Json;
using ClinicBot.Domain.Common;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClinicBot.Infrastructure.Seeding;

/// <summary>
/// Seeds lifelike demo scenarios so the dashboard is never empty on camera (DATA_MODEL.md
/// section 5): a couple of fake patients, a completed booking with its full timeline, a
/// conversation handed off to the team (shows the reply box), and two future bookings.
/// Idempotent — it skips if the demo bookings are already present — and the fake patients
/// use Meta test numbers, never real ones.
/// </summary>
public sealed class DemoDataSeeder
{
    private readonly AppDbContext _db;
    private readonly string _slug;
    private readonly ILogger<DemoDataSeeder> _logger;

    public DemoDataSeeder(AppDbContext db, IOptions<BotOptions> bot, ILogger<DemoDataSeeder> logger)
    {
        _db = db;
        _slug = bot.Value.ClinicSlug ?? string.Empty;
        _logger = logger;
    }

    public async Task SeedAsync(CancellationToken ct = default)
    {
        var clinic = await _db.Clinics.FirstOrDefaultAsync(c => c.Slug == _slug, ct);
        if (clinic is null)
        {
            return;
        }

        if (await _db.Appointments.AnyAsync(a => a.ClinicId == clinic.Id && (a.BookingNumber == "SL-1001" || a.BookingNumber == "SL-1002"), ct))
        {
            _logger.LogInformation("Demo scenarios already present; nothing to do");
            return;
        }

        var services = await _db.Services.Where(s => s.ClinicId == clinic.Id).ToListAsync(ct);
        var whitening = services.FirstOrDefault(s => s.Code == "whitening") ?? services.FirstOrDefault();
        var cleaning = services.FirstOrDefault(s => s.Code == "cleaning") ?? services.FirstOrDefault();
        if (whitening is null || cleaning is null)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var tz = ResolveTimeZone(clinic.Timezone);

        // THE GUARD (instinct): a demo booking must be one the clinic could really take.
        // A hardcoded "two days ahead" lands on a closed day whenever the seed runs on the
        // wrong weekday, and an appointment on a day the bot calls closed is exactly what
        // gets noticed on camera. So the slots are resolved against the real working hours
        // before anything is written, and nothing is written if they cannot be.
        var workingHours = await _db.WorkingHours.Where(w => w.ClinicId == clinic.Id).ToListAsync(ct);
        if (workingHours.Count == 0)
        {
            _logger.LogWarning(
                "No working hours for {Slug}; skipping the demo bookings rather than seeding times the clinic may not keep", _slug);
            return;
        }

        var taken = new List<DemoSlot>();
        var slot1 = FindDemoSlot(clinic, workingHours, tz, now, daysAhead: 1, hourLocal: 11, whitening.DurationMinutes, taken);
        if (slot1 is { } first)
        {
            taken.Add(first);
        }

        var slot2 = FindDemoSlot(clinic, workingHours, tz, now, daysAhead: 2, hourLocal: 15, cleaning.DurationMinutes, taken);
        if (slot1 is null || slot2 is null)
        {
            _logger.LogWarning(
                "Could not place both demo bookings inside {Slug}'s working hours; skipping them", _slug);
            return;
        }

        // --- Scenario 1: a completed booking, full timeline (SL-1001) ---
        var layla = NewPatient(clinic.Id, "EG.DEMO.LAYLA", "15550100001", "Layla_H", "Layla Hassan", now);
        var convA = NewConversation(clinic.Id, layla.Id, ConversationState.Booked, ConversationStatus.Bot, now);
        convA.UpdatedAt = now.AddMinutes(-39);
        convA.LastOutboundAt = now.AddMinutes(-39);
        _db.AddRange(layla, convA);
        AddMessage(convA.Id, MessageDirection.In, MessageType.Text, "السلام عليكم", DeliveryStatus.Read, SentBy.Bot, now.AddMinutes(-42));
        AddMessage(convA.Id, MessageDirection.Out, MessageType.Interactive, "أهلاً وسهلاً في عيادة سمايل لاين لطب الأسنان 🦷", DeliveryStatus.Read, SentBy.Bot, now.AddMinutes(-42).AddSeconds(2));
        AddMessage(convA.Id, MessageDirection.In, MessageType.Interactive, "تبييض الأسنان", DeliveryStatus.Read, SentBy.Bot, now.AddMinutes(-41));
        AddMessage(convA.Id, MessageDirection.Out, MessageType.Interactive, "*تبييض الأسنان*\nالمدة: ٦٠ دقيقة\nالسعر: ٩٠٠ درهم", DeliveryStatus.Read, SentBy.Bot, now.AddMinutes(-41).AddSeconds(2));
        AddMessage(convA.Id, MessageDirection.In, MessageType.Interactive, "احجز الآن", DeliveryStatus.Read, SentBy.Bot, now.AddMinutes(-40));
        AddMessage(convA.Id, MessageDirection.Out, MessageType.Text, "تم تأكيد حجزك ✅\nرقم الحجز: SL-1001", DeliveryStatus.Delivered, SentBy.Bot, now.AddMinutes(-39));
        AddEvent(convA.Id, ConversationEventType.StateTransition, now.AddMinutes(-42), from: "New", to: "AwaitingService");
        AddEvent(convA.Id, ConversationEventType.Intent, now.AddMinutes(-41), detail: new { intent = "BookService", service = "whitening" });
        AddEvent(convA.Id, ConversationEventType.Booking, now.AddMinutes(-39), detail: new { bookingNumber = "SL-1001" });
        AddEvent(convA.Id, ConversationEventType.Calendar, now.AddMinutes(-39).AddSeconds(2), detail: new { status = "synced", eventId = "demo-evt-1" });
        AddAppointment(clinic, layla.Id, convA.Id, whitening, "SL-1001", slot1.Value.StartUtc, now);

        // --- Scenario 2: handed off to the team (medical question) ---
        var omar = NewPatient(clinic.Id, "EG.DEMO.OMAR", "15550100002", "Omar_K", "Omar Khaled", now);
        var convB = NewConversation(clinic.Id, omar.Id, ConversationState.Handoff, ConversationStatus.Handoff, now);
        convB.HandoffReason = HandoffReason.MedicalQuestion;
        convB.HandoffAt = now.AddMinutes(-8);
        convB.UpdatedAt = now.AddMinutes(-8);
        convB.LastOutboundAt = now.AddMinutes(-8);
        _db.AddRange(omar, convB);
        AddMessage(convB.Id, MessageDirection.In, MessageType.Text, "مساء الخير", DeliveryStatus.Read, SentBy.Bot, now.AddMinutes(-9));
        AddMessage(convB.Id, MessageDirection.In, MessageType.Text, "عندي ألم في ضرسي، محتاج أخد مضاد حيوي؟", DeliveryStatus.Read, SentBy.Bot, now.AddMinutes(-8).AddSeconds(-5));
        AddMessage(convB.Id, MessageDirection.Out, MessageType.Text, "سؤالك طبي، والفريق هو اللي يقدر يساعدك فيه. حوّلت رسالتك لهم.", DeliveryStatus.Delivered, SentBy.Bot, now.AddMinutes(-8));
        AddEvent(convB.Id, ConversationEventType.StateTransition, now.AddMinutes(-8), from: "AwaitingService", to: "Handoff");
        AddEvent(convB.Id, ConversationEventType.Handoff, now.AddMinutes(-8), detail: new { reason = "medical_question" });

        // --- Scenario 3: a second upcoming booking so the list has depth (SL-1002) ---
        var sara = NewPatient(clinic.Id, "EG.DEMO.SARA", "15550100003", "Sara_M", "Sara Mahmoud", now);
        var convC = NewConversation(clinic.Id, sara.Id, ConversationState.Booked, ConversationStatus.Bot, now);
        convC.UpdatedAt = now.AddMinutes(-127);
        convC.LastOutboundAt = now.AddMinutes(-127);
        _db.AddRange(sara, convC);
        AddMessage(convC.Id, MessageDirection.Out, MessageType.Text, "تم تأكيد حجزك ✅\nرقم الحجز: SL-1002", DeliveryStatus.Delivered, SentBy.Bot, now.AddMinutes(-120));
        AddEvent(convC.Id, ConversationEventType.Booking, now.AddMinutes(-120), detail: new { bookingNumber = "SL-1002" });
        AddAppointment(clinic, sara.Id, convC.Id, cleaning, "SL-1002", slot2.Value.StartUtc, now);

        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Seeded demo scenarios (2 bookings, 1 handoff)");
    }

    private static Patient NewPatient(Guid clinicId, string userId, string waId, string username, string profileName, DateTime now) => new()
    {
        Id = UuidV7.NewGuid(), ClinicId = clinicId, UserId = userId, WaId = waId, Username = username, ProfileName = profileName,
        PreferredLanguage = "ar", FirstSeenAt = now.AddMinutes(-45), LastSeenAt = now,
    };

    private static Conversation NewConversation(Guid clinicId, Guid patientId, ConversationState state, ConversationStatus status, DateTime now) => new()
    {
        Id = UuidV7.NewGuid(), ClinicId = clinicId, PatientId = patientId, State = state, Status = status, Language = "ar",
        LastInboundAt = now, LastOutboundAt = now, CreatedAt = now.AddMinutes(-45), UpdatedAt = now,
    };

    private void AddMessage(Guid conversationId, MessageDirection direction, MessageType type, string body, DeliveryStatus delivery, SentBy sentBy, DateTime at)
        => _db.Messages.Add(new Message
        {
            Id = UuidV7.NewGuid(), ConversationId = conversationId, Direction = direction, Type = type, Body = body,
            DeliveryStatus = delivery, SentBy = sentBy, CreatedAt = at,
        });

    private void AddEvent(Guid conversationId, ConversationEventType type, DateTime at, string? from = null, string? to = null, object? detail = null)
        => _db.ConversationEvents.Add(new ConversationEvent
        {
            Id = UuidV7.NewGuid(), ConversationId = conversationId, Type = type, FromState = from, ToState = to,
            Detail = detail is null ? null : JsonSerializer.Serialize(detail), CreatedAt = at,
        });

    private void AddAppointment(Clinic clinic, Guid patientId, Guid conversationId, Service service, string bookingNumber, DateTime startUtc, DateTime now)
        => _db.Appointments.Add(new Appointment
        {
            Id = UuidV7.NewGuid(), ClinicId = clinic.Id, PatientId = patientId, ConversationId = conversationId, ServiceId = service.Id,
            BookingNumber = bookingNumber, StartsAt = startUtc, EndsAt = startUtc.AddMinutes(service.DurationMinutes),
            Status = AppointmentStatus.Booked, PriceAmount = service.PriceAmount, Currency = clinic.Currency,
            GoogleEventId = "demo-" + bookingNumber, CalendarSync = CalendarSync.Synced, CreatedAt = now.AddMinutes(-39), UpdatedAt = now,
        });

    /// <summary>A demo appointment's resolved window, so the next one can avoid it.</summary>
    private readonly record struct DemoSlot(DateTime StartUtc, DateTime EndUtc);

    /// <summary>
    /// The first slot at or after <paramref name="daysAhead"/> that the clinic could
    /// really take: an open day, the requested local hour inside that day's working
    /// hours, the whole duration fitting before closing, the start on the slot grid, and
    /// no overlap with a demo appointment already placed. Null when no such slot exists
    /// within two weeks — the caller then seeds nothing rather than an impossible time.
    /// </summary>
    private static DemoSlot? FindDemoSlot(
        Clinic clinic, IReadOnlyList<WorkingHour> workingHours, TimeZoneInfo tz, DateTime now,
        int daysAhead, int hourLocal, int durationMinutes, IReadOnlyList<DemoSlot> taken)
    {
        var today = TimeZoneInfo.ConvertTimeFromUtc(now, tz).Date;

        for (var offset = daysAhead; offset <= daysAhead + 14; offset++)
        {
            var date = today.AddDays(offset);
            var hours = workingHours.FirstOrDefault(w => w.DayOfWeek == (short)(int)date.DayOfWeek);
            if (hours is null || hours.IsClosed || hours.OpensAt is null || hours.ClosesAt is null)
            {
                continue; // the clinic is closed that day
            }

            var startLocal = date.AddHours(hourLocal);
            var opens = date + hours.OpensAt.Value.ToTimeSpan();
            var closes = date + hours.ClosesAt.Value.ToTimeSpan();
            if (startLocal < opens || startLocal.AddMinutes(durationMinutes) > closes)
            {
                continue; // before opening, or it would run past closing
            }

            if (clinic.SlotMinutes > 0 && (startLocal - opens).TotalMinutes % clinic.SlotMinutes != 0)
            {
                continue; // off the slot grid, so the bot would never offer it
            }

            var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(startLocal, DateTimeKind.Unspecified), tz);
            var endUtc = startUtc.AddMinutes(durationMinutes);
            if (taken.Any(t => startUtc < t.EndUtc && t.StartUtc < endUtc))
            {
                continue; // would double-book another demo appointment
            }

            return new DemoSlot(startUtc, endUtc);
        }

        return null;
    }

    private static TimeZoneInfo ResolveTimeZone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone("clinic", TimeSpan.FromHours(4), "Clinic", "Clinic");
        }
    }
}
