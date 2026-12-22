using System.Text;
using System.Text.RegularExpressions;

namespace ClinicBot.Domain.Conversation;

/// <summary>
/// Whole-token phrase matching, shared by every rule-based matcher.
///
/// Substring matching mis-resolves silently, and always in the same way: a token
/// shared with — or merely hidden inside — another word decides the outcome. "ست"
/// (six) hides in "مستني", "فين" in "شايفين", "كام" in "كامل", "at" in "that", and a
/// service word shared by two names ("الأسنان") names neither. So a phrase matches
/// here only when all of its tokens occur contiguously as whole tokens.
///
/// Two refinements keep that strictness usable:
/// - tokens are compared with the Arabic definite article stripped, so "الأسعار"
///   still matches the keyword "اسعار";
/// - a match immediately preceded by a negator does not count, so "مش ماشي" and
///   "مش أكيد" are never read as agreement.
/// </summary>
public static class PhraseMatch
{
    /// <summary>Lower-cases, folds Arabic letter variants, drops diacritics, and turns
    /// everything that is not a letter or digit into a separator.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length);
        foreach (var raw in text.ToLowerInvariant())
        {
            var c = raw switch
            {
                '\u0623' or '\u0625' or '\u0622' or '\u0671' => '\u0627', // أ إ آ ٱ -> ا
                '\u0649' => '\u064A', // ى -> ي
                '\u0629' => '\u0647', // ة -> ه
                _ => raw,
            };

            if (c is >= '\u064B' and <= '\u0652')
            {
                continue; // Arabic diacritics (tashkeel)
            }

            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }

        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    public static string[] Tokens(string? text)
        => Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The index of the phrase's first token in <paramref name="tokens"/>, or -1.</summary>
    public static int IndexOf(IReadOnlyList<string> tokens, string phrase)
    {
        var needle = Tokens(phrase);
        if (needle.Length == 0 || needle.Length > tokens.Count)
        {
            return -1;
        }

        for (var i = 0; i + needle.Length <= tokens.Count; i++)
        {
            var matched = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (!TokenMatches(tokens[i + j], needle[j]))
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                return i;
            }
        }

        return -1;
    }

    public static bool Contains(IReadOnlyList<string> tokens, string phrase)
        => IndexOf(tokens, phrase) >= 0;

    public static bool ContainsAny(IReadOnlyList<string> tokens, IEnumerable<string> phrases)
        => phrases.Any(p => Contains(tokens, p));

    public static bool ContainsAny(string? text, IEnumerable<string> phrases)
        => ContainsAny(Tokens(text), phrases);

    /// <summary>
    /// Like <see cref="ContainsAny(IReadOnlyList{string}, IEnumerable{string})"/>, but a
    /// match directly preceded by a negator is ignored — so a refusal is never read as
    /// agreement.
    /// </summary>
    public static bool ContainsAnyUnnegated(string? text, IEnumerable<string> phrases)
    {
        var tokens = Tokens(text);
        foreach (var phrase in phrases)
        {
            var at = IndexOf(tokens, phrase);
            if (at < 0)
            {
                continue;
            }

            if (at > 0 && Negators.Contains(StripArticle(tokens[at - 1])))
            {
                continue; // "مش ماشي" / "not ok"
            }

            return true;
        }

        return false;
    }

    private static readonly HashSet<string> Negators = new(StringComparer.Ordinal)
    {
        "مش", "مو", "مب", "لا", "لأ", "not", "no", "never", "dont", "don", "cant", "cannot",
    };

    /// <summary>
    /// Whether a token from the text matches a token of the phrase. Equality (with the
    /// definite article stripped) always counts. A needle of four characters or more may
    /// also match as a prefix, which absorbs Arabic suffixes ("تاني" in "تانية",
    /// "تنظيف" in "تنظيفات"). Short needles stay strict — that is precisely where the
    /// substring bug lived ("ست" in "مستني", "فين" in "شايفين", "كام" in "كامل").
    /// </summary>
    private static bool TokenMatches(string textToken, string needleToken)
    {
        var text = StripArticle(textToken);
        var needle = StripArticle(needleToken);
        if (string.Equals(text, needle, StringComparison.Ordinal))
        {
            return true;
        }

        if (needle.Length < 4)
        {
            return false; // short needles stay strict — that is where the bug lived
        }

        // A suffix on the word ("تاني" in "تانية", "تنظيف" in "تنظيفات").
        if (text.StartsWith(needle, StringComparison.Ordinal))
        {
            return true;
        }

        // A verb prefix before it ("كنسل" in "تكنسل", "الغاء" in "بالغاء"). Only this
        // known set, so an unrelated word ending in the needle — "اهتمام" against
        // "تمام" — is not swept in (instinct #12).
        foreach (var prefix in VerbPrefixes)
        {
            if (text.Length == needle.Length + prefix.Length
                && text.StartsWith(prefix, StringComparison.Ordinal)
                && text.EndsWith(needle, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static readonly string[] VerbPrefixes =
        { "ت", "ي", "ن", "ب", "س", "ح", "بت", "بن", "بي", "هت", "هن", "هي", "وت", "ون", "وي", "لت", "لي" };

    // "الأسعار" -> "اسعار". Only for tokens long enough that the article is not the word.
    private static string StripArticle(string word)
        => word.Length > 3 && word.StartsWith("ال", StringComparison.Ordinal) ? word[2..] : word;
}
