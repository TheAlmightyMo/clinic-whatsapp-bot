using ClinicBot.Domain.Messaging;
using Xunit;

namespace ClinicBot.Tests;

public class BotMessagesTests
{
    private static readonly string[] ButtonLabelKeys =
    {
        "services_button", "btn_book_now", "btn_book_other", "btn_book_team", "btn_more_times",
        "btn_confirm", "btn_change_time", "btn_cancel", "btn_book_new", "btn_my_appointment",
        "btn_unknown_book", "btn_unknown_prices", "btn_unknown_team",
    };

    private static readonly string[] HeaderFooterKeys = { "services_header", "services_footer" };

    [Fact]
    public void Every_message_has_both_languages()
    {
        foreach (var (key, message) in BotMessages.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(message.Ar), $"{key} missing Arabic");
            Assert.False(string.IsNullOrWhiteSpace(message.En), $"{key} missing English");
        }
    }

    [Fact]
    public void Key_strings_are_verbatim_from_the_spec()
    {
        Assert.Contains("عيادة سمايل لاين لطب الأسنان", BotMessages.Get("greeting_body", "ar"));
        Assert.Contains("🦷", BotMessages.Get("greeting_body", "ar"));
        Assert.Contains("تم تأكيد حجزك ✅", BotMessages.Get("booking_confirmed_body", "ar"));
        Assert.Contains("✅", BotMessages.Get("booking_confirmed_body", "en"));
        Assert.Contains("working hours", BotMessages.Get("handoff_notice", "en"));
        Assert.Equal("ساعات العمل: السبت – الخميس، ٩ صباحاً – ٦ مساءً. الجمعة إجازة.", BotMessages.Get("hours", "ar"));
        Assert.Contains("medical question", BotMessages.Get("medical_redirect", "en"));
    }

    [Fact]
    public void Language_fallback_defaults_to_arabic()
        => Assert.Equal(BotMessages.Get("hours", "ar"), BotMessages.Get("hours").For("fr"));

    [Fact]
    public void Button_titles_fit_whatsapp_limit_of_20()
    {
        foreach (var key in ButtonLabelKeys)
        {
            var message = BotMessages.Get(key);
            Assert.True(message.Ar.Length <= 20, $"{key} ar too long: {message.Ar.Length}");
            Assert.True(message.En.Length <= 20, $"{key} en too long: {message.En.Length}");
        }
    }

    [Fact]
    public void Headers_and_footers_fit_whatsapp_limit_of_60()
    {
        foreach (var key in HeaderFooterKeys)
        {
            Assert.True(BotMessages.Get(key).Ar.Length <= 60);
            Assert.True(BotMessages.Get(key).En.Length <= 60);
        }
    }

    [Fact]
    public void Missing_key_throws()
        => Assert.Throws<KeyNotFoundException>(() => BotMessages.Get("no_such_key"));
}
