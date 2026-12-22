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
            case Intent.Prices:
                return Info(turn, lang, PricesList(turn, lang), "prices");
            case Intent.Hours:
                return Info(turn, lang, new TextMessage(BotMessages.Get("hours", lang)), "hours");
            case Intent.Location:
                return Info(turn, lang, new TextMessage(LocationText(turn, lang)), "location");
            case Intent.Thanks:
                return Info(turn, lang, new TextMessage(BotMessages.Get("thanks_ack", lang)), "thanks");
        }

        // Free-text booking from any state: "I want <service> [on <date>] [at <time>]".
        // The LLM proposed the service and time; here the state machine is the authority
        // that validates the time against real availability (instinct #2/#3).
        if (turn.Intent.Intent == Intent.BookService && turn.Intent.ServiceCode is not null)
        {
            return BookRequested(turn, lang);
        }

        return turn.CurrentState switch
        {
            ConversationState.New => Welcome(turn, lang),
            ConversationState.AwaitingService => HandleAwaitingService(turn, lang),
            ConversationState.AwaitingBookIntent => HandleAwaitingBookIntent(turn, lang),
            ConversationState.AwaitingSlot => HandleAwaitingSlot(turn, lang),
            ConversationState.AwaitingConfirm => HandleAwaitingConfirm(turn, lang),
            _ => Welcome(turn, lang), // later-session states: keep the conversation safe
        };
    }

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
                var service = turn.Services.FirstOrDefault(s => s.Code == intent.ServiceCode);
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
                // A different service name re-opens its details; otherwise re-show the pending one.
                if (turn.Intent is { Intent: Intent.ServiceInquiry, ServiceCode: { } code })
                {
                    var picked = turn.Services.FirstOrDefault(s => s.Code == code);
                    if (picked is not null)
                    {
                        return ServiceDetails(turn, lang, picked);
                    }
                }

                var pending = FindPending(turn);
                return pending is not null ? ServiceDetails(turn, lang, pending) : Welcome(turn, lang);
        }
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

        if (turn.OfferedSlots is { Count: > 0 } current)
        {
            // A request for a time we never offered -> say it is not available and name
            // the nearest real one, instead of silently re-sending the list (instinct #2d).
            // Anything else -> guide, without repeating the identical offer.
            return HasTimeHint(turn.Text)
                ? ReofferWith(turn, lang, current,
                    BotMessages.Get("time_not_offered", lang).Replace("{slot}", lang == "en" ? current[0].LabelEn : current[0].LabelAr))
                : ReofferWith(turn, lang, current, BotMessages.Get("pick_a_slot", lang));
        }

        return Welcome(turn, lang);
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

                if (turn.OfferedSlots is not { Count: > 0 })
                {
                    return Welcome(turn, lang); // lost the chosen slot -> restart safely
                }

                // Unrecognized: one short line + the options, never a repeat of the
                // confirmation that was already sent (instinct #2a).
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
            Plan = new OutboundPlan(messages),
            Events = new TransitionEvent[]
            {
                new(ConversationEventType.StateTransition, turn.CurrentState.ToString(), ConversationState.Booked.ToString()),
            },
        };
    }

    private TransitionResult Cancel(ConversationTurn turn, string lang)
        => Transition(turn, lang, ConversationState.AwaitingService, 0, null,
            OutboundPlan.Of(new TextMessage(BotMessages.Get("cancel_ack", lang))), "cancelled");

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

    // Free-text booking: the patient named a service (and maybe a day/time). The LLM
    // only proposed; here the state machine validates a requested time against real
    // availability and either confirms it or offers the nearest slots (instinct #2/#3).
    private TransitionResult BookRequested(ConversationTurn turn, string lang)
    {
        var service = turn.Services.FirstOrDefault(s => s.Code == turn.Intent.ServiceCode);
        if (service is null || turn.WorkingHours is null)
        {
            return Welcome(turn, lang); // nothing to book against -> services (no re-greet)
        }

        var booked = turn.BookedSlots ?? Array.Empty<BookedSlot>();

        if (turn.Intent.RequestedDate is { } date && turn.Intent.RequestedTime is { } time)
        {
            var requestedLocal = date.ToDateTime(time);
            var exact = _slotService.FindAvailableSlotAt(
                requestedLocal, service.DurationMinutes, turn.WorkingHours, booked, turn.Clinic, turn.NowUtc);
            if (exact is not null)
            {
                return BookingSummary(turn, lang, ToOffered(exact), service); // exact time is free
            }

            return OfferSlotsFor(turn, lang, service, "time_unavailable"); // state it, offer the nearest
        }

        return OfferSlotsFor(turn, lang, service); // service known, no specific time
    }

    private TransitionResult OfferSlotsFor(ConversationTurn turn, string lang, Service service, string? headerKey = null)
    {
        var slots = _slotService.NextSlots(
            service.DurationMinutes, turn.WorkingHours!, turn.BookedSlots ?? Array.Empty<BookedSlot>(),
            turn.Clinic, turn.NowUtc, count: 3);

        return slots.Count == 0
            ? HandoffNoAvailability(turn, lang)
            : SlotsOffer(turn, lang, slots, 0, headerKey ?? "slots_offer_body", service.Id);
    }

    private static OfferedSlot ToOffered(SlotOption s)
        => new(s.StartUtc, s.LabelAr, s.LabelEn, s.ShortAr, s.ShortEn);

    private static TransitionResult SlotsOffer(
        ConversationTurn turn, string lang, IReadOnlyList<SlotOption> slots, int round = 0,
        string headerKey = "slots_offer_body", Guid? pendingServiceId = null)
    {
        var header = (round == 0 ? NamePrefix(turn, lang) : string.Empty) + BotMessages.Get(headerKey, lang).Split('\n')[0];
        var body = new StringBuilder(header);
        var buttons = new List<ReplyButton>();
        var offered = new List<OfferedSlot>();
        for (var i = 0; i < slots.Count; i++)
        {
            var s = slots[i];
            body.Append('\n').Append(Num(i + 1, lang)).Append(") ").Append(lang == "en" ? s.LabelEn : s.LabelAr);
            buttons.Add(new ReplyButton($"slot:{i + 1}", lang == "en" ? s.ShortEn : s.ShortAr));
            offered.Add(new OfferedSlot(s.StartUtc, s.LabelAr, s.LabelEn, s.ShortAr, s.ShortEn));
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
            Events = new TransitionEvent[]
            {
                new(ConversationEventType.StateTransition, turn.CurrentState.ToString(), ConversationState.AwaitingSlot.ToString()),
                new(ConversationEventType.Intent, Detail: "slots_offered"),
            },
        };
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

    // Confirm step, unrecognized input: name the options without repeating the summary.
    private static TransitionResult ConfirmOptions(ConversationTurn turn, string lang)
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
            Plan = OutboundPlan.Of(new ButtonMessage(null, BotMessages.Get("not_understood_confirm", lang), null, buttons)),
            Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: "not_understood") },
        };
    }

    private static readonly string[] AffirmativeEn =
        { "ok", "okay", "yes", "yeah", "yep", "sure", "fine", "go ahead", "sounds good", "perfect", "great", "confirm", "book it", "that works", "works for me" };

    private static readonly string[] AffirmativeAr =
        { "تمام", "خليها", "ماشي", "اوك", "أوك", "اوكي", "أوكي", "حلو", "موافق", "ماشى", "يلا", "يالا", "أيوه", "ايوه", "اه ماشي", "كده تمام", "زينة" };

    // A clear acceptance of what was just offered (never a cancel word; those win first).
    private static bool IsAffirmative(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var lower = text.ToLowerInvariant().Trim();
        return Array.Exists(AffirmativeEn, lower.Contains) || Array.Exists(AffirmativeAr, text.Contains);
    }

    private static readonly string[] TimeWordsEn =
        { "am", "pm", "morning", "afternoon", "evening", "o'clock", "oclock", "noon", "at " };

    private static readonly string[] TimeWordsAr =
        { "ساعة", "الساعة", "الساعه", "الصبح", "العصر", "الضهر", "الظهر", "بالليل", "مساء", "صباح",
          "واحد", "اتنين", "اثنين", "تلات", "ثلاث", "اربع", "أربع", "خمس", "ست", "سبع", "تمان", "تسع", "عشر" };

    // A request that names a time (digits, Arabic-Indic digits, or a clock/number word).
    private static bool HasTimeHint(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (text.Any(char.IsDigit) || text.Any(c => c is >= '\u0660' and <= '\u0669'))
        {
            return true;
        }

        var lower = text.ToLowerInvariant();
        return Array.Exists(TimeWordsEn, lower.Contains) || Array.Exists(TimeWordsAr, text.Contains);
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

        return Transition(turn, lang, ConversationState.AwaitingBookIntent, 0, service.Id,
            OutboundPlan.Of(new ButtonMessage(name, body, null, buttons)), $"service={service.Code}");
    }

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
    {
        if (string.IsNullOrEmpty(turn.PatientName))
        {
            return string.Empty;
        }

        var parts = turn.PatientName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var first = parts.Length > 0 ? parts[0] : turn.PatientName;
        return BotMessages.Get("name_prefix", lang).Replace("{name}", first);
    }

    private static readonly string[] CancelWordsEn =
        { "cancel", "forget it", "nevermind", "never mind", "no thanks", "not now", "drop it", "abort", "stop it" };

    // Clear cancels/refusals only; bare roots that collide with ordinary words are left out.
    private static readonly string[] CancelWordsAr =
        { "الغاء", "إلغاء", "الغي", "ألغي", "إلغي", "كنسل", "مش عايز", "مش عاوز", "لا خلاص", "لأ خلاص", "خلاص بلاش", "لا شكرا", "لأ شكرا", "مش هكمل", "سيبها" };

    /// <summary>A cancel button or a clear refusal/cancel phrase — never "yes" (instinct #6).</summary>
    private static bool IsCancel(ConversationTurn turn)
    {
        if (turn.ReplyId == "book:cancel")
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(turn.Text))
        {
            return false;
        }

        var lower = turn.Text.ToLowerInvariant();
        return Array.Exists(CancelWordsEn, lower.Contains) || Array.Exists(CancelWordsAr, turn.Text.Contains);
    }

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
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var lower = text.ToLowerInvariant();
        return Array.Exists(MoreTimesEn, lower.Contains) || Array.Exists(MoreTimesAr, text.Contains);
    }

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
