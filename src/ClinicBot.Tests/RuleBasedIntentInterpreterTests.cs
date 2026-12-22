using ClinicBot.Domain.Conversation;
using ClinicBot.Domain.Enums;
using Xunit;

namespace ClinicBot.Tests;

public class RuleBasedIntentInterpreterTests
{
    private static readonly IReadOnlyList<ServiceKeyword> Services = new[]
    {
        new ServiceKeyword("cleaning", "تنظيف الأسنان", "Scaling & polishing"),
        new ServiceKeyword("whitening", "تبييض الأسنان", "Teeth whitening"),
        new ServiceKeyword("checkup", "كشف وتشخيص", "Checkup & diagnosis"),
    };

    private static IntentResult Run(string text, string? replyId = null, string lang = "ar")
        => RuleBasedIntentInterpreter.Interpret(
            new InterpretRequest(text, replyId, lang, ConversationState.AwaitingService, Services));

    [Fact] public void Greeting() => Assert.Equal(Intent.Greeting, Run("السلام عليكم").Intent);
    [Fact] public void Prices() => Assert.Equal(Intent.Prices, Run("بكام؟").Intent);
    [Fact] public void Hours() => Assert.Equal(Intent.Hours, Run("مواعيد العمل؟").Intent);
    [Fact] public void Location() => Assert.Equal(Intent.Location, Run("فين العيادة؟").Intent);
    [Fact] public void RequestHuman() => Assert.Equal(Intent.RequestHuman, Run("عايز أكلم حد").Intent);
    [Fact] public void Emergency() => Assert.Equal(Intent.Emergency, Run("عندي نزيف").Intent);
    [Fact] public void MedicalQuestion() => Assert.Equal(Intent.MedicalQuestion, Run("ده تشخيص إيه؟").Intent);
    [Fact] public void Thanks() => Assert.Equal(Intent.Thanks, Run("شكرا").Intent);
    [Fact] public void Unknown() => Assert.Equal(Intent.Unknown, Run("asdkjhasd").Intent);

    private static readonly IReadOnlyList<string> Insurers = new[] { "Daman", "AXA", "Bupa" };

    private static IntentResult RunIns(string text)
        => RuleBasedIntentInterpreter.Interpret(
            new InterpretRequest(text, null, "ar", ConversationState.AwaitingService, Services, Insurers));

    [Fact]
    public void Insurance_accepted_by_name()
    {
        var r = RunIns("هل بتقبلوا Daman؟");
        Assert.Equal(Intent.Insurance, r.Intent);
        Assert.Equal("Daman", r.MatchedInsurer);
    }

    [Fact]
    public void Insurance_unaccepted_by_name_is_still_detected()
    {
        var r = RunIns("do you take Oman Insurance?");
        Assert.Equal(Intent.Insurance, r.Intent);
        Assert.Equal("Oman Insurance", r.MatchedInsurer);
    }

    [Fact]
    public void Insurance_generic_has_no_insurer()
    {
        var r = RunIns("عندكم تأمين؟");
        Assert.Equal(Intent.Insurance, r.Intent);
        Assert.Null(r.MatchedInsurer);
    }

    [Fact]
    public void Service_name_alone_is_service_inquiry()
    {
        var r = Run("تنظيف");
        Assert.Equal(Intent.ServiceInquiry, r.Intent);
        Assert.Equal("cleaning", r.ServiceCode);
    }

    [Fact]
    public void Misspelled_service_matches_fuzzily()
    {
        var r = Run("تنضيف"); // E5 typo of تنظيف
        Assert.Equal(Intent.ServiceInquiry, r.Intent);
        Assert.Equal("cleaning", r.ServiceCode);
    }

    [Fact]
    public void English_service_beats_greeting()
    {
        // "Hi" would match Greeting, but a service name is checked first (section 10).
        var r = Run("Hi, do you do whitening?", lang: "en");
        Assert.Equal(Intent.ServiceInquiry, r.Intent);
        Assert.Equal("whitening", r.ServiceCode);
    }

    [Fact]
    public void Book_plus_service_is_book_service()
    {
        var r = Run("عايز احجز تنظيف");
        Assert.Equal(Intent.BookService, r.Intent);
        Assert.Equal("cleaning", r.ServiceCode);
    }

    [Theory]
    [InlineData("svc:cleaning", Intent.ServiceInquiry, "cleaning")]
    [InlineData("ask:prices", Intent.Prices, null)]
    [InlineData("ask:my_appointment", Intent.MyAppointment, null)]
    [InlineData("book:team", Intent.RequestHuman, null)]
    [InlineData("book:new", Intent.BookService, null)]
    public void Button_replies_map_with_full_confidence(string replyId, Intent expected, string? code)
    {
        var r = Run(string.Empty, replyId);
        Assert.Equal(expected, r.Intent);
        Assert.Equal(1.0, r.Confidence);
        Assert.Equal(code, r.ServiceCode);
    }
}
