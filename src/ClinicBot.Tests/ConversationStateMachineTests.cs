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
        AcceptedInsurers = new() { "Daman", "AXA", "Bupa" },
        GoogleReviewLink = "https://g.page/r/demo/review",
    };

    private static readonly List<Service> Services = new()
    {
        new Service { Id = CleaningId, Code = "cleaning", NameAr = "تنظيف الأسنان", NameEn = "Scaling & polishing", DescriptionAr = "إزالة الجير", DescriptionEn = "Scaling", DurationMinutes = 30, PriceAmount = 250, IsActive = true, SortOrder = 1 },
        new Service { Id = WhiteningId, Code = "whitening", NameAr = "تبييض الأسنان", NameEn = "Teeth whitening", DescriptionAr = "تبييض", DescriptionEn = "Whitening", DurationMinutes = 60, PriceAmount = 900, IsActive = true, SortOrder = 2, PreInstructionsAr = "تجنّب القهوة قبل الموعد ٢٤ ساعة.", PreInstructionsEn = "Avoid coffee 24h before." },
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
    public void T3_prices_is_a_single_message_with_no_appended_menu()
    {
        var r = Run(ConversationState.AwaitingService, Intent.Prices);
        Assert.Equal(ConversationState.AwaitingService, r.State);
        // One inbound -> one outbound: just the prices, never the services menu.
        var text = Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages));
        Assert.Contains("٢٥٠", text.Body);
    }

    [Fact]
    public void Mid_conversation_services_list_does_not_regreet()
    {
        // "Other service" shows the list again, but must NOT repeat the greeting.
        var r = Machine.Handle(BookTurn(ConversationState.AwaitingBookIntent, "book:other"));
        var list = Assert.IsType<ListMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal(BotMessages.Get("services_intro", "ar"), list.Body);
        Assert.NotEqual(BotMessages.Get("greeting_body", "ar"), list.Body);
    }

    [Fact]
    public void First_contact_greets_once()
    {
        var r = Run(ConversationState.New, Intent.Greeting);
        var list = Assert.IsType<ListMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal(BotMessages.Get("greeting_body", "ar"), list.Body);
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
    public void T20_my_appointment_found_fills_number_label_and_name()
    {
        var turn = new ConversationTurn(
            ConversationState.Booked, "ar", 0, MessageType.Text,
            new IntentResult(Intent.MyAppointment, 0.8), "ar", Services, Clinic,
            NearestAppointment: new NearestBooking(
                "SL-1003", new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc), "تنظيف الأسنان", "Scaling & polishing"));
        var r = Machine.Handle(turn);
        Assert.Equal(ConversationState.Booked, r.State); // T20 keeps state
        var text = Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body;
        Assert.Contains("SL-1003", text);
        Assert.Contains("تنظيف الأسنان", text);
        Assert.Contains("١٢:٠٠", text);                // 08:00 UTC -> 12:00 PM Dubai
        Assert.DoesNotContain("{", text);              // no placeholder left unfilled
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

    // --- Session 7: confirm / change / cancel (T13-T15) ---

    private static OfferedSlot Chosen() => new(
        new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc),
        "الاثنين ٢١ ديسمبر، ١٢:٠٠ مساءً", "Mon 21 December, 12:00 PM", "الاثنين ١٢:٠٠", "Mon 12:00");

    private static ConversationTurn ConfirmTurn(
        string replyId, IReadOnlyList<OfferedSlot>? offered, IReadOnlyList<BookedSlot>? booked = null, bool phoneMissing = false)
        => new(ConversationState.AwaitingConfirm, "ar", 0, MessageType.Interactive,
            new IntentResult(Intent.Unknown, 0.0), "ar", Services, Clinic,
            ReplyId: replyId, PendingServiceId: CleaningId, WorkingHours: Hours(),
            BookedSlots: booked ?? Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            OfferedSlots: offered, PhoneMissing: phoneMissing);

    [Fact]
    public void T13_confirm_asks_the_caller_to_book_and_leaves_the_number_placeholder()
    {
        var chosen = Chosen();
        var r = Machine.Handle(ConfirmTurn("book:confirm", new[] { chosen }));
        Assert.Equal(ConversationState.Booked, r.State);
        Assert.NotNull(r.Booking);
        Assert.Equal(CleaningId, r.Booking!.ServiceId);
        Assert.Equal(chosen.StartUtc, r.Booking.StartUtc);
        Assert.Equal(chosen.StartUtc.AddMinutes(30), r.Booking.EndUtc); // cleaning is 30 min
        Assert.Equal(250m, r.Booking.PriceAmount);
        Assert.Equal("AED", r.Booking.Currency);
        var text = Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages));
        Assert.Contains("{booking_number}", text.Body); // caller fills it after the DB assigns one
        Assert.Contains("الاثنين", text.Body);           // the confirmed slot label
    }

    [Fact]
    public void T12_confirm_when_the_slot_was_just_taken_reoffers_fresh_slots()
    {
        var chosen = Chosen();
        var booked = new[] { new BookedSlot(chosen.StartUtc, chosen.StartUtc.AddMinutes(30)) };
        var r = Machine.Handle(ConfirmTurn("book:confirm", new[] { chosen }, booked));
        Assert.Equal(ConversationState.AwaitingSlot, r.State);
        Assert.Null(r.Booking);
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal("slot:1", buttons.Buttons[0].Id);
        Assert.StartsWith(BotMessages.Get("slot_taken", "ar"), buttons.Body);
    }

    [Fact]
    public void T14_change_time_returns_three_fresh_slots()
    {
        var r = Machine.Handle(ConfirmTurn("book:change", new[] { Chosen() }));
        Assert.Equal(ConversationState.AwaitingSlot, r.State);
        Assert.Null(r.Booking);
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal(3, buttons.Buttons.Count);
        Assert.Equal(3, r.OfferedSlots!.Count);
    }

    [Fact]
    public void T15_cancel_acknowledges_with_a_single_message()
    {
        var r = Machine.Handle(ConfirmTurn("book:cancel", new[] { Chosen() }));
        Assert.Equal(ConversationState.AwaitingService, r.State);
        Assert.Null(r.Booking);
        Assert.Equal(BotMessages.Get("cancel_ack", "ar"), Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    // --- insurance (answered from the clinic's accepted list) ---

    private static ConversationTurn InsuranceTurn(string? insurer) => new(
        ConversationState.AwaitingService, "ar", 0, MessageType.Text,
        new IntentResult(Intent.Insurance, 0.8, MatchedInsurer: insurer), "ar", Services, Clinic);

    [Fact]
    public void Insurance_accepted_answers_yes_and_keeps_state()
    {
        var r = Machine.Handle(InsuranceTurn("Daman"));
        Assert.Equal(ConversationState.AwaitingService, r.State);
        Assert.Contains("Daman", Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    [Fact]
    public void Insurance_not_accepted_hands_off()
    {
        var r = Machine.Handle(InsuranceTurn("Oman Insurance"));
        Assert.Equal(ConversationState.Handoff, r.State);
        Assert.Equal(HandoffReason.PatientRequest, r.HandoffReason);
        Assert.Contains("Oman Insurance", Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    [Fact]
    public void Insurance_generic_lists_the_accepted_insurers()
    {
        var body = Assert.IsType<TextMessage>(Assert.Single(Machine.Handle(InsuranceTurn(null)).Plan.Messages)).Body;
        Assert.Contains("Daman", body);
        Assert.Contains("AXA", body);
    }

    [Fact]
    public void Confirm_appends_pre_instructions_when_the_service_has_them()
    {
        var chosen = Chosen();
        var turn = new ConversationTurn(
            ConversationState.AwaitingConfirm, "ar", 0, MessageType.Interactive,
            new IntentResult(Intent.Unknown, 0.0), "ar", Services, Clinic,
            ReplyId: "book:confirm", PendingServiceId: WhiteningId, WorkingHours: Hours(),
            BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            OfferedSlots: new[] { chosen });
        var r = Machine.Handle(turn);
        Assert.Equal(ConversationState.Booked, r.State);
        Assert.Equal(2, r.Plan.Messages.Count); // confirmation + pre-instructions
        Assert.Contains("تعليمات قبل الموعد", Assert.IsType<TextMessage>(r.Plan.Messages[1]).Body);
    }

    // --- Part B: conversational layer (cancel-always, free-text time, clarify, name) ---

    private static ConversationTurn FreeTextBook(
        string code, DateOnly? date, TimeOnly? time,
        ConversationState state = ConversationState.AwaitingService, string? name = null)
        => new(state, "ar", 0, MessageType.Text,
            new IntentResult(Intent.BookService, 0.9, code, RequestedDate: date, RequestedTime: time),
            "ar", Services, Clinic,
            WorkingHours: Hours(), BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero), // Mon 10:00 Dubai
            Text: "عاوز احجز", PatientName: name);

    [Fact]
    public void Free_text_book_with_an_available_time_goes_straight_to_summary()
    {
        var r = Machine.Handle(FreeTextBook("cleaning", new DateOnly(2026, 12, 21), new TimeOnly(14, 0)));
        Assert.Equal(ConversationState.AwaitingConfirm, r.State);
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal("book:confirm", buttons.Buttons[0].Id);
        Assert.Equal(CleaningId, r.PendingServiceId);
        Assert.NotNull(r.OfferedSlots); // the chosen slot is remembered for confirm
    }

    [Fact]
    public void Free_text_book_with_an_unavailable_time_offers_nearest_and_says_so()
    {
        // 03:00 is before opening -> not available -> offer the nearest with a preface.
        var r = Machine.Handle(FreeTextBook("cleaning", new DateOnly(2026, 12, 21), new TimeOnly(3, 0)));
        Assert.Equal(ConversationState.AwaitingSlot, r.State);
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal("slot:1", buttons.Buttons[0].Id);
        Assert.StartsWith("الوقت اللي طلبته مش متاح", buttons.Body);
        Assert.Equal(CleaningId, r.PendingServiceId);
    }

    [Fact]
    public void Free_text_book_without_a_time_offers_slots_for_the_service()
    {
        var r = Machine.Handle(FreeTextBook("cleaning", null, null));
        Assert.Equal(ConversationState.AwaitingSlot, r.State);
        Assert.Equal(CleaningId, r.PendingServiceId);
        Assert.Equal(3, r.OfferedSlots!.Count);
    }

    [Fact]
    public void Cancel_word_cancels_from_confirm_and_is_never_read_as_yes()
    {
        var turn = new ConversationTurn(
            ConversationState.AwaitingConfirm, "ar", 0, MessageType.Text,
            new IntentResult(Intent.Unknown, 0.0), "ar", Services, Clinic,
            PendingServiceId: CleaningId, WorkingHours: Hours(), BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            OfferedSlots: new[] { Chosen() }, Text: "لا خلاص"); // a refusal, as free text
        var r = Machine.Handle(turn);
        Assert.Equal(ConversationState.AwaitingService, r.State);
        Assert.Null(r.Booking);
        Assert.Equal(BotMessages.Get("cancel_ack", "ar"), Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    [Fact]
    public void Low_confidence_guess_asks_to_confirm_the_service_instead_of_a_menu()
    {
        var turn = new ConversationTurn(
            ConversationState.AwaitingService, "ar", 0, MessageType.Text,
            new IntentResult(Intent.Unknown, 0.3, ServiceCode: "cleaning"), "ar", Services, Clinic,
            WorkingHours: Hours(), BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            Text: "اسناني بتوجعني من التلج");
        var r = Machine.Handle(turn);
        Assert.Equal(ConversationState.AwaitingService, r.State);
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal("svc:cleaning", buttons.Buttons[0].Id); // "yes" reuses the service-pick route
        Assert.Contains("تنظيف", buttons.Body);               // names what we understood
    }

    [Fact]
    public void A_real_name_is_used_in_the_booking_step()
    {
        var r = Machine.Handle(FreeTextBook("cleaning", null, null, name: "محمود"));
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Contains("محمود", buttons.Body);
    }

    [Fact]
    public void FindAvailableSlotAt_rejects_a_taken_time_and_accepts_a_free_one()
    {
        var slots = new SlotService();
        var now = new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero);
        var mon14 = new DateTime(2026, 12, 21, 14, 0, 0); // Dubai local

        var free = slots.FindAvailableSlotAt(mon14, 30, Hours(), Array.Empty<BookedSlot>(), Clinic, now);
        Assert.NotNull(free);

        var start = free!.StartUtc;
        var taken = slots.FindAvailableSlotAt(mon14, 30, Hours(), new[] { new BookedSlot(start, start.AddMinutes(30)) }, Clinic, now);
        Assert.Null(taken);

        // 03:00 is before opening and the lead window -> never offered.
        Assert.Null(slots.FindAvailableSlotAt(new DateTime(2026, 12, 21, 3, 0, 0), 30, Hours(), Array.Empty<BookedSlot>(), Clinic, now));
    }

    [Fact]
    public void Confirm_without_a_phone_asks_for_it_and_does_not_book()
    {
        var r = Machine.Handle(ConfirmTurn("book:confirm", new[] { Chosen() }, phoneMissing: true));
        Assert.Equal(ConversationState.AwaitingConfirm, r.State);
        Assert.Null(r.Booking);
        Assert.Equal(BotMessages.Get("ask_phone", "ar"), Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body);
        Assert.NotNull(r.OfferedSlots); // chosen slot kept until the number arrives
    }

    [Fact]
    public void A_phone_typed_at_confirm_completes_the_booking()
    {
        // The extractor returned the number (processor stored it -> PhoneMissing false).
        var turn = new ConversationTurn(
            ConversationState.AwaitingConfirm, "ar", 0, MessageType.Text,
            new IntentResult(Intent.Unknown, 0.0, ProvidedPhone: "201234567890"), "ar", Services, Clinic,
            PendingServiceId: CleaningId, WorkingHours: Hours(), BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            OfferedSlots: new[] { Chosen() }, Text: "201234567890", PhoneMissing: false);
        var r = Machine.Handle(turn);
        Assert.Equal(ConversationState.Booked, r.State);
        Assert.NotNull(r.Booking);
    }

    // --- recording bug fixes (instinct #2) ---

    [Fact]
    public void Prices_is_answered_mid_confirm_and_keeps_the_booking() // #2b
    {
        var turn = new ConversationTurn(
            ConversationState.AwaitingConfirm, "ar", 0, MessageType.Text,
            new IntentResult(Intent.Prices, 0.8), "ar", Services, Clinic,
            PendingServiceId: CleaningId, OfferedSlots: new[] { Chosen() }, Text: "طب الأسعار ايه طب");
        var r = Machine.Handle(turn);
        Assert.Equal(ConversationState.AwaitingConfirm, r.State);   // booking context kept
        Assert.Contains("٢٥٠", Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body);
        Assert.Equal(CleaningId, r.PendingServiceId);
    }

    [Fact]
    public void Cancel_beats_a_clear_intent() // #2b precedence: cancel > clear intent
    {
        var turn = new ConversationTurn(
            ConversationState.AwaitingConfirm, "ar", 0, MessageType.Text,
            new IntentResult(Intent.Prices, 0.8), "ar", Services, Clinic,
            PendingServiceId: CleaningId, OfferedSlots: new[] { Chosen() }, Text: "لا خلاص الغاء");
        var r = Machine.Handle(turn);
        Assert.Equal(ConversationState.AwaitingService, r.State);   // cancelled, not priced
        Assert.Equal(BotMessages.Get("cancel_ack", "ar"), Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    [Fact]
    public void Confirm_step_unrecognized_input_gives_options_not_a_repeat() // #2a
    {
        var turn = new ConversationTurn(
            ConversationState.AwaitingConfirm, "ar", 0, MessageType.Text,
            new IntentResult(Intent.Unknown, 0.0), "ar", Services, Clinic,
            PendingServiceId: CleaningId, OfferedSlots: new[] { Chosen() }, Text: "ممم مش عارف يعني");
        var r = Machine.Handle(turn);
        Assert.Equal(ConversationState.AwaitingConfirm, r.State);
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal(BotMessages.Get("not_understood_confirm", "ar"), buttons.Body);
        Assert.Equal("book:confirm", buttons.Buttons[0].Id);
        Assert.Null(r.Booking);
    }

    [Fact]
    public void Affirmative_in_slot_step_accepts_the_first_offer() // #2c
    {
        var turn = new ConversationTurn(
            ConversationState.AwaitingSlot, "ar", 0, MessageType.Text,
            new IntentResult(Intent.Unknown, 0.0), "ar", Services, Clinic,
            PendingServiceId: CleaningId, WorkingHours: Hours(), BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            OfferedSlots: new[] { Chosen() }, Text: "طيب خليها");
        var r = Machine.Handle(turn);
        Assert.Equal(ConversationState.AwaitingConfirm, r.State);   // straight to the summary
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages)); // one message
        Assert.Equal("book:confirm", buttons.Buttons[0].Id);
    }

    [Fact]
    public void Unavailable_requested_time_names_the_nearest_not_a_silent_repeat() // #2d
    {
        var turn = new ConversationTurn(
            ConversationState.AwaitingSlot, "ar", 0, MessageType.Text,
            new IntentResult(Intent.Unknown, 0.0), "ar", Services, Clinic,
            PendingServiceId: CleaningId, WorkingHours: Hours(), BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            OfferedSlots: new[] { Chosen() }, Text: "مفيش خمس؟");
        var r = Machine.Handle(turn);
        Assert.Equal(ConversationState.AwaitingSlot, r.State);
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.StartsWith("الوقت اللي طلبته مش متاح", buttons.Body); // says it's unavailable
        Assert.Contains(Chosen().LabelAr, buttons.Body);            // names the nearest
    }

    // --- guardrails (instinct: five from the recording) ---

    [Fact]
    public void Service_in_the_draft_is_not_flipped_by_a_bare_time() // #1 the dangerous one
    {
        // Draft service is cleaning (250 / 30 min). The patient sends only a time and
        // the extractor wrongly proposes another service. A field already set may only
        // change when the message explicitly names a different one — so the service and
        // the price must be untouched. A wrong service = wrong price and wrong treatment.
        // No offer is outstanding here, so the time resolves against real availability
        // and the reply is a summary — which is where a flipped service would show.
        var turn = new ConversationTurn(
            ConversationState.AwaitingBookIntent, "ar", 0, MessageType.Text,
            new IntentResult(Intent.BookService, 0.9, "whitening",
                RequestedDate: new DateOnly(2026, 12, 21), RequestedTime: new TimeOnly(14, 0)),
            "ar", Services, Clinic,
            PendingServiceId: CleaningId, WorkingHours: Hours(), BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            Text: "٢:٠٠"); // a bare time: names no service

        var r = Machine.Handle(turn);

        Assert.Equal(CleaningId, r.PendingServiceId);
        var body = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages)).Body;
        Assert.Contains("تنظيف الأسنان", body);
        Assert.DoesNotContain("تبييض", body);
        Assert.Contains("٢٥٠", body);   // price unchanged
        Assert.DoesNotContain("٩٠٠", body);
    }

    [Fact]
    public void An_unavailable_requested_time_is_never_silently_confirmed() // #2
    {
        // 5 PM is taken. The patient must be told it is unavailable and offered the real
        // nearest ones — never handed a confirmation for a time they did not accept.
        var fivePmUtc = new DateTime(2026, 12, 21, 13, 0, 0, DateTimeKind.Utc); // 17:00 Dubai
        var turn = new ConversationTurn(
            ConversationState.AwaitingSlot, "ar", 0, MessageType.Text,
            new IntentResult(Intent.BookService, 0.9, "cleaning",
                RequestedDate: new DateOnly(2026, 12, 21), RequestedTime: new TimeOnly(17, 0)),
            "ar", Services, Clinic,
            PendingServiceId: CleaningId, WorkingHours: Hours(),
            BookedSlots: new[] { new BookedSlot(fivePmUtc, fivePmUtc.AddMinutes(30)) },
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            Text: "عايز الساعة ٥");

        var r = Machine.Handle(turn);

        Assert.Equal(ConversationState.AwaitingSlot, r.State); // offering, NOT confirming
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.StartsWith("الوقت اللي طلبته مش متاح", buttons.Body);
        Assert.Equal("slot:1", buttons.Buttons[0].Id);
        Assert.Null(r.Booking);
    }

    [Fact]
    public void Restating_the_service_during_confirmation_keeps_the_accepted_time() // #3 + merge rule
    {
        // A message naming no time must not reset a time the patient already accepted,
        // and the summary must not be sent again.
        var turn = new ConversationTurn(
            ConversationState.AwaitingConfirm, "ar", 0, MessageType.Text,
            new IntentResult(Intent.BookService, 0.9, "cleaning"), "ar", Services, Clinic,
            PendingServiceId: CleaningId, WorkingHours: Hours(), BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            OfferedSlots: new[] { Chosen() }, Text: "عايز تنظيف");

        var r = Machine.Handle(turn);

        Assert.Equal(ConversationState.AwaitingConfirm, r.State);
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal(BotMessages.Get("confirm_still_pending", "ar"), buttons.Body); // not the summary
        Assert.Equal(Chosen().StartUtc, Assert.Single(r.OfferedSlots!).StartUtc);   // time kept
    }

    [Fact]
    public void Change_the_time_offers_slots_for_the_same_service() // #4
    {
        var turn = new ConversationTurn(
            ConversationState.Booked, "ar", 0, MessageType.Text,
            new IntentResult(Intent.Unknown, 0.0), "ar", Services, Clinic,
            PendingServiceId: CleaningId, WorkingHours: Hours(), BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            Text: "ممكن تغير ميعاد؟");

        var r = Machine.Handle(turn);

        Assert.Equal(ConversationState.AwaitingSlot, r.State);   // alternate slots, not a restart
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal("slot:1", buttons.Buttons[0].Id);
        Assert.Equal(CleaningId, r.PendingServiceId);            // same service
    }

    [Fact]
    public void A_day_and_time_message_is_a_time_request_not_gibberish() // #5
    {
        var turn = new ConversationTurn(
            ConversationState.AwaitingConfirm, "ar", 0, MessageType.Text,
            new IntentResult(Intent.Unknown, 0.0), "ar", Services, Clinic,
            PendingServiceId: CleaningId, WorkingHours: Hours(), BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            OfferedSlots: new[] { Chosen() }, Text: "مفيش الخميس ٥");

        var r = Machine.Handle(turn);

        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.NotEqual(BotMessages.Get("not_understood_confirm", "ar"), buttons.Body);
        Assert.StartsWith("الوقت اللي طلبته مش متاح", buttons.Body);
    }

    [Theory]
    [InlineData("ايوة")]
    [InlineData("أيوة")]
    [InlineData("ايوه")]
    [InlineData("أيوه")]
    [InlineData("تمام")]
    [InlineData("ماشي")]
    [InlineData("اوك")]
    [InlineData("أوك")]
    [InlineData("أكيد")]
    [InlineData("نعم")]
    [InlineData("yes")]
    public void Affirmative_spellings_confirm_the_booking(string text)
    {
        var turn = new ConversationTurn(
            ConversationState.AwaitingConfirm, "ar", 0, MessageType.Text,
            new IntentResult(Intent.Unknown, 0.0), "ar", Services, Clinic,
            PendingServiceId: CleaningId, WorkingHours: Hours(), BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            OfferedSlots: new[] { Chosen() }, Text: text);

        var r = Machine.Handle(turn);

        Assert.Equal(ConversationState.Booked, r.State);
        Assert.NotNull(r.Booking);
    }

    [Theory]
    [InlineData("مش ماشي")]
    [InlineData("مش أكيد")]
    [InlineData("مش تمام")]
    [InlineData("not ok")]
    public void A_negated_agreement_never_confirms_the_booking(string text)
    {
        var turn = new ConversationTurn(
            ConversationState.AwaitingConfirm, "ar", 0, MessageType.Text,
            new IntentResult(Intent.Unknown, 0.0), "ar", Services, Clinic,
            PendingServiceId: CleaningId, WorkingHours: Hours(), BookedSlots: Array.Empty<BookedSlot>(),
            NowUtc: new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero),
            OfferedSlots: new[] { Chosen() }, Text: text);

        var r = Machine.Handle(turn);

        Assert.NotEqual(ConversationState.Booked, r.State);
        Assert.Null(r.Booking);
    }

    [Fact]
    public void Every_service_row_carries_its_own_service_id()
    {
        var list = Assert.IsType<ListMessage>(Assert.Single(Run(ConversationState.New, Intent.Greeting).Plan.Messages));
        Assert.NotEmpty(list.Sections[0].Rows);
        foreach (var row in list.Sections[0].Rows)
        {
            Assert.StartsWith("svc:", row.Id);
            var service = Services.Single(s => s.Code == row.Id["svc:".Length..]);
            Assert.Equal(service.NameAr, row.Title); // the id and the title are the same service
        }
    }

    [Fact]
    public void Tapping_a_service_row_opens_that_exact_service()
    {
        var r = Machine.Handle(new ConversationTurn(
            ConversationState.AwaitingService, "ar", 0, MessageType.Interactive,
            new IntentResult(Intent.ServiceInquiry, 1.0, "whitening"), "ar", Services, Clinic,
            ReplyId: "svc:whitening", Text: "تبييض الأسنان"));

        Assert.Equal(WhiteningId, r.PendingServiceId);
        Assert.Contains("٩٠٠", Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    [Fact]
    public void Name_prefix_uses_only_the_first_word() // instinct #3
    {
        var r = Machine.Handle(FreeTextBook("cleaning", null, null, name: "Mahmood Mido"));
        var buttons = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Contains("Mahmood", buttons.Body);
        Assert.DoesNotContain("Mahmood Mido", buttons.Body);
    }
}
