using ClinicBot.Domain.Conversation;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;
using Xunit;

namespace ClinicBot.Tests;

public class ConversationStateMachineTests
{
    private static readonly Clinic Clinic = new()
    {
        Slug = "smileline-dubai", NameAr = "ع", NameEn = "SmileLine", Timezone = "Asia/Dubai",
        Currency = "AED", PhoneDisplay = "+971 4 123 4567", AddressAr = "دبي", AddressEn = "Dubai",
    };

    private static readonly List<Service> Services = new()
    {
        new Service { Code = "cleaning", NameAr = "تنظيف الأسنان", NameEn = "Scaling & polishing", DescriptionAr = "إزالة الجير", DescriptionEn = "Scaling", DurationMinutes = 30, PriceAmount = 250, IsActive = true, SortOrder = 1 },
        new Service { Code = "whitening", NameAr = "تبييض الأسنان", NameEn = "Teeth whitening", DescriptionAr = "تبييض", DescriptionEn = "Whitening", DurationMinutes = 60, PriceAmount = 900, IsActive = true, SortOrder = 2 },
    };

    private static TransitionResult Run(
        ConversationState state, Intent intent, string? code = null, int streak = 0,
        string lang = "ar", MessageType type = MessageType.Text)
    {
        var result = new IntentResult(intent, intent == Intent.Unknown ? 0.0 : 0.8, code);
        var turn = new ConversationTurn(state, lang, streak, type, result, lang, Services, Clinic);
        return new ConversationStateMachine().Handle(turn);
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
        Assert.Contains("٢٥٠", buttons.Body); // Arabic-Indic price
        Assert.NotNull(r.PendingServiceId);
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
        var text = Assert.IsType<TextMessage>(r.Plan.Messages[0]);
        Assert.Equal(BotMessages.Get("hours", "ar"), text.Body);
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
        Assert.Equal(ConversationStatus.Handoff, r.Status);
        Assert.Equal(HandoffReason.UnknownTwice, r.HandoffReason);
        Assert.Equal(0, r.UnknownStreak);
    }

    [Theory]
    [InlineData(Intent.Emergency, HandoffReason.Emergency)]
    [InlineData(Intent.MedicalQuestion, HandoffReason.MedicalQuestion)]
    [InlineData(Intent.RequestHuman, HandoffReason.PatientRequest)]
    public void Handoff_triggers_from_any_state(Intent intent, HandoffReason reason)
    {
        var r = Run(ConversationState.AwaitingService, intent);
        Assert.Equal(ConversationState.Handoff, r.State);
        Assert.Equal(ConversationStatus.Handoff, r.Status);
        Assert.Equal(reason, r.HandoffReason);
    }

    [Fact]
    public void Emergency_fills_the_phone_number()
    {
        var r = Run(ConversationState.AwaitingService, Intent.Emergency);
        var text = Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages));
        Assert.Contains("+971 4 123 4567", text.Body);
    }

    [Fact]
    public void T20_my_appointment_keeps_state_and_reports_none()
    {
        var r = Run(ConversationState.AwaitingService, Intent.MyAppointment);
        Assert.Equal(ConversationState.AwaitingService, r.State);
        var text = Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages));
        Assert.Equal(BotMessages.Get("my_appointment_none", "ar"), text.Body);
    }

    [Fact]
    public void Unsupported_media_replies_without_changing_state_or_streak()
    {
        var r = Run(ConversationState.AwaitingService, Intent.Unknown, streak: 1, type: MessageType.Image);
        Assert.Equal(ConversationState.AwaitingService, r.State);
        Assert.Equal(1, r.UnknownStreak); // unchanged
        Assert.Equal(BotMessages.Get("unsupported_media", "ar"), Assert.IsType<TextMessage>(Assert.Single(r.Plan.Messages)).Body);
    }

    [Fact]
    public void Sticker_is_silent()
    {
        var r = Run(ConversationState.AwaitingService, Intent.Unknown, type: MessageType.Sticker);
        Assert.Empty(r.Plan.Messages);
    }
}
