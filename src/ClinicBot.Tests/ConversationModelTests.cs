using System.Text;
using System.Text.Json;
using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Conversation;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;
using ClinicBot.Infrastructure;
using ClinicBot.Infrastructure.Persistence;
using ClinicBot.Infrastructure.Queue;
using ClinicBot.Infrastructure.WhatsApp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using Xunit.Abstractions;

namespace ClinicBot.Tests;

/// <summary>
/// A generator that walks the conversation with random actions and checks every
/// invariant after every step, against the database. Hand-written scenarios only cover
/// the sequences somebody thought of; the two serious bugs of the night were both found
/// by a person on a phone doing something nobody had scripted. This is the method that
/// finds them in seconds instead of one recording at a time.
///
/// Deterministic: every sequence has a seed, and a failure reports the seed and the
/// exact actions, so it replays.
/// </summary>
public class ConversationModelTests
{
    private readonly ITestOutputHelper _out;

    public ConversationModelTests(ITestOutputHelper output) => _out = output;

    private const string PhoneId = "1427853883755148";
    private const string Slug = "model-walk-clinic";

    /// <summary>Sequences per run. Overridable so a long hunt can be run by hand without
    /// making the normal suite slow.</summary>
    private static int Sequences =>
        int.TryParse(Environment.GetEnvironmentVariable("CLINICBOT_WALK_SEQUENCES"), out var n) && n > 0 ? n : 120;

    private const int StepsPerSequence = 16;

    /// <summary>
    /// What a patient can do, with weights. The walk is random but not uniform: a booking
    /// takes four specific actions in order, so under a flat distribution a sequence
    /// almost never reaches a SECOND booking — which is exactly where the interesting
    /// bugs live. Weighting the booking chain up is what makes the search find in seconds
    /// what uniform noise would take hours to stumble into. "wait" sends nothing and only
    /// re-checks, which catches anything a background path changed.
    /// </summary>
    private static readonly (string Name, string? Text, string? ReplyId, int Weight)[] Actions =
    {
        ("book cleaning", "عايز احجز تنظيف", null, 4),
        ("book whitening", "عايز احجز تبييض", null, 3),
        ("ask a time", "ممكن الساعة ٣؟", null, 2),
        ("pick slot 1", null, "slot:1", 5),
        ("pick slot 2", null, "slot:2", 3),
        ("confirm (button)", null, "book:confirm", 5),
        ("confirm (text)", "تمام", null, 4),
        ("reschedule", "عايز اغير الميعاد", null, 4),
        ("change time (button)", null, "book:change", 2),
        ("cancel (text)", "الغي الحجز", null, 2),
        ("cancel (button)", null, "book:cancel", 1),
        ("refuse", "مش ماشي", null, 1),
        ("ask price", "الأسعار كام؟", null, 1),
        ("ask hours", "بتفتحوا امتى؟", null, 1),
        ("my appointment", "موعدي", null, 1),
        ("gibberish", "asdkjhasd", null, 1),
        ("wait", null, null, 1),
    };

    /// <summary>
    /// Invariants known to be open, each with the reason. Listed so they are visible
    /// rather than silently tolerated: removing one from here is the change that turns
    /// its fix green, and an invariant that breaks WITHOUT being listed fails the suite.
    /// </summary>
    private static readonly Dictionary<string, string> KnownOpen = new(StringComparer.Ordinal)
    {
        [ConversationInvariants.NoOverlappingBookings] =
            "deliberate: the unique index keys on the start instant, so a 60-minute treatment at "
            + "11:00 and a 30-minute one at 11:30 both stand. Closing it needs an exclusion "
            + "constraint over a tstzrange (recorded in CLAUDE.md). No walk has reached it yet.",
    };

    private static readonly int TotalWeight = Actions.Sum(a => a.Weight);

    private static (string Name, string? Text, string? ReplyId, int Weight) PickAction(Random rng)
    {
        var roll = rng.Next(TotalWeight);
        foreach (var action in Actions)
        {
            roll -= action.Weight;
            if (roll < 0)
            {
                return action;
            }
        }

        return Actions[^1];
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
        => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(conn).UseSnakeCaseNamingConvention().Options);

    private static InboundProcessor Processor(AppDbContext db)
        => new(
            db,
            Options.Create(new BotOptions { ClinicSlug = Slug }),
            Options.Create(new WhatsAppOptions { PhoneNumberId = PhoneId }),
            new RuleBasedIntentInterpreter(),
            new ConversationStateMachine(new SlotService()),
            new LoggingWhatsAppSender(NullLogger<LoggingWhatsAppSender>.Instance),
            new NullReplyComposer(),
            new ModelCalendar(),
            new SlotService(),
            NullLogger<InboundProcessor>.Instance);

    /// <summary>Behaves like Google: a create returns an id, a delete succeeds.</summary>
    private sealed class ModelCalendar : ClinicBot.Domain.Calendar.ICalendarService
    {
        public Task<ClinicBot.Domain.Calendar.CalendarSyncResult> CreateEventAsync(
            ClinicBot.Domain.Calendar.CalendarEvent calendarEvent, CancellationToken ct = default)
            => Task.FromResult(ClinicBot.Domain.Calendar.CalendarSyncResult.Synced("evt-" + calendarEvent.BookingNumber));

        public Task<ClinicBot.Domain.Calendar.CalendarSyncResult> DeleteEventAsync(string eventId, CancellationToken ct = default)
            => Task.FromResult(ClinicBot.Domain.Calendar.CalendarSyncResult.Synced(eventId));

        public Task<bool> IsHealthyAsync(CancellationToken ct = default) => Task.FromResult(true);
    }

    [Fact]
    public async Task Random_walks_hold_every_invariant()
    {
        var conn = GetConnectionString();
        if (conn is null) return; // local DB not configured — skip

        await using var db = NewContext(conn);
        await using var tx = await db.Database.BeginTransactionAsync();

        var clinic = await SeedClinicAsync(db);

        // invariant -> the first walk that broke it, so one run reports the whole surface.
        var surface = new Dictionary<string, (string Seed, string Detail, string Trace)>(StringComparer.Ordinal);
        var walks = 0;

        for (var seed = 1; seed <= Sequences; seed++)
        {
            await tx.CreateSavepointAsync("walk");
            try
            {
                var (broken, trace) = await WalkAsync(db, clinic, seed);
                walks++;
                foreach (var violation in broken)
                {
                    if (!surface.ContainsKey(violation.Invariant))
                    {
                        surface[violation.Invariant] = ($"seed {seed}", violation.Detail, trace);
                    }
                }
            }
            finally
            {
                await tx.RollbackToSavepointAsync("walk");
                db.ChangeTracker.Clear();
            }
        }

        _out.WriteLine($"{walks} walks x {StepsPerSequence} actions = {walks * StepsPerSequence} turns");
        foreach (var (invariant, found) in surface.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            _out.WriteLine($"\nBROKEN  {invariant}\n  first at {found.Seed}: {found.Detail}\n  actions: {found.Trace}");
        }

        await tx.RollbackAsync();

        var unexpected = surface
            .Where(kv => !KnownOpen.ContainsKey(kv.Key))
            .Select(kv => $"{kv.Key}\n    first at {kv.Value.Seed}: {kv.Value.Detail}\n    actions: {kv.Value.Trace}")
            .ToList();

        Assert.True(unexpected.Count == 0, "Invariants broken under random walks:\n  " + string.Join("\n  ", unexpected));
    }

    /// <summary>One patient, one conversation, a sequence of random actions, invariants
    /// checked after each. Returns everything broken plus the actions that led there.</summary>
    private async Task<(IReadOnlyList<ConversationInvariants.Violation> Broken, string Trace)> WalkAsync(
        AppDbContext db, Clinic clinic, int seed)
    {
        var rng = new Random(seed);
        var now = DateTime.UtcNow;

        var patient = new Patient
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, UserId = $"EG.WALK.{seed}", WaId = $"2010000{seed:D5}",
            Username = $"Walker_{seed}", ProfileName = "Walker Test", PreferredLanguage = "ar",
            FirstSeenAt = now, LastSeenAt = now,
        };
        db.Patients.Add(patient);
        db.Conversations.Add(new Conversation
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id,
            State = ConversationState.New, Language = "ar", Status = ConversationStatus.Bot,
            CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync();

        var broken = new List<ConversationInvariants.Violation>();
        var trace = new StringBuilder();

        for (var step = 0; step < StepsPerSequence; step++)
        {
            var action = PickAction(rng);
            trace.Append(step == 0 ? string.Empty : " → ").Append(action.Name);

            if (action.Text is not null || action.ReplyId is not null)
            {
                await Processor(db).ProcessAsync(new InboundMessage
                {
                    PhoneNumberId = PhoneId,
                    UserId = patient.UserId,
                    WaId = patient.WaId,
                    Username = patient.Username,
                    ProfileName = patient.ProfileName,
                    WaMessageId = $"wamid.WALK.{seed}.{step}",
                    Type = action.ReplyId is null ? MessageType.Text : MessageType.Interactive,
                    Text = action.Text,
                    ReplyId = action.ReplyId,
                    RawPayload = "{}",
                    Timestamp = DateTimeOffset.UtcNow,
                });

                db.ChangeTracker.Clear(); // every check reads the row, never a tracked copy
            }

            broken.AddRange(await ConversationInvariants.CheckAsync(db, clinic.Id, now));
        }

        return (broken, trace.ToString());
    }

    private static async Task<Clinic> SeedClinicAsync(AppDbContext db)
    {
        var now = DateTime.UtcNow;
        var clinic = new Clinic
        {
            Id = Guid.NewGuid(), Slug = Slug, NameAr = "ع", NameEn = "C", Timezone = "Asia/Dubai",
            Currency = "AED", PhoneDisplay = "+000", AddressAr = "دبي", AddressEn = "Dubai",
            SlotMinutes = 30, BookingHorizonDays = 7, MinLeadMinutes = 120, ReminderOffsetMinutes = 1440,
            AcceptedInsurers = new() { "Daman" }, GoogleReviewLink = "https://g.page/r/demo/review",
            IsDemo = true, CreatedAt = now,
        };
        db.Clinics.Add(clinic);

        db.Services.Add(new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "cleaning", NameAr = "تنظيف الأسنان", NameEn = "Cleaning",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 30, PriceAmount = 250m,
            IsActive = true, SortOrder = 1, CreatedAt = now,
        });
        db.Services.Add(new Service
        {
            Id = Guid.NewGuid(), ClinicId = clinic.Id, Code = "whitening", NameAr = "تبييض الأسنان", NameEn = "Whitening",
            DescriptionAr = "x", DescriptionEn = "x", DurationMinutes = 60, PriceAmount = 900m,
            IsActive = true, SortOrder = 2, CreatedAt = now,
        });

        // Open every day, so a walk is never cut short by a closed clinic.
        for (short day = 0; day < 7; day++)
        {
            db.WorkingHours.Add(new WorkingHour
            {
                Id = Guid.NewGuid(), ClinicId = clinic.Id, DayOfWeek = day, IsClosed = false,
                OpensAt = new TimeOnly(9, 0), ClosesAt = new TimeOnly(18, 0),
            });
        }

        await db.SaveChangesAsync();
        return clinic;
    }
}
