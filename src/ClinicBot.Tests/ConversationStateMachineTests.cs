using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Conversation;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;
using Xunit;

namespace ClinicBot.Tests;

public class ConversationStateMachineTests
{
    private static readonly Guid CleaningId = Guid.NewGuid();
    private static readonly Guid WhiteningId = Guid.NewGuid();

    private static readonly Clinic Clinic = new()
    {
        Slug = "smileline-dubai", NameAr = "ع", NameEn = "SmileLine", Timezone = "Asia/Dubai",
        Currency = "AED", PhoneDisplay = "+971 4 123 4567", AddressAr = "دبي", AddressEn = "Dubai",
        SlotMinutes = 30, MinLeadMinutes = 120, BookingHorizonDays = 7,
    };

    private static readonly List<Service> Services = new()
    {
        new Service { Id = CleaningId, Code = "cleaning", NameAr = "تنظيف الأسنان", NameEn = "Scaling & polishing", DescriptionAr = "إزالة الجير", DescriptionEn = "Scaling", DurationMinutes = 30, PriceAmount = 250, IsActive = true, SortOrder = 1 },
        new Service { Id = WhiteningId, Code = "whitening", NameAr = "تبييض الأسنان", NameEn = "Teeth whitening", DescriptionAr = "تبييض", DescriptionEn = "Whitening", DurationMinutes = 60, PriceAmount = 900, IsActive = true, SortOrder = 2 },
    };

    private static List<WorkingHour> Hours()
    {
        static WorkingHour Open(short d) => new() { DayOfWeek = d, IsClosed = false, OpensAt = new TimeOnly(9, 0), ClosesAt = new TimeOnly(18, 0) };
        static WorkingHour Closed(short d) => new() { DayOfWeek = d, IsClosed = true };
        return new List<WorkingHour> { Open(6), Open(0), Open(1), Open(2), Open(3), Open(4), Closed(5) };
    }

    private static readonly ConversationStateMachine Machine = new(new SlotService());

    private static TransitionResult Run(
        ConversationState state, Intent intent, string? code = null, int streak = 0,
        string lang = "ar", MessageType type = MessageType.Text)
    {
        var result = new IntentResult(intent, intent == Intent.Unknown ? 0.0 : 0.8, code);
        return Machine.Handle(new ConversationTurn(state, lang, streak, type, result, lang, Services, Clinic));
    }

    [Fact]
    public void T1_first_message_welcomes_with_services_list()
    {
        var r = Run(ConversationState.New, Intent.Greeting);
        Assert.Equal(ConversationState.AwaitingService, r.State);
        var list = Assert.IsType<ListMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal(2, list.Sections[0].Rows.Count);
        Assert.Equal("svc:cleaning", list.Sections[0].Rows[0].Id);
        Assert.Contains(r.Events, e => e.Type == ConversationEventType.StateTransition && e.ToState == "AwaitingService");
    }

    [Fact]
    public void T2_service_pick_shows_details_and_three_buttons()
    {
        var r = Run(ConversationState.AwaitingService, Intent.ServiceInquiry, "cleaning");
        Assert.Equal(ConversationState.AwaitingBookIntent, r.State);
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal(3, buttons.Buttons.Count);
        Assert.Equal("book:now", buttons.Buttons[0].Id);
        Assert.Contains("٢٥٠", buttons.Body);
        Assert.Equal(CleaningId, r.PendingServiceId);
    }

    [Fact]
    public void T2_english_service_uses_english_text()
    {
        var r = Run(ConversationState.AwaitingService, Intent.ServiceInquiry, "whitening", lang: "en");
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Contains("Would you like to book?", buttons.Body);
        Assert.Contains("AED 900", buttons.Body);
    }

    [Fact]
    public void T3_prices_then_services()
    {
        var r = Run(ConversationState.AwaitingService, Intent.Prices);
        Assert.Equal(ConversationState.AwaitingService, r.State);
        Assert.Equal(2, r.Plan.Messages.Count);
        Assert.IsType<TextMessage>(r.Plan.Messages[0]);
        Assert.IsType<ListMessage>(r.Plan.Messages[1]);
    }

    [Fact]
    public void T4_hours_returns_the_hours_message()
    {
        var r = Run(ConversationState.AwaitingService, Intent.Hours);
        Assert.Equal(BotMessages.Get("hours", "ar"), Assert.IsType<TextMessage>(r.Plan.Messages[0]).Body);
    }

    [Fact]
    public void T5_first_unknown_offers_options_and_increments_streak()
    {
        var r = Run(ConversationState.AwaitingService, Intent.Unknown, streak: 0);
        Assert.Equal(ConversationState.AwaitingService, r.State);
        Assert.Equal(1, r.UnknownStreak);
        Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
    }

    [Fact]
    public void H4_second_unknown_hands_off()
    {
        var r = Run(ConversationState.AwaitingService, Intent.Unknown, streak: 1);
        Assert.Equal(ConversationState.Handoff, r.State);
        Assert.Equal(HandoffReason.UnknownTwice, r.HandoffReason);
        Assert.Equal(0, r.UnknownStreak);
    }

    [Theory]
    [InlineData(Intent.Emergency, HandoffReason.Emergency)]
    [InlineData(Intent.MedicalQuestion, HandoffReason.MedicalQuestion)]
    [InlineData(Intent.RequestHuman, HandoffReason.PatientRequest)]
    public void Handoff_triggers_from_any_state(Intent intent, HandoffReason reason)
    {
        var r = Run(ConversationState.AwaitingBookIntent, intent);
        Assert.Equal(ConversationState.Handoff, r.State);
        Assert.Equal(ConversationStatus.Handoff, r.Status);
        Assert.Equal(reason, r.HandoffReason);
    }

    [Fact]
    public void Emergency_fills_the_phone_number()
    {
        var r = Run(ConversationState.AwaitingService, Intent.Emergency);
        Assert.Contains("+971 4 123 4567", Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    [Fact]
    public void T20_my_appointment_keeps_state_and_reports_none()
    {
        var r = Run(ConversationState.AwaitingService, Intent.MyAppointment);
        Assert.Equal(ConversationState.AwaitingService, r.State);
        Assert.Equal(BotMessages.Get("my_appointment_none", "ar"), Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    [Fact]
    public void Unsupported_media_replies_without_changing_state_or_streak()
    {
        var r = Run(ConversationState.AwaitingService, Intent.Unknown, streak: 1, type: MessageType.Image);
        Assert.Equal(ConversationState.AwaitingService, r.State);
        Assert.Equal(1, r.UnknownStreak);
        Assert.Equal(BotMessages.Get("unsupported_media", "ar"), Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    [Fact]
    public void Sticker_is_silent() => Assert.Empty(Run(ConversationState.AwaitingService, Intent.Unknown, type: MessageType.Sticker).Plan.Messages);

    // --- Session 6: booking flow ---

    private static ConversationTurn BookTurn(ConversationState state, string? replyId, IReadOnlyList<OfferedSlot>? offered = null)
        => new(state, "ar", 0, MessageType.Interactive, new IntentResult(Intent.Unknown, 0.0), "ar", Services, Clinic,
            ReplyId: replyId, PendingServiceId: CleaningId, WorkingHours: Hours(),
            BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero), // Mon 10:00 Dubai
            OfferedSlots: offered);

    [Fact]
    public void T6_book_now_offers_three_slots_and_moves_to_awaiting_slot()
    {
        var r = Machine.Handle(BookTurn(ConversationState.AwaitingBookIntent, "book:now"));
        Assert.Equal(ConversationState.AwaitingSlot, r.State);
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal(3, buttons.Buttons.Count);
        Assert.Equal("slot:1", buttons.Buttons[0].Id);
        Assert.NotNull(r.OfferedSlots);
        Assert.Equal(3, r.OfferedSlots!.Count);
    }

    [Fact]
    public void T7_book_other_returns_to_services()
    {
        var r = Machine.Handle(BookTurn(ConversationState.AwaitingBookIntent, "book:other"));
        Assert.Equal(ConversationState.AwaitingService, r.State);
        Assert.IsType<ListMessage>(Assert.Single(r.Plan.Messages));
    }

    [Fact]
    public void T9_slot_pick_shows_booking_summary_and_moves_to_awaiting_confirm()
    {
        var offered = new List<OfferedSlot>
        {
            new(new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc), "الاثنين ٢١ ديسمبر، ١٢:٠٠ مساءً", "Mon 21 December, 12:00 PM", "الاثنين ١٢:٠٠", "Mon 12:00"),
        };
        var r = Machine.Handle(BookTurn(ConversationState.AwaitingSlot, "slot:1", offered));
        Assert.Equal(ConversationState.AwaitingConfirm, r.State);
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal("book:confirm", buttons.Buttons[0].Id);
        Assert.Contains("٢٥٠", buttons.Body);        // price snapshot in the summary
        Assert.Contains("الاثنين", buttons.Body);     // the chosen slot label
    }

    private static ConversationTurn SlotTurn(string? replyId, string? text, int round, IReadOnlyList<OfferedSlot>? offered)
        => new(ConversationState.AwaitingSlot, "ar", 0, text is null ? MessageType.Interactive : MessageType.Text,
            new IntentResult(Intent.Unknown, 0.0), "ar", Services, Clinic,
            ReplyId: replyId, PendingServiceId: CleaningId, WorkingHours: Hours(),
            BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            SlotRound: round, OfferedSlots: offered, Text: text);

    [Fact]
    public void T10_typing_more_times_pages_to_the_next_three_slots()
    {
        var first = Machine.Handle(BookTurn(ConversationState.AwaitingBookIntent, "book:now")); // round 0
        var r = Machine.Handle(SlotTurn(null, "مواعيد تانية", first.SlotRound, first.OfferedSlots));
        Assert.Equal(ConversationState.AwaitingSlot, r.State);
        Assert.Equal(1, r.SlotRound);
        Assert.Equal(3, r.OfferedSlots!.Count);
        Assert.NotEqual(first.OfferedSlots![0].StartUtc, r.OfferedSlots[0].StartUtc); // genuinely later slots
    }

    [Fact]
    public void T10_english_more_times_also_pages()
    {
        var first = Machine.Handle(BookTurn(ConversationState.AwaitingBookIntent, "book:now"));
        var r = Machine.Handle(SlotTurn(null, "another time", 0, first.OfferedSlots));
        Assert.Equal(1, r.SlotRound);
        Assert.Equal(3, r.OfferedSlots!.Count);
    }

    [Fact]
    public void T11_more_times_after_three_rounds_offers_team_help()
    {
        var r = Machine.Handle(SlotTurn(null, "another time", 3, null));
        Assert.Equal(ConversationState.AwaitingSlot, r.State);
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal("help:yes", buttons.Buttons[0].Id);
        Assert.Equal(BotMessages.Get("more_slots_handoff", "ar"), buttons.Body);
    }

    [Fact]
    public void Help_yes_hands_off_to_the_team()
    {
        var r = Machine.Handle(SlotTurn("help:yes", null, 3, null));
        Assert.Equal(ConversationState.Handoff, r.State);
        Assert.Equal(HandoffReason.PatientRequest, r.HandoffReason);
    }

    [Fact]
    public void Book_now_with_no_availability_hands_off()
    {
        // Friday with a zero-day horizon -> no slots.
        var turn = new ConversationTurn(
            ConversationState.AwaitingBookIntent, "ar", 0, MessageType.Interactive,
            new IntentResult(Intent.Unknown, 0.0), "ar", Services,
            new Clinic { Slug = "x", NameAr = "x", NameEn = "x", Timezone = "Asia/Dubai", Currency = "AED", PhoneDisplay = "x", AddressAr = "x", AddressEn = "x", SlotMinutes = 30, MinLeadMinutes = 120, BookingHorizonDays = 0 },
            ReplyId: "book:now", PendingServiceId: CleaningId, WorkingHours: Hours(),
            BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero)); // Friday
        var r = Machine.Handle(turn);
        Assert.Equal(ConversationState.Handoff, r.State);
        Assert.Equal(HandoffReason.NoAvailability, r.HandoffReason);
    }
}
