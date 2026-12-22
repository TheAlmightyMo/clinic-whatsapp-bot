using ClinicBot.Domain.Conversation;
using ClinicBot.Domain.Enums;
using Xunit;

namespace ClinicBot.Tests;

public class LlmIntentInterpreterTests
{
    private sealed class FakeLlm : ILlmClient
    {
        private readonly string? _response;
        public int Calls { get; private set; }
        public FakeLlm(string? response) => _response = response;

        public Task<string?> CompleteAsync(string system, string user, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(_response);
        }
    }

    private static readonly ServiceKeyword[] Services =
    {
        new("cleaning", "تنظيف الأسنان", "Scaling & polishing", 250, 30),
        new("whitening", "تبييض الأسنان", "Teeth whitening", 900, 60),
    };

    private static InterpretRequest Req(string text, string? replyId = null)
        => new(text, replyId, "ar", ConversationState.AwaitingService, Services, Today: new DateOnly(2026, 12, 21));

    [Fact]
    public async Task A_button_reply_never_calls_the_model()
    {
        var fake = new FakeLlm("{\"intent\":\"book\"}");
        await new LlmIntentInterpreter(fake).InterpretAsync(Req("احجز الآن", replyId: "book:now"));
        Assert.Equal(0, fake.Calls); // flow buttons stay on the rules (keeps injection out of controls)
    }

    [Fact]
    public async Task A_confident_keyword_skips_the_model()
    {
        var fake = new FakeLlm("{\"intent\":\"other\"}");
        var r = await new LlmIntentInterpreter(fake).InterpretAsync(Req("عايز اعرف الاسعار"));
        Assert.Equal(0, fake.Calls);
        Assert.Equal(Intent.Prices, r.Intent);
    }

    [Fact]
    public async Task Unknown_free_text_calls_the_model_and_maps_a_booking_with_time()
    {
        var json = "{\"intent\":\"book\",\"service\":\"cleaning\",\"date\":\"2026-12-23\",\"time\":\"17:00\",\"confidence\":0.9}";
        var fake = new FakeLlm(json);
        var r = await new LlmIntentInterpreter(fake).InterpretAsync(Req("ممكن ميعاد بعد بكرة بالليل؟"));
        Assert.Equal(1, fake.Calls);
        Assert.Equal(Intent.BookService, r.Intent);
        Assert.Equal("cleaning", r.ServiceCode);
        Assert.Equal(new DateOnly(2026, 12, 23), r.RequestedDate);
        Assert.Equal(new TimeOnly(17, 0), r.RequestedTime);
    }

    [Fact]
    public async Task Json_wrapped_in_prose_or_fences_is_still_parsed()
    {
        var fake = new FakeLlm("Here you go:\n```json\n{\"intent\":\"prices\",\"confidence\":0.8}\n```");
        var r = await new LlmIntentInterpreter(fake).InterpretAsync(Req("بتاخدوا كام بالظبط يا جماعة"));
        Assert.Equal(Intent.Prices, r.Intent);
    }

    [Fact]
    public async Task A_low_confidence_guess_becomes_unknown_with_a_service_code()
    {
        var fake = new FakeLlm("{\"intent\":\"book\",\"service\":\"whitening\",\"confidence\":0.2}");
        var r = await new LlmIntentInterpreter(fake).InterpretAsync(Req("مش عارف بصراحة"));
        Assert.Equal(Intent.Unknown, r.Intent);  // the state machine will ask "did you mean whitening?"
        Assert.Equal("whitening", r.ServiceCode);
    }

    [Fact]
    public async Task A_model_failure_falls_back_to_the_rules()
    {
        var fake = new FakeLlm(null); // no key / timeout / HTTP error
        var r = await new LlmIntentInterpreter(fake).InterpretAsync(Req("حاجة غريبة خالص مش مفهومة"));
        Assert.Equal(1, fake.Calls);
        Assert.Equal(Intent.Unknown, r.Intent);
    }
}
