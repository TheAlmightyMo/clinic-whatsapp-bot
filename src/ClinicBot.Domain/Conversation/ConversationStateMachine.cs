using System.Text;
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
    Appointment? NearestAppointment = null);

/// <summary>
/// The only place conversations.state changes (CONSTITUTION art. 6). Pure and
/// side-effect free: it returns the new state, the messages to send, and the
/// events to log; the caller applies them. Session 5 scope: T1–T5 and T20 from
/// CONVERSATION_SPEC.md section 3.1, plus the handoff triggers and unsupported
/// media that apply from any state. The booking states (T6+) arrive in later
/// sessions; until then they fall back to re-showing the services (no dead-end).
/// </summary>
public sealed class ConversationStateMachine
{
    public TransitionResult Handle(ConversationTurn turn)
    {
        var lang = turn.DetectedLanguage;

        // Sticker / reaction -> silence (CONVERSATION_SPEC.md section 6).
        if (turn.MessageType == MessageType.Sticker)
        {
            return Keep(turn, lang, OutboundPlan.Empty);
        }

        // Other media -> fixed reply, no state change, no unknown_streak change.
        if (IsUnsupportedMedia(turn.MessageType))
        {
            return Keep(turn, lang, OutboundPlan.Of(new TextMessage(BotMessages.Get("unsupported_media", lang))));
        }

        // Handoff triggers from any state (section 5, H1–H3 / H7).
        switch (turn.Intent.Intent)
        {
            case Intent.Emergency:
                return Handoff(turn, lang, HandoffReason.Emergency, "emergency_notice");
            case Intent.MedicalQuestion:
                return Handoff(turn, lang, HandoffReason.MedicalQuestion, "medical_redirect");
            case Intent.RequestHuman:
                return Handoff(turn, lang, HandoffReason.PatientRequest, "handoff_notice");
            case Intent.MyAppointment:
                return MyAppointment(turn, lang); // T20, any state
        }

        // First message (New): T1 welcome + services.
        if (turn.CurrentState == ConversationState.New)
        {
            return Welcome(turn, lang);
        }

        if (turn.CurrentState == ConversationState.AwaitingService)
        {
            return HandleAwaitingService(turn, lang);
        }

        // Later-session states — keep the conversation safe for now.
        return Welcome(turn, lang);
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
                return AskWhichService(turn, lang); // "I want to book" without a service (E3)

            case Intent.Prices: // T3
                return Transition(turn, lang, ConversationState.AwaitingService, 0, null,
                    OutboundPlan.Of(PricesList(turn, lang), ServicesList(turn, lang)), "prices");

            case Intent.Hours: // T4
                return Transition(turn, lang, ConversationState.AwaitingService, 0, null,
                    OutboundPlan.Of(new TextMessage(BotMessages.Get("hours", lang)), ServicesList(turn, lang)), "hours");

            case Intent.Location: // T4
                return Transition(turn, lang, ConversationState.AwaitingService, 0, null,
                    OutboundPlan.Of(new TextMessage(LocationText(turn, lang)), ServicesList(turn, lang)), "location");

            case Intent.Thanks:
                return Transition(turn, lang, ConversationState.AwaitingService, 0, null,
                    OutboundPlan.Of(ServicesList(turn, lang)), "thanks");

            default: // Unknown (T5)
                return Unknown(turn, lang);
        }
    }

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
            // H4: two unknowns in a row -> handoff.
            return new TransitionResult
            {
                State = ConversationState.Handoff,
                Status = ConversationStatus.Handoff,
                HandoffReason = HandoffReason.UnknownTwice,
                UnknownStreak = 0,
                Language = lang,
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
            State = ConversationState.AwaitingService,
            Status = ConversationStatus.Bot,
            UnknownStreak = streak,
            Language = lang,
            Plan = OutboundPlan.Of(new ButtonMessage(null, BotMessages.Get("unknown_first", lang), null, buttons)),
            Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: "unknown") },
        };
    }

    private TransitionResult MyAppointment(ConversationTurn turn, string lang)
    {
        OutboundMessage message = turn.NearestAppointment is null
            ? new TextMessage(BotMessages.Get("my_appointment_none", lang))
            : new TextMessage(BotMessages.Get("my_appointment_found", lang)); // filled by later sessions once bookings exist

        return new TransitionResult
        {
            State = turn.CurrentState,
            Status = ConversationStatus.Bot,
            UnknownStreak = 0,
            Language = lang,
            Plan = OutboundPlan.Of(message),
            Events = new TransitionEvent[] { new(ConversationEventType.Intent, Detail: "my_appointment") },
        };
    }

    private TransitionResult Handoff(ConversationTurn turn, string lang, HandoffReason reason, string messageKey)
    {
        var body = BotMessages.Get(messageKey, lang).Replace("{phone_display}", turn.Clinic.PhoneDisplay);
        return new TransitionResult
        {
            State = ConversationState.Handoff,
            Status = ConversationStatus.Handoff,
            HandoffReason = reason,
            UnknownStreak = 0,
            Language = lang,
            Plan = OutboundPlan.Of(new TextMessage(body)),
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
            State = to,
            Status = ConversationStatus.Bot,
            UnknownStreak = streak,
            PendingServiceId = pendingServiceId,
            Language = lang,
            Plan = plan,
            Events = events,
        };
    }

    private static TransitionResult Keep(ConversationTurn turn, string lang, OutboundPlan plan) => new()
    {
        State = turn.CurrentState,
        Status = ConversationStatus.Bot,
        UnknownStreak = turn.UnknownStreak,
        Language = lang,
        Plan = plan,
        Events = Array.Empty<TransitionEvent>(),
    };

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

    // Arabic-Indic digits in Arabic, Latin in English (CONVERSATION_SPEC.md 1.7).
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
