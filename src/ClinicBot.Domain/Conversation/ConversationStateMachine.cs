using System.Text;
using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;

namespace ClinicBot.Domain.Conversation;

/// <summary>The patient's nearest upcoming booked appointment, for "my appointment" (T20).</summary>
public sealed record NearestBooking(string BookingNumber, DateTime StartUtc, string NameAr, string NameEn);

/// <summary>Everything one turn needs to decide a transition.</summary>
public sealed record ConversationTurn(
    ConversationState CurrentState,
    string CurrentLanguage,
    int UnknownStreak,
    MessageType MessageType,
    IntentResult Intent,
    string DetectedLanguage,
    IReadOnlyList<Service> Services,
    Clinic Clinic,
    NearestBooking? NearestAppointment = null,
    string? ReplyId = null,
    Guid? PendingServiceId = null,
    IReadOnlyList<WorkingHour>? WorkingHours = null,
    IReadOnlyList<BookedSlot>? BookedSlots = null,
    DateTimeOffset NowUtc = default,
    int SlotRound = 0,
    IReadOnlyList<OfferedSlot>? OfferedSlots = null,
    string? Text = null,
    // PatientName: the patient's name when it looks real (instinct #4); null otherwise,
    // so templates stay neutral rather than greeting a username like "Mahmood_Mido25".
    string? PatientName = null,
    // PhoneMissing: no usable phone on file (WaId null and none supplied yet). The
    // confirmation step then asks for it in one sentence (instinct #1/#2) — no new state.
    bool PhoneMissing = false);

/// <summary>
/// The only place conversations.state changes (CONSTITUTION art. 6). Pure and
/// side-effect free. Session 5 covered T1–T5, T20, handoff and media; Session 6
/// adds the booking path T6/T7 (book:now -> three real slots -> AwaitingSlot) and
/// T9 (slot:n -> booking summary -> AwaitingConfirm). Three slot buttons are shown
/// (per DEMO_SCRIPT 0:30), using all three WhatsApp button slots; "more times"
/// (T10/T11) has no button and is triggered by typing ("مواعيد تانية" / "another
/// time"), paging to the next three slots up to three rounds then offering team
/// help. No booking is written here — that is the caller's job once a result
/// carries a <see cref="BookingRequest"/> (Session 7).
/// </summary>
public sealed class ConversationStateMachine
{
    private readonly SlotService _slotService;

    public ConversationStateMachine(SlotService slotService) => _slotService = slotService;

    public TransitionResult Handle(ConversationTurn turn)
    {
        var lang = turn.DetectedLanguage;

        // A human owns a handed-off conversation, so the bot says nothing at all — not
        // even a cancel acknowledgement (instinct #7). A closed one is silent too and
        // reopens as New, so the next message starts a fresh conversation (instinct #8).
        if (turn.CurrentState == ConversationState.Handoff)
        {
            return Keep(turn, lang, OutboundPlan.Empty);
        }

        if (turn.CurrentState == ConversationState.Closed)
        {
            return Reopen(turn, lang);
        }

        if (turn.MessageType == MessageType.Sticker)
        {
            return Keep(turn, lang, OutboundPlan.Empty); // silence (section 6)
        }

        if (IsUnsupportedMedia(turn.MessageType))
        {
            return Keep(turn, lang, OutboundPlan.Of(new TextMessage(BotMessages.Get("unsupported_media", lang))));
        }

        // A refusal or a cancel word cancels, in every state — never read as agreement
        // (instinct #6). The confirm step therefore cannot mistake "no, forget it" for yes.
        if (IsCancel(turn))
        {
            return Cancel(turn, lang);
        }

        switch (turn.Intent.Intent)
        {
            case Intent.Emergency:
                return Handoff(turn, lang, HandoffReason.Emergency, "emergency_notice");
            case Intent.MedicalQuestion:
                return Handoff(turn, lang, HandoffReason.MedicalQuestion, "medical_redirect");
            case Intent.RequestHuman:
                return Handoff(turn, lang, HandoffReason.PatientRequest, "handoff_notice");
            case Intent.MyAppointment:
                return MyAppointment(turn, lang); // T20
            case Intent.Insurance:
                return HandleInsurance(turn, lang);

            // Clear info intents, answered from ANY state (instinct #2b: precedence is
            // cancel > clear intent > current-step input). State is kept, so asking a
            // price mid-booking does not abandon the pending slot.
            // A price question that names a service answers BOTH halves in one message:
            // the service card carries the price and keeps the booking intent, so
            // "احجز تنظيف بكام" never drops either half (instinct #6).
            case Intent.Prices:
                return NamedInIntent(turn) is { } priced
                    ? ServiceDetails(turn, lang, priced)
                    : Info(turn, lang, PricesList(turn, lang), "prices");
            case Intent.Hours:
                return Info(turn, lang, new TextMessage(BotMessages.Get("hours", lang)), "hours");
            case Intent.Location:
                return Info(turn, lang, new TextMessage(LocationText(turn, lang)), "location");

            // An acknowledgement is NOT a clear intent. "تمام" after a summary is an
            // acceptance, not thanks, so a closer may never preempt a step that is
            // waiting for a yes (instinct #1) — it is only an answer where nothing pends.
            case Intent.Thanks when !IsAwaitingAnswer(turn.CurrentState):
                return Info(turn, lang, new TextMessage(BotMessages.Get("thanks_ack", lang)), "thanks");
        }

        // "Can we change the time?" -> fresh slots for the SAME service, never a restart
        // into the services menu (instinct #4). Paging ("other times") keeps its own path.
        if (IsChangeTimeRequest(turn.Text) && !IsMoreTimesText(turn.Text)
            && FindPending(turn) is { } rescheduling && turn.WorkingHours is not null)
        {
            return OfferSlotsFor(turn, lang, rescheduling);
        }

        // Free-text booking from any state: "I want <service> [on <date>] [at <time>]".
        // The LLM proposed the service and time; here the state machine is the authority
        // that validates the time against real availability (instinct #1/#2).
        if (turn.Intent.Intent == Intent.BookService && turn.Intent.ServiceCode is not null)
        {
            return BookRequested(turn, lang);
        }

        return turn.CurrentState switch
        {
            ConversationState.New => HandleNew(turn, lang),
            ConversationState.AwaitingService => HandleAwaitingService(turn, lang),
            ConversationState.AwaitingBookIntent => HandleAwaitingBookIntent(turn, lang),
            ConversationState.AwaitingSlot => HandleAwaitingSlot(turn, lang),
            ConversationState.AwaitingConfirm => HandleAwaitingConfirm(turn, lang),
            ConversationState.Booked or ConversationState.PostBooking => HandleAfterBooking(turn, lang),
            _ => Welcome(turn, lang),
        };
    }

    // First contact. Naming a service is a stronger signal than merely arriving, so it
    // opens that service instead of the greeting (instinct #1).
    private TransitionResult HandleNew(ConversationTurn turn, string lang)
        => turn.Intent.Intent is Intent.ServiceInquiry or Intent.BookService && NamedInIntent(turn) is { } service
            ? ServiceDetails(turn, lang, service)
            : Welcome(turn, lang);

    /// <summary>
    /// After a booking exists (Booked / PostBooking): a named service opens it, a time is
    /// a reschedule request that offers slots while the existing booking stands until a
    /// new one is confirmed, and anything else gets the post-booking prompt
    /// (instinct #5/#9). Info intents are already answered globally.
    /// </summary>
    private TransitionResult HandleAfterBooking(ConversationTurn turn, string lang)
    {
        if (NamedInIntent(turn) is { } named)
        {
            return ServiceDetails(turn, lang, named);
        }

        if (turn.ReplyId == "book:new")
        {
            return AskWhichService(turn, lang);
        }

        var pending = FindPending(turn);
        if (pending is not null && turn.WorkingHours is not null
            && (HasTimeHint(turn.Text) || IsChangeTimeRequest(turn.Text)))
        {
            return OfferSlotsFor(turn, lang, pending);
        }

        return PostBookingPrompt(turn, lang);
    }

    /// <summary>"Anything else?" with the option to book again — post_booking_body, which
    /// the spec defines and nothing used until now (instinct #9).</summary>
    private static TransitionResult PostBookingPrompt(ConversationTurn turn, string lang)
    {
        var buttons = new[]
        {
            new ReplyButton("book:new", BotMessages.Get("btn_book_new", lang)),
            new ReplyButton("ask:my_appointment", BotMessages.Get("btn_my_appointment", lang)),
        };

        return new TransitionResult
        {
            State = ConversationState.PostBooking, Status = ConversationStatus.Bot, UnknownStreak = 0,
            PendingServiceId = turn.PendingServiceId, OfferedSlots = turn.OfferedSlots, Language = lang,
            Plan = OutboundPlan.Of(new ButtonMessage(null, BotMessages.Get("post_booking_body", lang), null, buttons)),
            Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: "post_booking") },
        };
    }

    // A closed conversation is silent and reopens as New (instinct #8).
    private static TransitionResult Reopen(ConversationTurn turn, string lang) => new()
    {
        State = ConversationState.New, Status = ConversationStatus.Bot, UnknownStreak = 0,
        Language = lang, Plan = OutboundPlan.Empty, Events = Array.Empty<TransitionEvent>(),
    };

    /// <summary>States where the bot has asked something and is waiting for the answer.
    /// An acknowledgement there belongs to the question, not to a global intent.</summary>
    private static bool IsAwaitingAnswer(ConversationState state)
        => state is ConversationState.AwaitingBookIntent
            or ConversationState.AwaitingSlot
            or ConversationState.AwaitingConfirm;

    /// <summary>The service this message itself names (never the pending fallback), so a
    /// generic price question is not mistaken for one about the drafted service.</summary>
    private static Service? NamedInIntent(ConversationTurn turn)
        => turn.Intent.ServiceCode is { } code ? turn.Services.FirstOrDefault(s => s.Code == code) : null;

    private TransitionResult HandleAwaitingService(ConversationTurn turn, string lang)
    {
        var intent = turn.Intent;
        switch (intent.Intent)
        {
            case Intent.Greeting:
                return Welcome(turn, lang);

            case Intent.ServiceInquiry:
            case Intent.BookService when intent.ServiceCode is not null:
            {
                // Merge rule again: a service already in the draft is only replaced when
                // this message explicitly names a different one (instinct #1).
                var service = MergedService(turn);
                return service is not null ? ServiceDetails(turn, lang, service) : AskWhichService(turn, lang);
            }

            case Intent.BookService:
                return AskWhichService(turn, lang);

            // Prices / hours / location / thanks are handled globally (instinct #2b),
            // so they are answered from any state, not just here.
            default:
                return Unknown(turn, lang);
        }
    }

    private TransitionResult HandleAwaitingBookIntent(ConversationTurn turn, string lang)
    {
        switch (turn.ReplyId)
        {
            case "book:now": // T6
                return OfferSlots(turn, lang);
            case "book:other": // T7
                return Welcome(turn, lang);
            default:
                // A named service re-opens its details.
                if (NamedInIntent(turn) is { } picked)
                {
                    return ServiceDetails(turn, lang, picked);
                }

                var pending = FindPending(turn);
                if (pending is null)
                {
                    return Welcome(turn, lang);
                }

                // "Yes" answers the card's own question ("تحب تحجز؟") -> offer slots (#2).
                if (IsAffirmative(turn.Text))
                {
                    return OfferSlotsFor(turn, lang, pending);
                }

                // A time goes straight to the summary, or to the unavailable reply (#3).
                if (HasTimeHint(turn.Text) && turn.WorkingHours is not null)
                {
                    return BookRequested(turn, lang);
                }

                // Anything else: one short line + the same two options, never a re-plan of
                // the identical service card (instinct #10).
                return BookIntentOptions(turn, lang, pending);
        }
    }

    private static TransitionResult BookIntentOptions(ConversationTurn turn, string lang, Service service)
    {
        var buttons = new[]
        {
            new ReplyButton("book:now", BotMessages.Get("btn_book_now", lang)),
            new ReplyButton("book:other", BotMessages.Get("btn_book_other", lang)),
        };

        return new TransitionResult
        {
            State = ConversationState.AwaitingBookIntent, Status = ConversationStatus.Bot, UnknownStreak = 0,
            PendingServiceId = service.Id, Language = lang,
            Plan = OutboundPlan.Of(new ButtonMessage(
                null, BotMessages.Get("book_intent_options", lang).Replace("{name}", Name(service, lang)), null, buttons)),
            Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: "book_intent_options") },
        };
    }

    private TransitionResult HandleAwaitingSlot(ConversationTurn turn, string lang)
    {
        switch (turn.ReplyId)
        {
            case "help:yes": // T11 follow-up: patient wants the team
                return Handoff(turn, lang, HandoffReason.PatientRequest, "handoff_notice");
            case "help:no": // T11 follow-up: no thanks, start over
                return Welcome(turn, lang);
            case "slot:more": // kept for compatibility; the live trigger is typed text
                return MoreTimes(turn, lang);
        }

        if (turn.ReplyId is { } reply && reply.StartsWith("slot:", StringComparison.Ordinal)
            && int.TryParse(reply["slot:".Length..], out var n)
            && turn.OfferedSlots is { } offered && n >= 1 && n <= offered.Count)
        {
            return BookingSummary(turn, lang, offered[n - 1], FindPending(turn)); // T9 (E9: index must be within the stored offer)
        }

        // Accepting the offered slot ("ok", "fine", "go ahead") -> straight to the
        // summary, one message (instinct #2c).
        if (IsAffirmative(turn.Text) && turn.OfferedSlots is { Count: > 0 } accepted)
        {
            return BookingSummary(turn, lang, accepted[0], FindPending(turn));
        }

        // "More times" has no button (only three fit, all slots) — typing pages on. T10/T11.
        if (IsMoreTimesText(turn.Text))
        {
            return MoreTimes(turn, lang);
        }

        // Naming a different service switches to it and offers its slots — a patient who
        // names another service wants that service (instinct #11).
        if (NamedInIntent(turn) is { } switched && switched.Id != turn.PendingServiceId
            && turn.WorkingHours is not null)
        {
            return OfferSlotsFor(turn, lang, switched);
        }

        if (turn.OfferedSlots is { Count: > 0 } current)
        {
            // A typed slot number ("٢" / "2") is a pick, not a time request.
            if (TypedSlotIndex(turn.Text, current.Count) is { } picked)
            {
                return BookingSummary(turn, lang, current[picked - 1], FindPending(turn));
            }

            // A message naming a day and/or a time is a time request: resolve it against
            // real availability (instinct #5); BookRequested confirms an exact free slot
            // or says the requested time is not available and offers the nearest.
            if (HasTimeHint(turn.Text) && FindPending(turn) is not null)
            {
                return BookRequested(turn, lang);
            }

            // Anything else -> guide, without repeating the identical offer.
            return ReofferWith(turn, lang, current, BotMessages.Get("pick_a_slot", lang));
        }

        return Welcome(turn, lang);
    }

    /// <summary>A message that is just a number within the offered range (latin or
    /// Arabic-Indic digits), i.e. the patient typed the slot number instead of tapping.</summary>
    private static int? TypedSlotIndex(string? text, int count)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var digits = new StringBuilder();
        foreach (var c in text.Trim())
        {
            if (c is >= '0' and <= '9')
            {
                digits.Append(c);
            }
            else if (c is >= '\u0660' and <= '\u0669')
            {
                digits.Append((char)('0' + (c - '\u0660')));
            }
            else if (!char.IsWhiteSpace(c) && c is not ')' and not '.' and not '-')
            {
                return null; // other characters -> not a bare slot number
            }
        }

        return int.TryParse(digits.ToString(), out var n) && n >= 1 && n <= count ? n : null;
    }

    private TransitionResult MoreTimes(ConversationTurn turn, string lang)
    {
        var newRound = turn.SlotRound + 1;
        if (newRound > 3) // E17: tried three pages and still nothing — offer the team (T11)
        {
            return MoreSlotsHandoffOffer(turn, lang);
        }

        var service = FindPending(turn);
        if (service is null || turn.WorkingHours is null)
        {
            return Welcome(turn, lang);
        }

        var slots = _slotService.NextSlots(
            service.DurationMinutes, turn.WorkingHours, turn.BookedSlots ?? Array.Empty<BookedSlot>(),
            turn.Clinic, turn.NowUtc, count: 3, skip: newRound * 3);

        return slots.Count == 0 ? HandoffNoAvailability(turn, lang) : SlotsOffer(turn, lang, slots, newRound);
    }

    private static TransitionResult MoreSlotsHandoffOffer(ConversationTurn turn, string lang)
    {
        var buttons = new[]
        {
            new ReplyButton("help:yes", BotMessages.Get("btn_yes", lang)),
            new ReplyButton("help:no", BotMessages.Get("btn_no", lang)),
        };

        return new TransitionResult
        {
            State = ConversationState.AwaitingSlot, Status = ConversationStatus.Bot, UnknownStreak = 0,
            PendingServiceId = turn.PendingServiceId, OfferedSlots = turn.OfferedSlots, SlotRound = 3,
            Language = lang,
            Plan = OutboundPlan.Of(new ButtonMessage(null, BotMessages.Get("more_slots_handoff", lang), null, buttons)),
            Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: "more_slots_handoff") },
        };
    }

    private TransitionResult HandleAwaitingConfirm(ConversationTurn turn, string lang)
    {
        switch (turn.ReplyId)
        {
            case "book:confirm": // T13
                return Confirm(turn, lang);
            case "book:change": // T14 -> three fresh slots
                return OfferSlots(turn, lang);
            case "book:cancel": // T15
                return Cancel(turn, lang);
            default:
                // The patient supplied the phone we asked for, or clearly accepted -> book.
                if (turn.Intent.ProvidedPhone is not null || IsAffirmative(turn.Text))
                {
                    return Confirm(turn, lang);
                }

                // Naming a different service changes the booking, so the accepted time no
                // longer applies. Switch without asking again — that is already clear —
                // but say plainly that the time must be re-chosen, never drop it quietly.
                if (NamedInIntent(turn) is { } other && other.Id != turn.PendingServiceId
                    && turn.WorkingHours is not null)
                {
                    return OfferSlotsFor(turn, lang, other, "service_switched");
                }

                // A message naming a day and/or a time is a request to move the time, not
                // gibberish (instinct #5): re-resolve it against real availability.
                if (HasTimeHint(turn.Text) && FindPending(turn) is not null && turn.WorkingHours is not null)
                {
                    return BookRequested(turn, lang);
                }

                if (turn.OfferedSlots is not { Count: > 0 })
                {
                    return Welcome(turn, lang); // lost the chosen slot -> restart safely
                }

                // Unrecognized: one short line + the options, never a repeat of the
                // confirmation that was already sent (instinct #2a / #3).
                return ConfirmOptions(turn, lang);
        }
    }

    private TransitionResult Confirm(ConversationTurn turn, string lang)
    {
        var service = FindPending(turn);
        var chosen = turn.OfferedSlots is { Count: > 0 } ? turn.OfferedSlots[0] : null;
        if (service is null || chosen is null)
        {
            return Welcome(turn, lang); // lost the thread -> restart safely
        }

        // E8/T12: the slot was taken since it was offered (stale tap, or booked meanwhile).
        if (IsTaken(chosen.StartUtc, service.DurationMinutes, turn.BookedSlots))
        {
            return SlotTaken(turn, lang);
        }

        // Required fields are all checked the same way; ask for any still missing in one
        // sentence (instinct #2). Service and time are present here, so the one that can
        // be outstanding is the phone, when the webhook carried no number.
        if (turn.PhoneMissing)
        {
            return AskPhone(turn, lang);
        }

        // Everything but {booking_number} is filled; the caller fills that once the DB assigns it.
        var body = BotMessages.Get("booking_confirmed_body", lang)
            .Replace("{name}", Name(service, lang))
            .Replace("{slot_label}", lang == "en" ? chosen.LabelEn : chosen.LabelAr)
            .Replace("{duration}", Num(service.DurationMinutes, lang))
            .Replace("{address}", lang == "en" ? turn.Clinic.AddressEn : turn.Clinic.AddressAr);

        // A patient may hold only one appointment: confirming a new time RELEASES the
        // previous one, in the same breath and the same commit. Saying so is part of the
        // release — otherwise the patient keeps believing the old time still stands.
        var replaced = turn.NearestAppointment is { } previous && previous.StartUtc != chosen.StartUtc
            ? previous
            : null;
        if (replaced is not null)
        {
            var (prevAr, prevEn) = _slotService.Label(replaced.StartUtc, turn.Clinic);
            body += BotMessages.Get("previous_released", lang)
                .Replace("{booking_number}", replaced.BookingNumber)
                .Replace("{slot}", lang == "en" ? prevEn : prevAr);
        }

        // Some services carry pre-visit instructions, sent right after the confirmation.
        var messages = new List<OutboundMessage> { new TextMessage(body) };
        var instructions = lang == "en" ? service.PreInstructionsEn : service.PreInstructionsAr;
        if (!string.IsNullOrWhiteSpace(instructions))
        {
            messages.Add(new TextMessage(BotMessages.Get("pre_instructions", lang).Replace("{instructions}", instructions)));
        }

        return new TransitionResult
        {
            State = ConversationState.Booked, Status = ConversationStatus.Bot, UnknownStreak = 0,
            PendingServiceId = turn.PendingServiceId, Language = lang,
            Booking = new BookingRequest(
                service.Id, chosen.StartUtc, chosen.StartUtc.AddMinutes(service.DurationMinutes),
                service.PriceAmount, turn.Clinic.Currency),
            // The caller cancels this one in the same commit as the new booking.
            CancelsBookingNumber = replaced?.BookingNumber,
            // The caller fills BookingNumber once the database assigns one.
            Facts = new ReplyFacts(
                "booking_confirmed", Name(service, lang), service.PriceAmount, turn.Clinic.Currency,
                service.DurationMinutes,
                SlotLabel: lang == "en" ? chosen.LabelEn : chosen.LabelAr,
                PatientName: FirstName(turn),
                Address: lang == "en" ? turn.Clinic.AddressEn : turn.Clinic.AddressAr,
                OtherServiceNames: OtherNames(turn, service, lang)),
            Plan = new OutboundPlan(messages),
            Events = new TransitionEvent[]
            {
                new(ConversationEventType.StateTransition, turn.CurrentState.ToString(), ConversationState.Booked.ToString()),
            },
        };
    }

    /// <summary>
    /// Cancelling. If the patient already has a live confirmed booking, that booking is
    /// what gets cancelled, and the reply names it — "no booking" must never be claimed
    /// while the appointment is still live (instinct #2). Otherwise this only abandons
    /// the draft in progress.
    /// </summary>
    private TransitionResult Cancel(ConversationTurn turn, string lang)
    {
        if (turn.NearestAppointment is { } live)
        {
            var body = BotMessages.Get("booking_cancelled", lang)
                .Replace("{booking_number}", live.BookingNumber)
                .Replace("{slot}", _slotService.Label(live.StartUtc, turn.Clinic) is var (ar, en) && lang == "en" ? en : ar);

            return new TransitionResult
            {
                State = ConversationState.AwaitingService, Status = ConversationStatus.Bot, UnknownStreak = 0,
                Language = lang, CancelsBookingNumber = live.BookingNumber,
                Plan = OutboundPlan.Of(new TextMessage(body)),
                Events = new TransitionEvent[]
                {
                    new(ConversationEventType.StateTransition, turn.CurrentState.ToString(), ConversationState.AwaitingService.ToString()),
                    new(ConversationEventType.Booking, Detail: "cancelled:" + live.BookingNumber),
                },
            };
        }

        return Transition(turn, lang, ConversationState.AwaitingService, 0, null,
            OutboundPlan.Of(new TextMessage(BotMessages.Get("cancel_ack", lang))), "cancelled");
    }

    /// <summary>
    /// The slot was taken between offering it and writing the booking — the database's
    /// unique index refused the row. The patient must be told that and offered the real
    /// alternatives: a turn that ends in silence is worse than any wrong word, and here
    /// the patient would otherwise be holding a confirmation for a booking that does not
    /// exist. The turn must already carry the winning appointment in its booked slots, so
    /// the fresh offer cannot include it again.
    /// </summary>
    public TransitionResult SlotJustTaken(ConversationTurn turn)
        => SlotTaken(turn, turn.DetectedLanguage);

    private TransitionResult SlotTaken(ConversationTurn turn, string lang)
    {
        var service = FindPending(turn);
        if (service is null || turn.WorkingHours is null)
        {
            return Welcome(turn, lang);
        }

        var slots = _slotService.NextSlots(
            service.DurationMinutes, turn.WorkingHours, turn.BookedSlots ?? Array.Empty<BookedSlot>(),
            turn.Clinic, turn.NowUtc, count: 3);

        return slots.Count == 0
            ? HandoffNoAvailability(turn, lang)
            : SlotsOffer(turn, lang, slots, 0, headerKey: "slot_taken");
    }

    private TransitionResult OfferSlots(ConversationTurn turn, string lang)
    {
        var service = FindPending(turn);
        if (service is null || turn.WorkingHours is null)
        {
            return Welcome(turn, lang); // lost context -> restart safely
        }

        var slots = _slotService.NextSlots(
            service.DurationMinutes, turn.WorkingHours, turn.BookedSlots ?? Array.Empty<BookedSlot>(),
            turn.Clinic, turn.NowUtc, count: 3);

        if (slots.Count == 0)
        {
            return HandoffNoAvailability(turn, lang); // H5
        }

        return SlotsOffer(turn, lang, slots);
    }

    /// <summary>
    /// The booking draft's service, merged with what this message proposes. THE MERGE
    /// RULE (instinct): the extractor contributes only what the message actually
    /// mentions, and a field already set changes only when the message explicitly names
    /// a different value. So a service already chosen can never be swapped by a model
    /// inference or by a bare time — a wrong service means a wrong price and a wrong
    /// treatment, so this is made impossible rather than unlikely.
    /// </summary>
    private static Service? MergedService(ConversationTurn turn)
    {
        var pending = FindPending(turn);
        var keywords = turn.Services.Select(s => new ServiceKeyword(s.Code, s.NameAr, s.NameEn)).ToList();
        var named = RuleBasedIntentInterpreter.MentionedServiceCode(turn.Text, keywords);

        if (pending is null)
        {
            // Nothing chosen yet: an explicit name wins, else the proposal stands.
            var code = named ?? turn.Intent.ServiceCode;
            return turn.Services.FirstOrDefault(s => s.Code == code);
        }

        // Already chosen: only an explicit, different name may replace it.
        return named is not null && named != pending.Code
            ? turn.Services.FirstOrDefault(s => s.Code == named) ?? pending
            : pending;
    }

    // Free-text booking: the patient named a service and/or a day/time. The LLM only
    // proposed; the state machine validates against real availability and never confirms
    // a time the patient did not accept (instinct #1/#2/#5).
    private TransitionResult BookRequested(ConversationTurn turn, string lang)
    {
        var service = MergedService(turn);
        if (service is null || turn.WorkingHours is null)
        {
            return AskWhichService(turn, lang);
        }

        var booked = turn.BookedSlots ?? Array.Empty<BookedSlot>();
        var serviceChanged = turn.PendingServiceId is { } pendingId && pendingId != service.Id;
        var mentionsTime = turn.Intent.RequestedTime is not null
            || turn.Intent.RequestedDate is not null
            || HasTimeHint(turn.Text);

        // The time already accepted in the draft (the slot a summary is waiting on).
        var accepted = turn.CurrentState == ConversationState.AwaitingConfirm && turn.OfferedSlots is { Count: > 0 }
            ? turn.OfferedSlots[0]
            : null;

        // Merge rule for the time: a message naming no time must not reset a time the
        // patient already accepted. Only changing the service invalidates it.
        if (!mentionsTime && accepted is not null && !serviceChanged)
        {
            return ConfirmOptions(turn, lang, "confirm_still_pending");
        }

        if (mentionsTime)
        {
            if (!serviceChanged && turn.OfferedSlots is { Count: > 0 } shown)
            {
                // An outstanding offer is read FIRST: an exact time among the three, or a
                // bare hour after an offer ("خليه ١٠"), is the patient picking one of them.
                if (MatchOffered(turn, shown) is { } hit)
                {
                    return BookingSummary(turn, lang, hit, service);
                }

                // The three shown are a shortlist for convenience, NOT the boundary of
                // availability (instinct #8): only three reply buttons fit, while the day
                // holds far more free slots. A concrete time that is genuinely free is
                // therefore booked, on the day under discussion when none was named. Only
                // a time that is really not free gets the "not available" reply.
                return ResolveRequestedSlot(turn, service, booked, OfferedDay(turn, shown)) is { } free
                    ? BookingSummary(turn, lang, ToOffered(free), service)
                    : OfferSlotsFor(turn, lang, service, "time_unavailable");
            }

            // With no offer outstanding, resolve against real availability — on the
            // requested day only. Never move the day silently (instinct #9).
            var exact = ResolveRequestedSlot(turn, service, booked);
            return exact is not null
                ? BookingSummary(turn, lang, ToOffered(exact), service)
                : OfferSlotsFor(turn, lang, service, "time_unavailable");
        }

        return OfferSlotsFor(turn, lang, service); // service known, no time named
    }

    /// <summary>
    /// The offered slot the patient just picked: by an explicit time, or by a bare hour
    /// after an offer ("خليه ١٠" selects the 10:00 offer). Null when it cannot be
    /// resolved, which makes the caller ask rather than confirm something else.
    /// </summary>
    private OfferedSlot? MatchOffered(ConversationTurn turn, IReadOnlyList<OfferedSlot> shown)
    {
        foreach (var offer in shown)
        {
            var local = _slotService.ToClinicLocal(offer.StartUtc, turn.Clinic);
            if (turn.Intent.RequestedTime is { } wanted
                && TimeOnly.FromDateTime(local) == wanted
                && (turn.Intent.RequestedDate is not { } on || DateOnly.FromDateTime(local) == on))
            {
                return offer;
            }
        }

        if (turn.Intent.RequestedTime is null && BareHour(turn.Text) is { } hour)
        {
            foreach (var offer in shown)
            {
                var local = _slotService.ToClinicLocal(offer.StartUtc, turn.Clinic);
                if (local.Hour == hour || (hour <= 11 && local.Hour == hour + 12))
                {
                    return offer;
                }
            }
        }

        return null;
    }

    /// <summary>A single 1–2 digit number in the message, read as an hour (latin or
    /// Arabic-Indic). Several numbers mean it is not a plain hour.</summary>
    private static int? BareHour(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var groups = new List<string>();
        var current = new StringBuilder();
        foreach (var c in text)
        {
            var digit = c is >= '\u0660' and <= '\u0669' ? (char)('0' + (c - '\u0660')) : c;
            if (digit is >= '0' and <= '9')
            {
                current.Append(digit);
            }
            else if (current.Length > 0)
            {
                groups.Add(current.ToString());
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            groups.Add(current.ToString());
        }

        return groups.Count == 1 && groups[0].Length <= 2
            && int.TryParse(groups[0], out var hour) && hour is >= 0 and <= 23
            ? hour
            : null;
    }

    /// <summary>
    /// The real, free slot matching the requested time on the requested day — or, when no
    /// day was named, on <paramref name="contextDate"/> (the day the outstanding offer is
    /// about) and otherwise today. The day is never moved silently (instinct #9): if the
    /// time is not free that day, the caller says so and offers the real alternatives.
    /// </summary>
    private SlotOption? ResolveRequestedSlot(
        ConversationTurn turn, Service service, IReadOnlyList<BookedSlot> booked, DateOnly? contextDate = null)
    {
        if (turn.Intent.RequestedTime is not { } time || turn.WorkingHours is null)
        {
            return null; // no concrete time -> nothing may be confirmed
        }

        var date = turn.Intent.RequestedDate
            ?? contextDate
            ?? DateOnly.FromDateTime(_slotService.LocalNow(turn.Clinic, turn.NowUtc).Date);

        return _slotService.FindAvailableSlotAt(
            date.ToDateTime(time), service.DurationMinutes, turn.WorkingHours, booked, turn.Clinic, turn.NowUtc);
    }

    /// <summary>The clinic-local day the outstanding offer is about. A patient who answers
    /// an offer with a bare time means that day, so resolving against "today" would move
    /// the day behind their back (instinct #9).</summary>
    private DateOnly OfferedDay(ConversationTurn turn, IReadOnlyList<OfferedSlot> shown)
        => DateOnly.FromDateTime(_slotService.ToClinicLocal(shown[0].StartUtc, turn.Clinic));

    private TransitionResult OfferSlotsFor(ConversationTurn turn, string lang, Service service, string? headerKey = null)
    {
        var slots = _slotService.NextSlots(
            service.DurationMinutes, turn.WorkingHours!, turn.BookedSlots ?? Array.Empty<BookedSlot>(),
            turn.Clinic, turn.NowUtc, count: 3);

        return slots.Count == 0
            ? HandoffNoAvailability(turn, lang)
            : SlotsOffer(turn, lang, slots, 0, headerKey ?? "slots_offer_body", service);
    }

    private static OfferedSlot ToOffered(SlotOption s)
        => new(s.StartUtc, s.LabelAr, s.LabelEn, s.ShortAr, s.ShortEn);

    private TransitionResult SlotsOffer(
        ConversationTurn turn, string lang, IReadOnlyList<SlotOption> slots, int round = 0,
        string headerKey = "slots_offer_body", Service? service = null)
    {
        var pendingServiceId = service?.Id;

        // {slot} names the nearest real offer and {name} the service, so a substitution
        // or a switch is always stated, never silent.
        var headerText = BotMessages.Get(headerKey, lang).Split('\n')[0]
            .Replace("{slot}", lang == "en" ? slots[0].LabelEn : slots[0].LabelAr)
            .Replace("{name}", service is null ? string.Empty : Name(service, lang));
        var body = new StringBuilder((round == 0 ? NamePrefix(turn, lang) : string.Empty) + headerText);
        var buttons = new List<ReplyButton>();
        var offered = new List<OfferedSlot>();
        for (var i = 0; i < slots.Count; i++)
        {
            var s = slots[i];
            body.Append('\n').Append(Num(i + 1, lang)).Append(") ").Append(lang == "en" ? s.LabelEn : s.LabelAr);
            buttons.Add(new ReplyButton($"slot:{i + 1}", lang == "en" ? s.ShortEn : s.ShortAr));
            offered.Add(new OfferedSlot(s.StartUtc, s.LabelAr, s.LabelEn, s.ShortAr, s.ShortEn));
        }

        // The three buttons are a shortlist; this line states the real range and invites a
        // specific time. With the shortlist no longer the boundary of availability, any
        // free time the patient names is booked (instinct #8).
        var range = BookingRange(turn, lang, slots[0].StartUtc);
        if (range is not null)
        {
            body.Append('\n').Append(range);
        }

        return new TransitionResult
        {
            State = ConversationState.AwaitingSlot,
            Status = ConversationStatus.Bot,
            UnknownStreak = 0,
            PendingServiceId = pendingServiceId ?? turn.PendingServiceId,
            OfferedSlots = offered,
            SlotRound = round,
            Language = lang,
            Plan = OutboundPlan.Of(new ButtonMessage(null, body.ToString(), null, buttons)),
            Facts = new ReplyFacts(
                headerKey == "slots_offer_body" ? "slots_offer" : headerKey,
                service is null ? null : Name(service, lang),
                SlotLabels: offered.Select(o => lang == "en" ? o.LabelEn : o.LabelAr).ToList(),
                PatientName: round == 0 ? FirstName(turn) : null,
                OtherServiceNames: service is null ? null : OtherNames(turn, service, lang),
                BookingRange: range),
            Events = new TransitionEvent[]
            {
                new(ConversationEventType.StateTransition, turn.CurrentState.ToString(), ConversationState.AwaitingSlot.ToString()),
                new(ConversationEventType.Intent, Detail: "slots_offered"),
            },
        };
    }

    /// <summary>
    /// "Or tell me any time — every {slot} minutes from {open} to {close}", built from the
    /// REAL working hours of the day being offered, never a hardcoded range. Null when the
    /// hours for that day are unknown, so the bot states no range it cannot keep.
    /// </summary>
    private string? BookingRange(ConversationTurn turn, string lang, DateTime firstSlotUtc)
    {
        if (turn.WorkingHours is null || turn.Clinic.SlotMinutes <= 0)
        {
            return null;
        }

        var day = (short)(int)_slotService.ToClinicLocal(firstSlotUtc, turn.Clinic).DayOfWeek;
        var hours = turn.WorkingHours.FirstOrDefault(w => w.DayOfWeek == day);
        if (hours is null || hours.IsClosed || hours.OpensAt is null || hours.ClosesAt is null)
        {
            return null;
        }

        return BotMessages.Get("slots_range_hint", lang)
            .Replace("{slot}", Num(turn.Clinic.SlotMinutes, lang))
            .Replace("{open}", ClockLabel(hours.OpensAt.Value, lang))
            .Replace("{close}", ClockLabel(hours.ClosesAt.Value, lang));
    }

    /// <summary>A time of day as the patient reads it: "٩ صباحاً" / "9 AM". Minutes are
    /// shown only when the hour is not on the hour.</summary>
    private static string ClockLabel(TimeOnly time, string lang)
    {
        var hour12 = ((time.Hour + 11) % 12) + 1;
        var clock = time.Minute == 0
            ? Num(hour12, lang)
            : Num(hour12, lang) + ":" + (lang == "ar" && time.Minute < 10 ? "\u0660" : string.Empty) + Num(time.Minute, lang);

        return lang == "en"
            ? clock + (time.Hour < 12 ? " AM" : " PM")
            : clock + (time.Hour < 12 ? " صباحاً" : " مساءً");
    }

    // Re-show the stored slots under a given intro line (not the original offer header),
    // so a clarification never reads as an identical repeat. The nearest slot is first.
    private static TransitionResult ReofferWith(ConversationTurn turn, string lang, IReadOnlyList<OfferedSlot> offered, string intro)
    {
        var body = new StringBuilder(intro);
        var buttons = new List<ReplyButton>();
        for (var i = 0; i < offered.Count; i++)
        {
            body.Append('\n').Append(Num(i + 1, lang)).Append(") ").Append(lang == "en" ? offered[i].LabelEn : offered[i].LabelAr);
            buttons.Add(new ReplyButton($"slot:{i + 1}", lang == "en" ? offered[i].ShortEn : offered[i].ShortAr));
        }

        return new TransitionResult
        {
            State = ConversationState.AwaitingSlot, Status = ConversationStatus.Bot, UnknownStreak = 0,
            PendingServiceId = turn.PendingServiceId, OfferedSlots = offered, SlotRound = turn.SlotRound, Language = lang,
            Plan = OutboundPlan.Of(new ButtonMessage(null, body.ToString(), null, buttons)),
            Events = Array.Empty<TransitionEvent>(),
        };
    }

    // An info answer (prices/hours/location/thanks) that keeps the current state and the
    // booking context, so it can be given from any step (instinct #2b).
    private static TransitionResult Info(ConversationTurn turn, string lang, OutboundMessage message, string detail) => new()
    {
        State = turn.CurrentState, Status = ConversationStatus.Bot, UnknownStreak = 0,
        PendingServiceId = turn.PendingServiceId, Language = lang,
        Plan = OutboundPlan.Of(message),
        Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: detail) },
    };

    // Confirm step: name the options in one short line, never repeating the summary.
    private static TransitionResult ConfirmOptions(ConversationTurn turn, string lang, string bodyKey = "not_understood_confirm")
    {
        var buttons = new[]
        {
            new ReplyButton("book:confirm", BotMessages.Get("btn_confirm", lang)),
            new ReplyButton("book:change", BotMessages.Get("btn_change_time", lang)),
            new ReplyButton("book:cancel", BotMessages.Get("btn_cancel", lang)),
        };

        return new TransitionResult
        {
            State = ConversationState.AwaitingConfirm, Status = ConversationStatus.Bot, UnknownStreak = 0,
            PendingServiceId = turn.PendingServiceId, OfferedSlots = turn.OfferedSlots, Language = lang,
            Plan = OutboundPlan.Of(new ButtonMessage(null, BotMessages.Get(bodyKey, lang), null, buttons)),
            Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: bodyKey) },
        };
    }

    private static readonly string[] AffirmativeEn =
        { "ok", "okay", "yes", "yeah", "yep", "sure", "fine", "go ahead", "sounds good", "perfect", "great", "confirm", "book it", "that works", "works for me" };

    private static readonly string[] AffirmativeAr =
        { "تمام", "خليها", "ماشي", "ماشى", "اوك", "أوك", "اوكي", "أوكي", "أكيد", "اكيد", "نعم",
          "ايوة", "أيوة", "ايوه", "أيوه", "حلو", "موافق", "يلا", "يالا", "كده تمام", "زينة" };

    // A clear acceptance of what was just offered (never a cancel word; those win first).
    // Whole-token and negation-aware: "مش ماشي" / "not ok" are refusals, not agreement.
    private static bool IsAffirmative(string? text)
        => !string.IsNullOrWhiteSpace(text)
            && PhraseMatch.ContainsAnyUnnegated(text, AffirmativeEn.Concat(AffirmativeAr));

    private static readonly string[] ChangeTimeEn =
        { "change the time", "change my appointment", "change my booking", "reschedule", "move my appointment", "different time", "another day" };

    private static readonly string[] ChangeTimeAr =
        { "غير الميعاد", "غير الموعد", "تغير الميعاد", "تغيير الميعاد", "تغير الموعد", "تغيير الموعد",
          "نغير الميعاد", "نغير الموعد", "نغير ميعاد", "اغير الميعاد", "اغير الموعد", "أغير الميعاد",
          "ميعاد تاني", "موعد تاني", "معاد تاني", "تغير ميعاد", "تغيير ميعاد" };

    /// <summary>"Can we change the time?" — a reschedule of the SAME service (instinct #4).</summary>
    private static bool IsChangeTimeRequest(string? text)
        => !string.IsNullOrWhiteSpace(text)
            && PhraseMatch.ContainsAny(text, ChangeTimeEn.Concat(ChangeTimeAr));

    private static readonly string[] TimeWordsEn =
        { "am", "pm", "morning", "afternoon", "evening", "oclock", "noon", "today", "tomorrow",
          "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday" };

    private static readonly string[] TimeWordsAr =
        { "ساعة", "الساعة", "الساعه", "الصبح", "العصر", "الضهر", "الظهر", "بالليل", "مساء", "صباح",
          "النهارده", "النهاردة", "بكره", "بكرة", "السبت", "الاحد", "الاثنين", "الثلاثاء", "الاربع",
          "الاربعاء", "الخميس", "الجمعة",
          "واحد", "اتنين", "اثنين", "تلات", "ثلاث", "اربع", "خمس", "ست", "سبع", "تمان", "تسع", "عشر" };

    // A request that names a time: digits (latin or Arabic-Indic), or a clock / day /
    // number WORD. Whole-token only — "ست" (six) must not fire inside "مستني".
    private static bool HasTimeHint(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (text.Any(char.IsDigit))
        {
            return true; // char.IsDigit covers Arabic-Indic digits too
        }

        return PhraseMatch.ContainsAny(text, TimeWordsEn.Concat(TimeWordsAr));
    }

    private TransitionResult BookingSummary(ConversationTurn turn, string lang, OfferedSlot slot, Service? service)
    {
        if (service is null)
        {
            return Welcome(turn, lang);
        }

        var body = NamePrefix(turn, lang) + BotMessages.Get("booking_summary_body", lang)
            .Replace("{name}", Name(service, lang))
            .Replace("{slot_label}", lang == "en" ? slot.LabelEn : slot.LabelAr)
            .Replace("{duration}", Num(service.DurationMinutes, lang))
            .Replace("{address}", lang == "en" ? turn.Clinic.AddressEn : turn.Clinic.AddressAr)
            .Replace("{price}", Num((int)service.PriceAmount, lang));

        var buttons = new[]
        {
            new ReplyButton("book:confirm", BotMessages.Get("btn_confirm", lang)),
            new ReplyButton("book:change", BotMessages.Get("btn_change_time", lang)),
            new ReplyButton("book:cancel", BotMessages.Get("btn_cancel", lang)),
        };

        return new TransitionResult
        {
            State = ConversationState.AwaitingConfirm, Status = ConversationStatus.Bot, UnknownStreak = 0,
            PendingServiceId = service.Id,
            Facts = new ReplyFacts(
                "booking_summary", Name(service, lang), service.PriceAmount, turn.Clinic.Currency,
                service.DurationMinutes,
                SlotLabel: lang == "en" ? slot.LabelEn : slot.LabelAr,
                PatientName: FirstName(turn),
                Address: lang == "en" ? turn.Clinic.AddressEn : turn.Clinic.AddressAr,
                OtherServiceNames: OtherNames(turn, service, lang)),
            OfferedSlots = new[] { slot }, // remember the chosen slot for the confirm step
            Language = lang,
            Plan = OutboundPlan.Of(new ButtonMessage(null, body, null, buttons)),
            Events = new TransitionEvent[]
            {
                new(ConversationEventType.StateTransition, turn.CurrentState.ToString(), ConversationState.AwaitingConfirm.ToString()),
                new(ConversationEventType.Intent, Detail: "slot_selected"),
            },
        };
    }

    private TransitionResult HandoffNoAvailability(ConversationTurn turn, string lang) => new()
    {
        State = ConversationState.Handoff, Status = ConversationStatus.Handoff,
        HandoffReason = HandoffReason.NoAvailability, UnknownStreak = 0, Language = lang,
        Plan = OutboundPlan.Of(new TextMessage(BotMessages.Get("no_availability", lang))),
        Events = new TransitionEvent[]
        {
            new(ConversationEventType.StateTransition, turn.CurrentState.ToString(), ConversationState.Handoff.ToString()),
            new(ConversationEventType.Handoff, Detail: HandoffReason.NoAvailability.ToString()),
        },
    };

    // Shows the services list. The greeting is added ONLY on the very first contact
    // or an explicit hello; every other entry (lost context, "other service", restart)
    // shows the same list WITHOUT re-greeting (instinct #5). So every caller is safe.
    private TransitionResult Welcome(ConversationTurn turn, string lang)
    {
        var greet = turn.CurrentState == ConversationState.New || turn.Intent.Intent == Intent.Greeting;
        return Transition(turn, lang, ConversationState.AwaitingService, 0, null,
            OutboundPlan.Of(ServicesList(turn, lang, greeting: greet)), greet ? "greeting" : "services");
    }

    private TransitionResult AskWhichService(ConversationTurn turn, string lang)
        => Transition(turn, lang, ConversationState.AwaitingService, 0, null,
            OutboundPlan.Of(ServicesList(turn, lang)), "ask_service");

    private TransitionResult ServiceDetails(ConversationTurn turn, string lang, Service service)
    {
        var name = Name(service, lang);
        var body = BotMessages.Get("service_details_body", lang)
            .Replace("{name}", name)
            .Replace("{duration}", Num(service.DurationMinutes, lang))
            .Replace("{price}", Num((int)service.PriceAmount, lang))
            .Replace("{description}", lang == "en" ? service.DescriptionEn : service.DescriptionAr);

        var buttons = new[]
        {
            new ReplyButton("book:now", BotMessages.Get("btn_book_now", lang)),
            new ReplyButton("book:other", BotMessages.Get("btn_book_other", lang)),
            new ReplyButton("book:team", BotMessages.Get("btn_book_team", lang)),
        };

        var result = Transition(turn, lang, ConversationState.AwaitingBookIntent, 0, service.Id,
            OutboundPlan.Of(new ButtonMessage(name, body, null, buttons)), $"service={service.Code}");

        return result with
        {
            Facts = new ReplyFacts(
                "service_details", name, service.PriceAmount, turn.Clinic.Currency, service.DurationMinutes,
                PatientName: FirstName(turn), OtherServiceNames: OtherNames(turn, service, lang)),
        };
    }

    /// <summary>The clinic's other service names — if a composed reply mentions one of
    /// these it is describing the wrong treatment, so it is discarded.</summary>
    private static IReadOnlyList<string> OtherNames(ConversationTurn turn, Service service, string lang)
        => turn.Services.Where(s => s.Id != service.Id).Select(s => Name(s, lang)).ToList();

    private TransitionResult Unknown(ConversationTurn turn, string lang)
    {
        var streak = turn.UnknownStreak + 1;
        if (streak >= 2)
        {
            return new TransitionResult
            {
                State = ConversationState.Handoff, Status = ConversationStatus.Handoff,
                HandoffReason = HandoffReason.UnknownTwice, UnknownStreak = 0, Language = lang,
                Plan = OutboundPlan.Of(new TextMessage(BotMessages.Get("handoff_notice", lang))),
                Events = new TransitionEvent[]
                {
                    new(ConversationEventType.StateTransition, turn.CurrentState.ToString(), ConversationState.Handoff.ToString()),
                    new(ConversationEventType.Handoff, Detail: HandoffReason.UnknownTwice.ToString()),
                },
            };
        }

        // Confidence gate: the LLM wasn't sure but guessed a service — name it and ask
        // one yes/no question, instead of falling back to the menu (instinct #5).
        if (turn.Intent.ServiceCode is { } code)
        {
            var guess = turn.Services.FirstOrDefault(s => s.Code == code);
            if (guess is not null)
            {
                return ClarifyService(turn, lang, guess, streak);
            }
        }

        var buttons = new[]
        {
            new ReplyButton("book:new", BotMessages.Get("btn_unknown_book", lang)),
            new ReplyButton("ask:prices", BotMessages.Get("btn_unknown_prices", lang)),
            new ReplyButton("book:team", BotMessages.Get("btn_unknown_team", lang)),
        };

        return new TransitionResult
        {
            State = ConversationState.AwaitingService, Status = ConversationStatus.Bot, UnknownStreak = streak,
            Language = lang, Plan = OutboundPlan.Of(new ButtonMessage(null, BotMessages.Get("unknown_first", lang), null, buttons)),
            Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: "unknown") },
        };
    }

    private TransitionResult MyAppointment(ConversationTurn turn, string lang)
    {
        OutboundMessage message;
        if (turn.NearestAppointment is { } booking)
        {
            var (labelAr, labelEn) = _slotService.Label(booking.StartUtc, turn.Clinic);
            message = new TextMessage(BotMessages.Get("my_appointment_found", lang)
                .Replace("{booking_number}", booking.BookingNumber)
                .Replace("{slot_label}", lang == "en" ? labelEn : labelAr)
                .Replace("{name}", lang == "en" ? booking.NameEn : booking.NameAr));
        }
        else
        {
            message = new TextMessage(BotMessages.Get("my_appointment_none", lang));
        }

        return new TransitionResult
        {
            State = turn.CurrentState, Status = ConversationStatus.Bot, UnknownStreak = 0, Language = lang,
            Plan = OutboundPlan.Of(message),
            Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: "my_appointment") },
        };
    }

    private TransitionResult HandleInsurance(ConversationTurn turn, string lang)
    {
        var insurers = turn.Clinic.AcceptedInsurers;
        var mentioned = turn.Intent.MatchedInsurer;

        if (mentioned is not null)
        {
            var accepted = insurers.Any(i => string.Equals(i, mentioned, StringComparison.OrdinalIgnoreCase));
            if (!accepted)
            {
                // Insurer we don't take -> hand off to the team.
                var handoffBody = BotMessages.Get("insurance_not_accepted", lang).Replace("{insurer}", mentioned);
                return new TransitionResult
                {
                    State = ConversationState.Handoff, Status = ConversationStatus.Handoff, HandoffReason = HandoffReason.PatientRequest,
                    UnknownStreak = 0, PendingServiceId = turn.PendingServiceId, Language = lang,
                    Plan = OutboundPlan.Of(new TextMessage(handoffBody)),
                    Events = new TransitionEvent[]
                    {
                        new(ConversationEventType.StateTransition, turn.CurrentState.ToString(), ConversationState.Handoff.ToString()),
                        new(ConversationEventType.Handoff, Detail: "insurance_not_accepted"),
                    },
                };
            }

            return InsuranceAnswer(turn, lang, BotMessages.Get("insurance_accepted", lang).Replace("{insurer}", mentioned));
        }

        // Generic "do you take insurance?" -> list what we accept.
        return InsuranceAnswer(turn, lang, BotMessages.Get("insurance_list", lang).Replace("{insurers}", string.Join("، ", insurers)));
    }

    private static TransitionResult InsuranceAnswer(ConversationTurn turn, string lang, string body) => new()
    {
        State = turn.CurrentState, Status = ConversationStatus.Bot, UnknownStreak = 0,
        PendingServiceId = turn.PendingServiceId, Language = lang,
        Plan = OutboundPlan.Of(new TextMessage(body)),
        Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: "insurance") },
    };

    private TransitionResult Handoff(ConversationTurn turn, string lang, HandoffReason reason, string messageKey)
    {
        var body = BotMessages.Get(messageKey, lang).Replace("{phone_display}", turn.Clinic.PhoneDisplay);
        return new TransitionResult
        {
            State = ConversationState.Handoff, Status = ConversationStatus.Handoff, HandoffReason = reason,
            UnknownStreak = 0, Language = lang, Plan = OutboundPlan.Of(new TextMessage(body)),
            Events = new TransitionEvent[]
            {
                new(ConversationEventType.StateTransition, turn.CurrentState.ToString(), ConversationState.Handoff.ToString()),
                new(ConversationEventType.Handoff, Detail: reason.ToString()),
            },
        };
    }

    private static TransitionResult Transition(
        ConversationTurn turn, string lang, ConversationState to, int streak, Guid? pendingServiceId,
        OutboundPlan plan, string intentDetail)
    {
        var events = new List<TransitionEvent>();
        if (to != turn.CurrentState)
        {
            events.Add(new TransitionEvent(ConversationEventType.StateTransition, turn.CurrentState.ToString(), to.ToString()));
        }

        events.Add(new TransitionEvent(ConversationEventType.Intent, Detail: intentDetail));

        return new TransitionResult
        {
            State = to, Status = ConversationStatus.Bot, UnknownStreak = streak, PendingServiceId = pendingServiceId,
            Language = lang, Plan = plan, Events = events,
        };
    }

    private static TransitionResult Keep(ConversationTurn turn, string lang, OutboundPlan plan) => new()
    {
        State = turn.CurrentState, Status = ConversationStatus.Bot, UnknownStreak = turn.UnknownStreak,
        Language = lang, Plan = plan, Events = Array.Empty<TransitionEvent>(),
    };

    // "Did you mean X?" — one yes/no question that names the guess. Yes reuses the
    // service-pick route (svc:code -> details); "something else" shows the services.
    private static TransitionResult ClarifyService(ConversationTurn turn, string lang, Service guess, int streak)
    {
        var body = BotMessages.Get("clarify_service", lang).Replace("{name}", Name(guess, lang));
        var buttons = new[]
        {
            new ReplyButton($"svc:{guess.Code}", BotMessages.Get("btn_yes", lang)),
            new ReplyButton("book:new", BotMessages.Get("btn_something_else", lang)),
        };

        return new TransitionResult
        {
            State = ConversationState.AwaitingService, Status = ConversationStatus.Bot, UnknownStreak = streak,
            PendingServiceId = guess.Id, Language = lang,
            Plan = OutboundPlan.Of(new ButtonMessage(null, body, null, buttons)),
            Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: "clarify_service") },
        };
    }

    // Ask for the one required field we still lack, staying on the confirm step and
    // keeping the chosen slot (instinct #1/#2). The extractor picks the number up from
    // the patient's next message, which completes the booking — no waiting state.
    private static TransitionResult AskPhone(ConversationTurn turn, string lang) => new()
    {
        State = ConversationState.AwaitingConfirm, Status = ConversationStatus.Bot, UnknownStreak = 0,
        PendingServiceId = turn.PendingServiceId, OfferedSlots = turn.OfferedSlots, Language = lang,
        Plan = OutboundPlan.Of(new TextMessage(BotMessages.Get("ask_phone", lang))),
        Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: "ask_phone") },
    };

    // The patient-facing named opener, only when we trust the name (instinct #4), and
    // using the FIRST word only — "يا Mahmood" reads naturally; the full name reads like
    // a database field (instinct #3).
    private static string NamePrefix(ConversationTurn turn, string lang)
        => FirstName(turn) is { } first
            ? BotMessages.Get("name_prefix", lang).Replace("{name}", first)
            : string.Empty;

    /// <summary>The patient's FIRST name only. The facts carry this too, so a composed
    /// reply cannot greet with the whole profile name (instinct #10).</summary>
    private static string? FirstName(ConversationTurn turn)
    {
        if (string.IsNullOrWhiteSpace(turn.PatientName))
        {
            return null;
        }

        var parts = turn.PatientName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 ? parts[0] : turn.PatientName;
    }

    private static readonly string[] CancelWordsEn =
        { "cancel", "forget it", "nevermind", "never mind", "no thanks", "not now", "drop it", "abort", "stop it" };

    // Clear cancels/refusals only; bare roots that collide with ordinary words are left out.
    private static readonly string[] CancelWordsAr =
        { "الغاء", "إلغاء", "الغي", "ألغي", "إلغي", "كنسل", "مش عايز", "مش عاوز", "لا خلاص", "لأ خلاص", "خلاص بلاش", "لا شكرا", "لأ شكرا", "مش هكمل", "سيبها" };

    /// <summary>A cancel button or a clear refusal/cancel phrase — never "yes" (instinct #6).</summary>
    private static bool IsCancel(ConversationTurn turn)
        => turn.ReplyId == "book:cancel"
            || (!string.IsNullOrWhiteSpace(turn.Text)
                && PhraseMatch.ContainsAny(turn.Text, CancelWordsEn.Concat(CancelWordsAr)));

    private static Service? FindPending(ConversationTurn turn)
        => turn.PendingServiceId is { } id ? turn.Services.FirstOrDefault(s => s.Id == id) : null;

    /// <summary>True when a booked appointment overlaps [start, start+duration).</summary>
    private static bool IsTaken(DateTime startUtc, int durationMinutes, IReadOnlyList<BookedSlot>? booked)
    {
        if (booked is null)
        {
            return false;
        }

        var endUtc = startUtc.AddMinutes(durationMinutes);
        return booked.Any(b => startUtc < b.EndUtc && b.StartUtc < endUtc);
    }

    private static ListMessage ServicesList(ConversationTurn turn, string lang, bool greeting = false)
    {
        var rows = turn.Services
            .Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder)
            .Take(10)
            .Select(s => new ListRow(
                $"svc:{s.Code}",
                Name(s, lang),
                BotMessages.Get("service_row_description", lang)
                    .Replace("{duration}", Num(s.DurationMinutes, lang))
                    .Replace("{price}", Num((int)s.PriceAmount, lang))))
            .ToList();

        return new ListMessage(
            BotMessages.Get("services_header", lang),
            // The greeting only on first contact; mid-conversation uses a neutral intro.
            BotMessages.Get(greeting ? "greeting_body" : "services_intro", lang),
            BotMessages.Get("services_footer", lang),
            BotMessages.Get("services_button", lang),
            new[] { new ListSection(null, rows) });
    }

    private static TextMessage PricesList(ConversationTurn turn, string lang)
    {
        var sb = new StringBuilder(BotMessages.Get("prices_header", lang));
        foreach (var service in turn.Services.Where(s => s.IsActive).OrderBy(s => s.SortOrder))
        {
            sb.Append('\n').Append(BotMessages.Get("prices_row", lang)
                .Replace("{name}", Name(service, lang))
                .Replace("{price}", Num((int)service.PriceAmount, lang))
                .Replace("{duration}", Num(service.DurationMinutes, lang)));
        }

        return new TextMessage(sb.ToString());
    }

    private static string LocationText(ConversationTurn turn, string lang)
    {
        var address = lang == "en" ? turn.Clinic.AddressEn : turn.Clinic.AddressAr;
        var maps = "https://maps.google.com/?q=" + Uri.EscapeDataString(turn.Clinic.AddressEn);
        return BotMessages.Get("location", lang).Replace("{address}", address).Replace("{maps_link}", maps);
    }

    private static string Name(Service service, string lang) => lang == "en" ? service.NameEn : service.NameAr;

    private static readonly string[] MoreTimesEn =
        { "another time", "other time", "more time", "more times", "another slot", "other slot", "more slot", "later time" };

    private static readonly string[] MoreTimesAr =
        { "مواعيد تاني", "اوقات تاني", "أوقات تاني", "وقت تاني", "مواعيد أخر", "مواعيد اخر", "تواقيت تاني" };

    /// <summary>True when the patient typed a "show me other times" phrase (ar/en). Buttons can't carry it (only three fit).</summary>
    private static bool IsMoreTimesText(string? text)
        => !string.IsNullOrWhiteSpace(text)
            && PhraseMatch.ContainsAny(text, MoreTimesEn.Concat(MoreTimesAr));

    private static bool IsUnsupportedMedia(MessageType type) => type is
        MessageType.Image or MessageType.Audio or MessageType.Video or
        MessageType.Document or MessageType.Location;

    private static string Num(int value, string lang)
    {
        var latin = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (lang != "ar")
        {
            return latin;
        }

        var sb = new StringBuilder(latin.Length);
        foreach (var c in latin)
        {
            sb.Append(c is >= '0' and <= '9' ? (char)('\u0660' + (c - '0')) : c);
        }

        return sb.ToString();
    }
}
