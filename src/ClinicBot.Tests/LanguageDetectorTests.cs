using ClinicBot.Domain.Conversation;
using Xunit;

namespace ClinicBot.Tests;

public class LanguageDetectorTests
{
    [Theory]
    [InlineData("السلام عليكم", "en", "ar")]        // Arabic -> ar
    [InlineData("Hi, how much is whitening?", "ar", "en")] // Latin -> en (switches)
    [InlineData("Hi عربي", "ar", "ar")]              // mixed -> keep current
    [InlineData("Hi عربي", "en", "en")]              // mixed -> keep current
    [InlineData("250 😀", "ar", "ar")]               // digits/emoji -> keep current
    [InlineData("", "en", "en")]                      // empty -> keep current
    public void Detects_language(string text, string current, string expected)
        => Assert.Equal(expected, LanguageDetector.Detect(text, current));
}
