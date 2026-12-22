using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Conversation;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;
using Xunit;
using Xunit.Abstractions;

namespace ClinicBot.Tests;

/// <summary>
/// Every conversation state crossed with every kind of input, asserted by RESPONSE
/// CLASS rather than wording. Inputs run through the real rule-based interpreter, so
/// each cell exercises interpreter + state machine together. The universal invariants
/// (one message per turn, no booking without an explicit yes, a cancel word always
/// cancels, a refusal never confirms, no unfilled placeholder) are asserted for every
/// cell; the table is printed so weak or undefined cells can be reviewed rather than
/// silently frozen into assertions.
/// </summary>
public class StateInputMatrixTests
{
    private readonly ITestOutputHelper _out;

    public StateInputMatrixTests(ITestOutputHelper output) => _out = output;

    private static readonly Guid CleaningId = Guid.NewGuid();

    private static readonly Clinic Clinic = new()
    {
        Slug = "smileline-dubai", NameAr = "ع", NameEn = "SmileLine", Timezone = "Asia/Dubai",
        Currency = "AED", PhoneDisplay = "+971 4 123 4567", AddressAr = "دبي", AddressEn = "Dubai",
        SlotMinutes = 30, MinLeadMinutes = 120, BookingHorizonDays = 7,
        AcceptedInsurers = new() { "Daman" }, GoogleReviewLink = "https://g.page/r/demo/review",
    };

    private static readonly List<Service> Services = new()
    {
        new Service { Id = CleaningId, Code = "cleaning", NameAr = "تنظيف الأسنان", NameEn = "Scaling & polishing", DescriptionAr = "إزالة الجير", DescriptionEn = "Scaling", DurationMinutes = 30, PriceAmount = 250, IsActive = true, SortOrder = 1 },
        new Service { Id = Guid.NewGuid(), Code = "whitening", NameAr = "تبييض الأسنان", NameEn = "Teeth whitening", DescriptionAr = "تبييض", DescriptionEn = "Whitening", DurationMinutes = 60, PriceAmount = 900, IsActive = true, SortOrder = 2 },
    };

    private static List<WorkingHour> Hours()
    {
        static WorkingHour Open(short d) => new() { DayOfWeek = d, IsClosed = false, OpensAt = new TimeOnly(9, 0), ClosesAt = new TimeOnly(18, 0) };
        static WorkingHour Closed(short d) => new() { DayOfWeek = d, IsClosed = true };
        return new List<WorkingHour> { Open(6), Open(0), Open(1), Open(2), Open(3), Open(4), Closed(5) };
    }

    private static OfferedSlot Chosen() => new(
        new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc),
        "الاثنين ٢١ ديسمبر، ١٢:٠٠ مساءً", "Mon 21 December, 12:00 PM", "الاثنين ١٢:٠٠", "Mon 12:00");

    private static readonly ConversationStateMachine Machine = new(new SlotService());

    private static readonly ConversationState[] States =
    {
        ConversationState.New, ConversationState.AwaitingService, ConversationState.AwaitingBookIntent,
        ConversationState.AwaitingSlot, ConversationState.AwaitingConfirm, ConversationState.Booked,
        ConversationState.PostBooking, ConversationState.Handoff, ConversationState.Closed,
    };

    // label -> the message a patient actually sends
    private static readonly (string Label, string Text)[] Inputs =
    {
        ("affirmative", "تمام"),
        ("refusal", "مش ماشي"),
        ("cancel", "إلغاء"),
        ("gibberish", "asdkjhasd"),
        ("price question", "الأسعار كام؟"),
        ("bare time", "١٢:٠٠"),
        ("service name", "تنظيف الأسنان"),
        ("off-topic", "بتفتحوا فرع في القاهرة؟"),
        ("english", "how much is whitening?"),
        ("emoji only", "😀"),
        ("two intents", "عايز احجز تنظيف وكمان عايز اعرف الأسعار"),
    };

    private static ConversationTurn Turn(ConversationState state, string text)
    {
        var keywords = Services
            .Select(s => new ServiceKeyword(s.Code, s.NameAr, s.NameEn, s.PriceAmount, s.DurationMinutes))
            .ToList();
        var intent = RuleBasedIntentInterpreter.Interpret(
            new InterpretRequest(text, null, "ar", state, keywords, Clinic.AcceptedInsurers));

        var hasDraft = state is not (ConversationState.New or ConversationState.AwaitingService);
        var hasOffer = state is ConversationState.AwaitingSlot or ConversationState.AwaitingConfirm or ConversationState.Booked;

        return new ConversationTurn(
            state, "ar", 0, MessageType.Text, intent, LanguageDetector.Detect(text, "ar"), Services, Clinic,
            PendingServiceId: hasDraft ? CleaningId : null,
            WorkingHours: Hours(),
            BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            OfferedSlots: hasOffer ? new[] { Chosen() } : null,
            Text: text);
    }

    private static string Classify(TransitionResult r, string lang)
    {
        if (r.Plan.Messages.Count == 0)
        {
            return "Silence";
        }

        if (r.Booking is not null)
        {
            return "Confirmed";
        }

        if (r.Status == ConversationStatus.Handoff)
        {
            return "Handoff";
        }

        // Bodies often have the slot list appended, so compare on the intro line.
        static bool Intro(string body, string template)
            => body.EndsWith(template, StringComparison.Ordinal)
                || body.Contains(template.Split('{')[0], StringComparison.Ordinal);

        var first = r.Plan.Messages[0];
        return first switch
        {
            ListMessage l when l.Body == BotMessages.Get("greeting_body", lang) => "Greeting",
            ListMessage => "ServicesMenu",
            TextMessage t when t.Body == BotMessages.Get("cancel_ack", lang) => "CancelAck",
            TextMessage t when t.Body == BotMessages.Get("ask_phone", lang) => "AskPhone",
            TextMessage t when t.Body == BotMessages.Get("thanks_ack", lang) => "ThanksAck",
            TextMessage t when t.Body == BotMessages.Get("my_appointment_none", lang) => "MyAppointment",
            TextMessage t when t.Body == BotMessages.Get("unsupported_media", lang) => "UnsupportedMedia",
            TextMessage => "Info",
            ButtonMessage b when b.Body == BotMessages.Get("not_understood_confirm", lang)
                || b.Body == BotMessages.Get("confirm_still_pending", lang) => "ConfirmOptions",
            ButtonMessage b when b.Body == BotMessages.Get("unknown_first", lang) => "Clarify",
            ButtonMessage b when Intro(b.Body, BotMessages.Get("pick_a_slot", lang)) => "PickASlot",
            ButtonMessage b when b.Body == BotMessages.Get("more_slots_handoff", lang) => "TeamHelpOffer",
            ButtonMessage b when b.Buttons.Any(x => x.Id == "book:confirm") => "BookingSummary",
            ButtonMessage b when b.Buttons.Any(x => x.Id.StartsWith("slot:", StringComparison.Ordinal))
                => Intro(b.Body, BotMessages.Get("time_unavailable", lang)) ? "TimeUnavailable" : "SlotsOffer",
            ButtonMessage b when b.Buttons.Any(x => x.Id == "book:now") => "ServiceDetails",
            ButtonMessage b when b.Buttons.Any(x => x.Id.StartsWith("svc:", StringComparison.Ordinal)) => "ClarifyService",
            _ => "Other",
        };
    }

    [Fact]
    public void State_by_input_matrix_holds_the_universal_invariants()
    {
        _out.WriteLine("| state | input | class |");
        _out.WriteLine("|---|---|---|");

        foreach (var state in States)
        {
            foreach (var (label, text) in Inputs)
            {
                var turn = Turn(state, text);
                var lang = turn.DetectedLanguage;
                var result = Machine.Handle(turn);
                var cls = Classify(result, lang);
                _out.WriteLine($"| {state} | {label} | {cls} |");

                var where = $"{state} / {label}";

                // One turn sends one message. The only sanctioned pair is the booking
                // confirmation followed by the service's pre-visit instructions.
                Assert.True(result.Plan.Messages.Count <= 2, $"{where}: {result.Plan.Messages.Count} messages");
                if (result.Plan.Messages.Count == 2)
                {
                    Assert.True(result.Booking is not null, $"{where}: two messages without a booking");
                }

                // No unfilled placeholder may reach a patient ({booking_number} is filled
                // by the caller once the database assigns one).
                foreach (var body in result.Plan.Messages.Select(Body))
                {
                    Assert.DoesNotContain("{", body.Replace("{booking_number}", string.Empty, StringComparison.Ordinal));
                }

                // A booking is only ever created by an explicit acceptance.
                if (result.Booking is not null)
                {
                    Assert.True(label == "affirmative", $"{where}: booked without an explicit yes");
                    Assert.Equal(ConversationState.AwaitingConfirm, state);
                }

                // A cancel word cancels in every state; a refusal never confirms.
                if (label == "cancel")
                {
                    Assert.Equal("CancelAck", cls);
                }

                if (label == "refusal")
                {
                    Assert.NotEqual("Confirmed", cls);
                }
            }
        }
    }

    private static string Body(OutboundMessage message) => message switch
    {
        TextMessage t => t.Body,
        ButtonMessage b => b.Body,
        ListMessage l => l.Body,
        _ => string.Empty,
    };
}
