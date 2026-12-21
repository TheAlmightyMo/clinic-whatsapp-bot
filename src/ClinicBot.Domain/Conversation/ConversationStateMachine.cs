using System.Text;
using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;

namespace ClinicBot.Domain.Conversation;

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
    Appointment? NearestAppointment = null,
    string? ReplyId = null,
    Guid? PendingServiceId = null,
    IReadOnlyList<WorkingHour>? WorkingHours = null,
    IReadOnlyList<BookedSlot>? BookedSlots = null,
    DateTimeOffset NowUtc = default,
    int SlotRound = 0,
    IReadOnlyList<OfferedSlot>? OfferedSlots = null);

/// <summary>
/// The only place conversations.state changes (CONSTITUTION art. 6). Pure and
/// side-effect free. Session 5 covered T1–T5, T20, handoff and media; Session 6
/// adds the booking path T6/T7 (book:now -> three real slots -> AwaitingSlot) and
/// T9 (slot:n -> booking summary -> AwaitingConfirm). No booking is written yet
/// (that is Session 7). "More times" (T10/T11) is deferred: three slot buttons
/// are shown (per DEMO_SCRIPT 0:30), which uses all three WhatsApp button slots.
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
        }

        return turn.CurrentState switch
        {
            ConversationState.New => Welcome(turn, lang),
            ConversationState.AwaitingService => HandleAwaitingService(turn, lang),
            ConversationState.AwaitingBookIntent => HandleAwaitingBookIntent(turn, lang),
            ConversationState.AwaitingSlot => HandleAwaitingSlot(turn, lang),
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

            case Intent.Prices:
                return Transition(turn, lang, ConversationState.AwaitingService, 0, null,
                    OutboundPlan.Of(PricesList(turn, lang), ServicesList(turn, lang)), "prices");

            case Intent.Hours:
                return Transition(turn, lang, ConversationState.AwaitingService, 0, null,
                    OutboundPlan.Of(new TextMessage(BotMessages.Get("hours", lang)), ServicesList(turn, lang)), "hours");

            case Intent.Location:
                return Transition(turn, lang, ConversationState.AwaitingService, 0, null,
                    OutboundPlan.Of(new TextMessage(LocationText(turn, lang)), ServicesList(turn, lang)), "location");

            case Intent.Thanks:
                return Transition(turn, lang, ConversationState.AwaitingService, 0, null,
                    OutboundPlan.Of(ServicesList(turn, lang)), "thanks");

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
        if (turn.ReplyId is { } reply && reply.StartsWith("slot:", StringComparison.Ordinal)
            && int.TryParse(reply["slot:".Length..], out var n)
            && turn.OfferedSlots is { } offered && n >= 1 && n <= offered.Count)
        {
            return BookingSummary(turn, lang, offered[n - 1]); // T9
        }

        // Unrecognised tap (incl. slot:more, deferred): re-show the stored slots.
        if (turn.OfferedSlots is { Count: > 0 })
        {
            return ReofferStored(turn, lang, turn.OfferedSlots);
        }

        return Welcome(turn, lang);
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

    private static TransitionResult SlotsOffer(ConversationTurn turn, string lang, IReadOnlyList<SlotOption> slots)
    {
        var header = BotMessages.Get("slots_offer_body", lang).Split('\n')[0];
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
            PendingServiceId = turn.PendingServiceId,
            OfferedSlots = offered,
            SlotRound = 0,
            Language = lang,
            Plan = OutboundPlan.Of(new ButtonMessage(null, body.ToString(), null, buttons)),
            Events = new TransitionEvent[]
            {
                new(ConversationEventType.StateTransition, turn.CurrentState.ToString(), ConversationState.AwaitingSlot.ToString()),
                new(ConversationEventType.Intent, Detail: "slots_offered"),
            },
        };
    }

    private static TransitionResult ReofferStored(ConversationTurn turn, string lang, IReadOnlyList<OfferedSlot> offered)
    {
        var header = BotMessages.Get("slots_offer_body", lang).Split('\n')[0];
        var body = new StringBuilder(header);
        var buttons = new List<ReplyButton>();
        for (var i = 0; i < offered.Count; i++)
        {
            body.Append('\n').Append(Num(i + 1, lang)).Append(") ").Append(lang == "en" ? offered[i].LabelEn : offered[i].LabelAr);
            buttons.Add(new ReplyButton($"slot:{i + 1}", lang == "en" ? offered[i].ShortEn : offered[i].ShortAr));
        }

        return new TransitionResult
        {
            State = ConversationState.AwaitingSlot, Status = ConversationStatus.Bot, UnknownStreak = 0,
            PendingServiceId = turn.PendingServiceId, Language = lang,
            Plan = OutboundPlan.Of(new ButtonMessage(null, body.ToString(), null, buttons)),
            Events = Array.Empty<TransitionEvent>(),
        };
    }

    private TransitionResult BookingSummary(ConversationTurn turn, string lang, OfferedSlot slot)
    {
        var service = FindPending(turn);
        if (service is null)
        {
            return Welcome(turn, lang);
        }

        var body = BotMessages.Get("booking_summary_body", lang)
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
            PendingServiceId = turn.PendingServiceId, Language = lang,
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

    private TransitionResult Welcome(ConversationTurn turn, string lang)
        => Transition(turn, lang, ConversationState.AwaitingService, 0, null,
            OutboundPlan.Of(ServicesList(turn, lang)), "greeting");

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
        OutboundMessage message = turn.NearestAppointment is null
            ? new TextMessage(BotMessages.Get("my_appointment_none", lang))
            : new TextMessage(BotMessages.Get("my_appointment_found", lang));

        return new TransitionResult
        {
            State = turn.CurrentState, Status = ConversationStatus.Bot, UnknownStreak = 0, Language = lang,
            Plan = OutboundPlan.Of(message),
            Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: "my_appointment") },
        };
    }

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

    private static Service? FindPending(ConversationTurn turn)
        => turn.PendingServiceId is { } id ? turn.Services.FirstOrDefault(s => s.Id == id) : null;

    private static ListMessage ServicesList(ConversationTurn turn, string lang)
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
            BotMessages.Get("greeting_body", lang),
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
