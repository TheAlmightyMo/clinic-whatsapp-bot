namespace ClinicBot.Domain.Conversation;

/// <summary>
/// Picks the reply language from a message (CONVERSATION_SPEC.md section 2): any
/// Arabic character -> ar; Latin only -> en; mixed, or digits/emoji only -> keep
/// the conversation's current language.
/// </summary>
public static class LanguageDetector
{
    public const string Arabic = "ar";
    public const string English = "en";

    public static string Detect(string? text, string currentLanguage)
    {
        if (string.IsNullOrEmpty(text))
        {
            return currentLanguage;
        }

        var hasArabic = false;
        var hasLatin = false;
        foreach (var c in text)
        {
            if (c is >= '\u0600' and <= '\u06FF')
            {
                hasArabic = true;
            }
            else if (c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z'))
            {
                hasLatin = true;
            }
        }

        if (hasArabic && hasLatin)
        {
            return currentLanguage; // mixed -> keep current
        }

        if (hasArabic)
        {
            return Arabic;
        }

        if (hasLatin)
        {
            return English;
        }

        return currentLanguage; // digits / emoji only
    }
}
