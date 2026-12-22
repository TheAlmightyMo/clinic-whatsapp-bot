using ClinicBot.Domain.Conversation;
using Xunit;

namespace ClinicBot.Tests;

/// <summary>
/// Guards for the shared-token class of bug. Any matcher that resolves on a token
/// shared with another entity — or merely hidden inside a longer word — mis-resolves
/// silently. These pin the invariant for every rules matcher, not just service names.
/// </summary>
public class MatcherGuardTests
{
    private static readonly IReadOnlyList<ServiceKeyword> Services = new[]
    {
        new ServiceKeyword("cleaning", "تنظيف الأسنان", "Scaling & polishing"),
        new ServiceKeyword("whitening", "تبييض الأسنان", "Teeth whitening"),
        new ServiceKeyword("root-canal", "علاج عصب", "Root canal"),
    };

    [Fact]
    public void A_word_shared_by_two_service_names_identifies_neither()
        => Assert.Null(RuleBasedIntentInterpreter.MentionedServiceCode("الأسنان", Services));

    [Theory]
    [InlineData("تبييض الأسنان", "whitening")]
    [InlineData("عايز تنظيف", "cleaning")]
    [InlineData("علاج عصب", "root-canal")]
    public void A_distinctive_word_identifies_its_own_service(string text, string code)
        => Assert.Equal(code, RuleBasedIntentInterpreter.MentionedServiceCode(text, Services));

    // --- whole-token matching: a short needle must not hide inside a longer word ---

    [Theory]
    [InlineData("انا مستني", "ست")]       // "six" inside "waiting"
    [InlineData("شايفين العيادة", "فين")]  // "where" inside "we see"
    [InlineData("الفم كامل", "كام")]       // "how much" inside "complete"
    [InlineData("that is fine", "at")]
    public void A_short_needle_does_not_match_inside_a_longer_word(string text, string needle)
        => Assert.False(PhraseMatch.ContainsAny(text, new[] { needle }));

    [Theory]
    [InlineData("الأسعار كام؟", "اسعار")]       // definite article stripped
    [InlineData("مواعيد تانية", "مواعيد تاني")]  // Arabic suffix absorbed (needle >= 4)
    [InlineData("عايز تنظيفات", "تنظيف")]
    [InlineData("do you take Oman Insurance?", "Oman Insurance")]
    public void A_real_mention_still_matches(string text, string needle)
        => Assert.True(PhraseMatch.ContainsAny(text, new[] { needle }));

    // --- negation: a refusal is never read as agreement ---

    private static readonly string[] Agreements = { "ماشي", "اكيد", "تمام", "ok" };

    [Theory]
    [InlineData("مش ماشي")]
    [InlineData("مش أكيد")]
    [InlineData("مش تمام")]
    [InlineData("لا تمام")]
    [InlineData("not ok")]
    public void A_negated_agreement_is_not_an_agreement(string text)
        => Assert.False(PhraseMatch.ContainsAnyUnnegated(text, Agreements));

    [Theory]
    [InlineData("ماشي")]
    [InlineData("تمام كده")]
    [InlineData("ok")]
    public void A_plain_agreement_still_counts(string text)
        => Assert.True(PhraseMatch.ContainsAnyUnnegated(text, Agreements));
}
