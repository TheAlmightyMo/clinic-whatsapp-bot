using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Conversation;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;
using Xunit;

namespace ClinicBot.Tests;

/// <summary>
/// One scenario per finding from the hand-testing session, so each is reproduced
/// before it is fixed and can never return silently.
/// </summary>
public class RecordingScenarioTests
{
    private static readonly Guid CleaningId = Guid.NewGuid();
    private static readonly Guid WhiteningId = Guid.NewGuid();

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
        new Service { Id = WhiteningId, Code = "whitening", NameAr = "تبييض الأسنان", NameEn = "Teeth whitening", DescriptionAr = "تبييض", DescriptionEn = "Whitening", DurationMinutes = 60, PriceAmount = 900, IsActive = true, SortOrder = 2 },
    };

    private static List<WorkingHour> Hours()
    {
        static WorkingHour Open(short d) => new() { DayOfWeek = d, IsClosed = false, OpensAt = new TimeOnly(9, 0), ClosesAt = new TimeOnly(18, 0) };
        static WorkingHour Closed(short d) => new() { DayOfWeek = d, IsClosed = true };
        return new List<WorkingHour> { Open(6), Open(0), Open(1), Open(2), Open(3), Open(4), Closed(5) };
    }

    private static readonly DateTimeOffset MondayTen = new(2026, 12, 21, 6, 0, 0, TimeSpan.Zero); // 10:00 Dubai
    private static readonly SlotService Slots = new();
    private static readonly ConversationStateMachine Machine = new(Slots);

    // Monday 21 December 2026 unless another day is named (23 = Wednesday).
    private static OfferedSlot Offer(int hour, int minute = 0, int day = 21)
    {
        var startUtc = new DateTime(2026, 12, day, hour - 4, minute, 0, DateTimeKind.Utc); // Dubai = UTC+4
        var (ar, en) = Slots.Label(startUtc, Clinic);
        return new OfferedSlot(startUtc, ar, en, ar, en);
    }

    private static ConversationTurn Turn(
        ConversationState state, IntentResult intent, string text,
        IReadOnlyList<OfferedSlot>? offered = null, NearestBooking? booking = null,
        IReadOnlyList<BookedSlot>? booked = null)
        => new(state, "ar", 0, MessageType.Text, intent, "ar", Services, Clinic,
            NearestAppointment: booking,
            PendingServiceId: CleaningId, WorkingHours: Hours(),
            BookedSlots: booked ?? Array.Empty<BookedSlot>(),
            NowUtc: MondayTen, OfferedSlots: offered, Text: text, PatientName: "Mahmood Mido");

    // #1 — an acknowledgement at the confirmation step is an acceptance, not thanks.
    [Fact]
    public void Scenario_1_tamam_at_the_confirm_step_books_even_if_the_model_calls_it_thanks()
    {
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingConfirm,
            new IntentResult(Intent.Thanks, 0.9), // what Gemini actually returned
            "تمام", offered: new[] { Offer(12) }));

        Assert.Equal(ConversationState.Booked, r.State);
        Assert.NotNull(r.Booking);
    }

    // #2 — cancelling a CONFIRMED booking names it and marks it for cancellation, so a
    // later lookup can never surface it.
    [Fact]
    public void Scenario_2_cancelling_a_confirmed_booking_cancels_that_booking()
    {
        var live = new NearestBooking("SL-1001", Offer(12).StartUtc, "تنظيف الأسنان", "Scaling & polishing");
        var r = Machine.Handle(Turn(
            ConversationState.Booked, new IntentResult(Intent.Unknown, 0.0), "الغي الحجز", booking: live));

        Assert.Equal("SL-1001", r.CancelsBookingNumber);
        var body = Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body;
        Assert.Contains("SL-1001", body);                                  // names what was cancelled
        Assert.NotEqual(BotMessages.Get("cancel_ack", "ar"), body);         // never "no booking"
    }

    [Fact]
    public void Scenario_2b_with_no_live_booking_the_lookup_says_so_plainly()
    {
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingService, new IntentResult(Intent.MyAppointment, 0.9), "حجزت؟"));

        Assert.Equal(BotMessages.Get("my_appointment_none", "ar"),
            Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    // #3 — the 12 o'clock boundary.
    [Theory]
    [InlineData(0, 0, "صباحاً", "AM", 12)]   // midnight
    [InlineData(12, 0, "مساءً", "PM", 12)]   // noon
    [InlineData(12, 30, "مساءً", "PM", 12)]
    [InlineData(9, 0, "صباحاً", "AM", 9)]
    [InlineData(13, 30, "مساءً", "PM", 1)]
    public void Scenario_3_the_twelve_oclock_boundary_is_labelled_correctly(
        int hour, int minute, string arMeridiem, string enMeridiem, int shownHour)
    {
        var startUtc = new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc).AddHours(hour - 4).AddMinutes(minute);
        var (ar, en) = Slots.Label(startUtc, Clinic);

        Assert.Contains(arMeridiem, ar);
        Assert.Contains(enMeridiem, en);
        Assert.Contains(shownHour.ToString(System.Globalization.CultureInfo.InvariantCulture), en);
    }

    [Fact]
    public void Scenario_3b_a_composed_reply_may_not_flip_am_and_pm()
    {
        var facts = new ReplyFacts("booking_summary", "تنظيف الأسنان", 250m, "AED", 30,
            SlotLabel: "الاثنين ٢١ ديسمبر، ١٢:٠٠ مساءً");
        const string fallback = "الوقت: الاثنين ٢١ ديسمبر، ١٢:٠٠ مساءً";

        Assert.False(ReplyValidator.IsFaithful("موعدك الاثنين ٢١ ديسمبر ١٢:٠٠ صباحاً.", facts, fallback));
        Assert.True(ReplyValidator.IsFaithful("موعدك الاثنين ٢١ ديسمبر ١٢:٠٠ مساءً.", facts, fallback));
    }

    // #4 / #6 — a time that is NOT REALLY AVAILABLE is never booked. The three shown are
    // a shortlist, not the boundary of availability (#8), so being outside them is not a
    // reason to refuse; being taken, closed or too soon is.
    [Fact]
    public void Scenario_4_a_time_that_is_not_really_available_is_never_booked()
    {
        // 15:30 Monday is taken, and it was not among the three offered either.
        var takenUtc = new DateTime(2026, 12, 21, 11, 30, 0, DateTimeKind.Utc); // 15:30 Dubai
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingSlot,
            new IntentResult(Intent.BookService, 0.9, "cleaning", RequestedTime: new TimeOnly(15, 30)),
            "٣:٣٠", offered: new[] { Offer(12), Offer(12, 30), Offer(13) },
            booked: new[] { new BookedSlot(takenUtc, takenUtc.AddMinutes(30)) }));

        Assert.Equal(ConversationState.AwaitingSlot, r.State);
        Assert.Null(r.Booking);
        Assert.Contains("الوقت اللي طلبته مش متاح",
            Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    // #8 — the shortlist is a convenience, not the boundary of availability. Three slots
    // are shown because only three reply buttons fit; the day holds far more. A free time
    // the patient asks for must be BOOKED, not refused for having been left off the list.
    [Fact]
    public void Scenario_8_a_fourth_free_slot_on_the_same_day_is_booked_not_refused()
    {
        var offers = new[] { Offer(12), Offer(12, 30), Offer(13) };
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingSlot,
            new IntentResult(Intent.BookService, 0.9, "cleaning", RequestedTime: new TimeOnly(15, 30)),
            "ممكن ٣:٣٠؟", offered: offers));

        Assert.Equal(ConversationState.AwaitingConfirm, r.State);
        var chosen = Assert.Single(r.OfferedSlots!);
        Assert.Equal(new DateTime(2026, 12, 21, 11, 30, 0, DateTimeKind.Utc), chosen.StartUtc); // 15:30 Dubai
        Assert.DoesNotContain(chosen.StartUtc, offers.Select(o => o.StartUtc));                 // genuinely a fourth
        Assert.Contains("book:confirm",
            Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages)).Buttons.Select(b => b.Id));
    }

    // The display decision that follows #8: three buttons for the nearest slots, plus one
    // line stating the real range, so the shortlist never reads as the whole of
    // availability. Both halves asserted in one place, with the booking that proves the
    // line is true rather than decorative.
    [Fact]
    public void The_offer_carries_three_buttons_and_the_range_line()
    {
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingBookIntent, new IntentResult(Intent.Unknown, 0.0), "ايوة"));

        var offer = Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal(3, offer.Buttons.Count);
        Assert.Equal(new[] { "slot:1", "slot:2", "slot:3" }, offer.Buttons.Select(b => b.Id));

        // The real hours (09:00-18:00) and the real slot size (30), not a hardcoded range.
        Assert.Contains("٩ صباحاً", offer.Body);
        Assert.Contains("٦ مساءً", offer.Body);
        Assert.Contains("٣٠", offer.Body);
        Assert.Equal(r.Facts!.BookingRange, offer.Body.Split('\n')[^1]); // the last line, and in the facts
    }

    [Fact]
    public void A_time_inside_the_range_but_not_among_the_three_is_booked()
    {
        // Exactly what the range line invites: the patient reads "any time from 9 to 6"
        // and types one the buttons never showed.
        var offer = Machine.Handle(Turn(
            ConversationState.AwaitingBookIntent, new IntentResult(Intent.Unknown, 0.0), "ايوة"));
        var shown = offer.OfferedSlots!;

        var typed = Machine.Handle(Turn(
            ConversationState.AwaitingSlot,
            new IntentResult(Intent.BookService, 0.9, "cleaning", RequestedTime: new TimeOnly(17, 0)),
            "ممكن ٥ بالظبط؟", offered: shown));

        Assert.Equal(ConversationState.AwaitingConfirm, typed.State);
        var chosen = Assert.Single(typed.OfferedSlots!);
        Assert.Equal(new DateTime(2026, 12, 21, 13, 0, 0, DateTimeKind.Utc), chosen.StartUtc); // 17:00 Dubai
        Assert.DoesNotContain(chosen.StartUtc, shown.Select(s => s.StartUtc));
    }

    [Fact]
    public void Scenario_8b_a_fourth_slot_with_no_day_named_stays_on_the_offered_day()
    {
        // The offer is about WEDNESDAY. A bare time answering it means Wednesday, so
        // resolving against "today" (Monday) would move the day behind the patient's back.
        var offers = new[] { Offer(10, 0, 23), Offer(10, 30, 23), Offer(11, 0, 23) };
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingSlot,
            new IntentResult(Intent.BookService, 0.9, "cleaning", RequestedTime: new TimeOnly(16, 0)),
            "ممكن ٤ العصر؟", offered: offers));

        Assert.Equal(ConversationState.AwaitingConfirm, r.State);
        Assert.Equal(new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc),      // Wed 16:00 Dubai
            Assert.Single(r.OfferedSlots!).StartUtc);
    }

    [Fact]
    public void Scenario_4b_a_time_that_was_offered_is_booked_as_offered()
    {
        var offers = new[] { Offer(12), Offer(12, 30), Offer(13) };
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingSlot,
            new IntentResult(Intent.BookService, 0.9, "cleaning", RequestedTime: new TimeOnly(12, 30)),
            "١٢:٣٠", offered: offers));

        Assert.Equal(ConversationState.AwaitingConfirm, r.State);
        Assert.Equal(offers[1].StartUtc, Assert.Single(r.OfferedSlots!).StartUtc);
    }

    [Fact]
    public void Scenario_6_a_bare_hour_selects_the_offered_slot_at_that_hour()
    {
        var offers = new[] { Offer(10), Offer(12), Offer(13) };
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingSlot, new IntentResult(Intent.Unknown, 0.0), "خليه ١٠", offered: offers));

        Assert.Equal(ConversationState.AwaitingConfirm, r.State);
        Assert.Equal(offers[0].StartUtc, Assert.Single(r.OfferedSlots!).StartUtc);
    }

    [Fact]
    public void Scenario_6b_a_bare_hour_that_matches_no_offer_asks_instead_of_confirming()
    {
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingSlot, new IntentResult(Intent.Unknown, 0.0), "خليه ١٠",
            offered: new[] { Offer(9), Offer(12), Offer(13, 30) }));

        Assert.Equal(ConversationState.AwaitingSlot, r.State);
        Assert.Null(r.Booking);
    }

    // #5 — one price source for the card, the summary and the list row.
    [Fact]
    public void Scenario_5_card_summary_and_list_quote_the_same_price()
    {
        var card = Machine.Handle(Turn(
            ConversationState.AwaitingService, new IntentResult(Intent.ServiceInquiry, 1.0, "cleaning"), "تنظيف الأسنان"));
        var summary = Machine.Handle(Turn(
            ConversationState.AwaitingSlot,
            new IntentResult(Intent.BookService, 0.9, "cleaning", RequestedTime: new TimeOnly(12, 0)),
            "١٢:٠٠", offered: new[] { Offer(12) }));
        var list = Machine.Handle(Turn(
            ConversationState.New, new IntentResult(Intent.Greeting, 0.8), "السلام عليكم"));

        var price = Services.Single(s => s.Id == CleaningId).PriceAmount; // the one source
        Assert.Equal(250m, price);
        Assert.Contains("٢٥٠", Assert.IsType<ButtonMessage>(Assert.Single(card.Plan.Messages)).Body);
        Assert.Contains("٢٥٠", Assert.IsType<ButtonMessage>(Assert.Single(summary.Plan.Messages)).Body);
        var row = Assert.IsType<ListMessage>(Assert.Single(list.Plan.Messages)).Sections[0].Rows
            .Single(r => r.Id == "svc:cleaning");
        Assert.Contains("٢٥٠", row.Description);
    }

    // #9 — the day is never moved silently.
    [Fact]
    public void Scenario_9_a_time_blocked_today_does_not_jump_to_another_day()
    {
        // 14:00 Monday is taken; the reply must say so, not confirm Tuesday 14:00.
        var takenUtc = new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc); // 14:00 Dubai
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingBookIntent,
            new IntentResult(Intent.BookService, 0.9, "cleaning", RequestedTime: new TimeOnly(14, 0)),
            "خليه ٢:٠٠",
            booked: new[] { new BookedSlot(takenUtc, takenUtc.AddMinutes(30)) }));

        Assert.Null(r.Booking);
        Assert.Contains("الوقت اللي طلبته مش متاح",
            Assert.IsType<ButtonMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    // #10 — the facts carry the first name only.
    [Fact]
    public void Scenario_10_facts_carry_the_first_name_only()
    {
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingService, new IntentResult(Intent.ServiceInquiry, 1.0, "cleaning"), "تنظيف الأسنان"));

        Assert.Equal("Mahmood", r.Facts!.PatientName);
    }

    // #12 — cancel words absorb Arabic verb prefixes.
    [Theory]
    [InlineData("ممكن تكنسل")]
    [InlineData("كنسل الحجز")]
    [InlineData("عايز الغاء الحجز")]
    public void Scenario_12_cancel_words_absorb_verb_prefixes(string text)
    {
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingConfirm, new IntentResult(Intent.Unknown, 0.0), text,
            offered: new[] { Offer(12) }));

        Assert.Equal(ConversationState.AwaitingService, r.State);
        Assert.Null(r.Booking);
    }

    [Fact]
    public void Scenario_12b_an_unrelated_word_ending_in_an_agreement_is_not_agreement()
    {
        // "اهتمام" ends with "تمام" but is not a yes.
        var r = Machine.Handle(Turn(
            ConversationState.AwaitingConfirm, new IntentResult(Intent.Unknown, 0.0), "شكراً على اهتمامكم",
            offered: new[] { Offer(12) }));

        Assert.NotEqual(ConversationState.Booked, r.State);
        Assert.Null(r.Booking);
    }
}
