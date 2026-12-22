using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClinicBot.Domain.Enums;

namespace ClinicBot.Domain.Conversation;

/// <summary>
/// The default intent interpreter (CONVERSATION_SPEC.md section 10): applied in
/// order, first match wins. Button/list replies score 1.0, a keyword 0.8, a
/// fuzzy service-name match 0.6; below 0.6 is Unknown. No LLM, so no prompt
/// injection (E14). A service name on its own is checked BEFORE greeting/thanks,
/// so "Hi, do you do whitening?" resolves to the whitening service, not a greeting.
/// </summary>
public sealed class RuleBasedIntentInterpreter : IIntentInterpreter
{
    // Checked before the service-name match (section 10 order, safety first).
    private static readonly (Intent Intent, string[] Keywords)[] BeforeService =
    {
        (Intent.Emergency, new[] { "الم شديد", "وجع شديد", "نزيف", "طوارئ", "ورم", "كسر", "severe pain", "bleeding", "emergency", "swelling", "broken" }),
        (Intent.MedicalQuestion, new[] { "تشخيص", "علاج ايه", "اخد ايه", "اخد مضاد", "ده ايه", "مضاد حيوي", "diagnosis", "what medicine", "is it cancer", "antibiotic" }),
        (Intent.RequestHuman, new[] { "موظف", "حد حقيقي", "اكلم حد", "اكلم حدا", "شكوى", "مسؤول", "human", "agent", "real person", "complaint", "manager" }),
        (Intent.MyAppointment, new[] { "موعدي", "حجزي", "حجزت امتى", "my appointment", "my booking" }),
        (Intent.Prices, new[] { "بكام", "السعر", "اسعار", "كام", "تكلفة", "price", "cost", "how much" }),
        (Intent.Hours, new[] { "مواعيد العمل", "ساعات", "فاتحين", "مقفولين", "hours", "open", "closed", "timing" }),
        (Intent.Location, new[] { "فين", "العنوان", "مكان", "لوكيشن", "where", "address", "location", "directions" }),
        (Intent.BookService, new[] { "احجز", "حجز", "عايز", "ابغى", "محتاج", "book", "appointment", "need", "want" }),
    };

    // Checked after the service-name match.
    private static readonly (Intent Intent, string[] Keywords)[] AfterService =
    {
        (Intent.Greeting, new[] { "السلام عليكم", "اهلا", "مرحبا", "هاي", "صباح الخير", "مساء الخير", "hi", "hello", "hey", "good morning" }),
        (Intent.Thanks, new[] { "شكرا", "مشكور", "تسلم", "thanks", "thank you" }),
    };

    public Task<IntentResult> InterpretAsync(InterpretRequest request, CancellationToken ct = default)
        => Task.FromResult(Interpret(request));

    /// <summary>
    /// Rules-only interpretation, enriched with a plain clock time when the message
    /// carries one. The rules are the fallback whenever the model fails, so they must
    /// parse "12:00" themselves rather than leave the time unknown.
    /// </summary>
    public static IntentResult Interpret(InterpretRequest request)
    {
        var result = InterpretCore(request);
        var time = ExtractTime(request.Text);
        return time is null ? result : result with { RequestedTime = time };
    }

    /// <summary>A plain HH:MM (latin or Arabic-Indic digits), or null. A bare number is
    /// deliberately NOT a time — it is a slot number or part of a phone.</summary>
    private static TimeOnly? ExtractTime(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var latin = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            latin.Append(c is >= '\u0660' and <= '\u0669' ? (char)('0' + (c - '\u0660')) : c);
        }

        var match = Regex.Match(latin.ToString(), @"(?<!\d)(\d{1,2})\s*[:.\u066B]\s*(\d{2})(?!\d)");
        if (!match.Success)
        {
            return null;
        }

        var hour = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var minute = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        return hour is >= 0 and <= 23 && minute is >= 0 and <= 59 ? new TimeOnly(hour, minute) : null;
    }

    private static IntentResult InterpretCore(InterpretRequest request)
    {
        if (!string.IsNullOrEmpty(request.ReplyId))
        {
            var fromReply = FromReplyId(request.ReplyId);
            if (fromReply is not null)
            {
                return fromReply;
            }
        }

        var text = Normalize(request.Text);
        if (text.Length == 0)
        {
            return new IntentResult(Intent.Unknown, 0.0);
        }

        // Whole-token matching throughout (see PhraseMatch): a keyword must appear as a
        // token, never hidden inside a longer word.
        var tokens = PhraseMatch.Tokens(request.Text);

        // "Do you take X insurance?" takes priority — the state machine answers from the list.
        var insurance = MatchInsurance(tokens, request.Insurers ?? Array.Empty<string>());
        if (insurance.IsInsurance)
        {
            return new IntentResult(Intent.Insurance, 0.8, MatchedInsurer: insurance.Insurer);
        }

        var serviceMatch = MatchService(text, request.Services);

        foreach (var (intent, words) in BeforeService)
        {
            var hit = words.FirstOrDefault(k => PhraseMatch.Contains(tokens, k));
            if (hit is null)
            {
                continue;
            }

            // A booking or a price question that also names a service carries that
            // service, so neither half of a two-intent message is dropped (instinct #6).
            return intent is Intent.BookService or Intent.Prices && serviceMatch.Code is not null
                ? new IntentResult(intent, 0.8, serviceMatch.Code, hit)
                : new IntentResult(intent, 0.8, null, hit);
        }

        if (serviceMatch.Code is not null)
        {
            return new IntentResult(Intent.ServiceInquiry, serviceMatch.Confidence, serviceMatch.Code);
        }

        foreach (var (intent, words) in AfterService)
        {
            if (words.Any(k => PhraseMatch.Contains(tokens, k)))
            {
                return new IntentResult(intent, 0.8);
            }
        }

        // A bare phone number the patient typed (e.g. when asked at confirmation) is
        // carried through even without the LLM, so phone capture works in both modes.
        return new IntentResult(Intent.Unknown, 0.0, ProvidedPhone: ExtractPhone(request.Text));
    }

    /// <summary>Returns a 9–15 digit run as a phone (latin + Arabic-Indic digits), else null.
    /// Short numbers like a time ("5") or "17:00" never qualify.</summary>
    private static string? ExtractPhone(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var sb = new StringBuilder();
        foreach (var c in text)
        {
            if (c is >= '0' and <= '9')
            {
                sb.Append(c);
            }
            else if (c is >= '\u0660' and <= '\u0669')
            {
                sb.Append((char)('0' + (c - '\u0660')));
            }
        }

        return sb.Length is >= 9 and <= 15 ? sb.ToString() : null;
    }

    private static IntentResult? FromReplyId(string replyId) => replyId switch
    {
        _ when replyId.StartsWith("svc:", StringComparison.Ordinal)
            => new IntentResult(Intent.ServiceInquiry, 1.0, replyId["svc:".Length..]),
        "ask:prices" => new IntentResult(Intent.Prices, 1.0),
        "ask:my_appointment" => new IntentResult(Intent.MyAppointment, 1.0),
        "book:new" => new IntentResult(Intent.BookService, 1.0),
        "book:team" => new IntentResult(Intent.RequestHuman, 1.0),
        _ => null, // flow buttons (book:now, slot:*, book:confirm ...) are routed by the state machine
    };

    // Normalised: تأمين -> تامين, plus English words.
    private static readonly string[] InsuranceKeywords = { "تامين", "التامين", "insurance", "insure", "covered", "coverage" };

    // Common insurers, so we can recognise one the clinic does NOT accept (and hand off).
    private static readonly string[] KnownInsurers =
    {
        "Daman", "AXA", "Bupa", "Cigna", "MetLife", "Sukoon", "NextCare", "Neuron", "Allianz", "Aetna",
        "Oman Insurance", "Orient", "Watania", "Salama", "GIG", "Thiqa", "Takaful", "Adnic", "Nextcare",
    };

    private static (bool IsInsurance, string? Insurer) MatchInsurance(string[] tokens, IReadOnlyList<string> accepted)
    {
        // The clinic's own list first (so the matched name compares against it), then the
        // wider set, de-duplicated by normalized form ("NextCare" / "Nextcare"). A
        // multi-word insurer needs all of its tokens, so a token it shares with another
        // name ("Insurance") can never resolve it on its own.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var insurer in accepted.Concat(KnownInsurers))
        {
            var normInsurer = Normalize(insurer);
            if (normInsurer.Length == 0 || !seen.Add(normInsurer))
            {
                continue;
            }

            if (PhraseMatch.Contains(tokens, insurer))
            {
                return (true, insurer);
            }
        }

        var hasKeyword = InsuranceKeywords.Any(k => PhraseMatch.Contains(tokens, k));
        return (hasKeyword, null);
    }

    /// <summary>
    /// The code of a service whose name actually appears in the text, as a whole word
    /// and with no fuzzy matching. This is the strict "explicitly named" test the state
    /// machine applies before it will replace a service already in the booking draft:
    /// a model inference must never be able to swap the service (and so the price and
    /// the treatment) behind the patient's back.
    /// </summary>
    public static string? MentionedServiceCode(string? text, IReadOnlyList<ServiceKeyword> services)
    {
        var norm = Normalize(text);
        if (norm.Length == 0)
        {
            return null;
        }

        var tokens = PhraseMatch.Tokens(norm);
        var distinctive = DistinctiveWords(services);
        foreach (var service in services)
        {
            if (distinctive[service.Code].Any(w => PhraseMatch.Contains(tokens, w)))
            {
                return service.Code;
            }
        }

        return null;
    }

    /// <summary>
    /// Per service, the name words that belong to exactly ONE service. A word shared by
    /// several names — "الأسنان" in both "تنظيف الأسنان" and "تبييض الأسنان" — identifies
    /// none of them, so it is excluded from BOTH the exact and the fuzzy pass: a typo of
    /// a shared word ("الأسعار" against "الأسنان") must not resolve a service either.
    /// </summary>
    private static Dictionary<string, List<string>> DistinctiveWords(IReadOnlyList<ServiceKeyword> services)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var service in services)
        {
            foreach (var word in NameWords(service).Distinct(StringComparer.Ordinal))
            {
                counts[word] = counts.TryGetValue(word, out var seen) ? seen + 1 : 1;
            }
        }

        return services.ToDictionary(
            s => s.Code,
            s => NameWords(s).Where(w => counts[w] == 1).Distinct(StringComparer.Ordinal).ToList(),
            StringComparer.Ordinal);
    }

    private static (string? Code, double Confidence) MatchService(string normText, IReadOnlyList<ServiceKeyword> services)
    {
        var words = normText.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        // The exact pass uses only words distinctive to one service, so a name word two
        // services share ("الأسنان") cannot resolve to whichever happens to be first.
        var distinctive = MentionedServiceCode(normText, services);
        if (distinctive is not null)
        {
            return (distinctive, 1.0);
        }

        // The fuzzy pass is restricted to distinctive words for the same reason.
        var byService = DistinctiveWords(services);
        foreach (var service in services)
        {
            if (byService[service.Code].Any(part => words.Any(w => w.Length >= 4 && Levenshtein(w, part) <= 2)))
            {
                return (service.Code, 0.6);
            }
        }

        return (null, 0.0);
    }

    private static IEnumerable<string> NameWords(ServiceKeyword service)
        => Normalize(service.NameAr).Split(' ')
            .Concat(Normalize(service.NameEn).Split(' '))
            .Where(w => w.Length >= 4);

    private static string Normalize(string? text) => PhraseMatch.Normalize(text);

    private static int Levenshtein(string a, string b)
    {
        if (a == b) return 0;
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;

        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }

            (prev, curr) = (curr, prev);
        }

        return prev[b.Length];
    }
}
