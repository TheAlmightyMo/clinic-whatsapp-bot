using ClinicBot.Domain.Conversation;
using ClinicBot.Domain.Messaging;
using Xunit;

namespace ClinicBot.Tests;

/// <summary>
/// The composer may reword the state machine's facts and nothing else. These pin the
/// guarantee that keeps the must-never list true while a model is writing: a reply
/// stating a service, price or time that was not provided is discarded, and the
/// approved BotMessages wording is sent instead.
/// </summary>
public class ReplyComposerTests
{
    private static readonly ReplyFacts Facts = new(
        "booking_summary", "تنظيف الأسنان", 250m, "AED", 30,
        SlotLabel: "الاثنين ٢١ ديسمبر، ١٢:٠٠ مساءً",
        PatientName: "محمود",
        Address: "دبي",
        OtherServiceNames: new[] { "تبييض الأسنان", "علاج عصب" });

    private const string Fallback =
        "تأكيد الحجز:\nالخدمة: تنظيف الأسنان\nالوقت: الاثنين ٢١ ديسمبر، ١٢:٠٠ مساءً (٣٠ دقيقة)\nالمكان: دبي\nالسعر: ٢٥٠ درهم";

    // --- the validator ---

    [Fact]
    public void A_faithful_rewording_is_accepted()
        => Assert.True(ReplyValidator.IsFaithful(
            "تمام يا محمود، حجزنا تنظيف الأسنان يوم الاثنين ٢١ ديسمبر الساعة ١٢:٠٠ مساءً، ٣٠ دقيقة، ٢٥٠ درهم.",
            Facts, Fallback));

    [Fact]
    public void An_invented_price_is_rejected()
        => Assert.False(ReplyValidator.IsFaithful(
            "حجزنا تنظيف الأسنان الاثنين ٢١ ديسمبر ١٢:٠٠، السعر ٤٠٠ درهم.", Facts, Fallback));

    [Fact]
    public void An_invented_time_is_rejected()
        => Assert.False(ReplyValidator.IsFaithful(
            "حجزنا تنظيف الأسنان الساعة ٩:٠٠ صباحاً، ٢٥٠ درهم.", Facts, Fallback));

    [Fact]
    public void Another_service_is_rejected()
        => Assert.False(ReplyValidator.IsFaithful(
            "حجزنا تبييض الأسنان الاثنين ٢١ ديسمبر ١٢:٠٠، ٢٥٠ درهم.", Facts, Fallback));

    [Fact]
    public void A_leaked_placeholder_is_rejected()
        => Assert.False(ReplyValidator.IsFaithful("حجزنا {name} الساعة ١٢:٠٠.", Facts, Fallback));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_text_is_rejected(string text)
        => Assert.False(ReplyValidator.IsFaithful(text, Facts, Fallback));

    [Fact]
    public void Too_long_is_rejected()
        => Assert.False(ReplyValidator.IsFaithful(new string('ا', ReplyValidator.MaxLength + 1), Facts, Fallback));

    [Fact]
    public void Latin_and_arabic_indic_digits_compare_equal()
        => Assert.True(ReplyValidator.IsFaithful(
            "تنظيف الأسنان، 250 درهم، 30 دقيقة.", Facts, Fallback));

    // --- the composer on top of a model ---

    private sealed class FakeLlm : ILlmClient
    {
        private readonly string? _response;
        public FakeLlm(string? response) => _response = response;

        public Task<string?> CompleteAsync(string system, string user, CancellationToken ct = default)
            => Task.FromResult(_response);
    }

    private static Task<string?> Compose(string? modelSaid)
        => new LlmReplyComposer(new FakeLlm(modelSaid)).ComposeAsync(Facts, Fallback, "ar");

    [Fact]
    public async Task A_faithful_composition_is_used()
    {
        var text = await Compose("حجزنا تنظيف الأسنان الاثنين ٢١ ديسمبر ١٢:٠٠ مساءً، ٢٥٠ درهم.");
        Assert.NotNull(text);
        Assert.Contains("تنظيف الأسنان", text);
    }

    [Fact]
    public async Task An_unfaithful_composition_falls_back_to_botmessages()
        => Assert.Null(await Compose("حجزنا تبييض الأسنان بـ ٤٠٠ درهم الساعة ٩:٠٠."));

    [Fact]
    public async Task A_model_failure_falls_back_to_botmessages()
        => Assert.Null(await Compose(null));

    [Fact]
    public async Task Surrounding_quotes_are_stripped()
    {
        var text = await Compose("\"تنظيف الأسنان، ٢٥٠ درهم، ٣٠ دقيقة.\"");
        Assert.NotNull(text);
        Assert.DoesNotContain("\"", text);
    }

    [Fact]
    public async Task The_null_composer_always_uses_botmessages()
        => Assert.Null(await new NullReplyComposer().ComposeAsync(Facts, Fallback, "ar"));
}
