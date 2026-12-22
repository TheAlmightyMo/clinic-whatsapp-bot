using System.Globalization;
using System.Text;
using System.Text.Json;
using ClinicBot.Domain.Enums;

namespace ClinicBot.Domain.Conversation;

/// <summary>
/// The "claude" interpreter (ARCHITECTURE.md Bot:Interpreter = claude). It runs the
/// rule-based matcher first for common phrasings, and calls the LLM only when the
/// rules are not confident, so cost per message stays low (CONVERSATION_SPEC E-notes,
/// instinct #8). The LLM is an EXTRACTOR ONLY: it returns structured JSON
/// (<see cref="BookingExtraction"/>) that this class maps onto an
/// <see cref="IntentResult"/>; it never writes a reply (BotMessages owns all text)
/// and never decides availability (the state machine + SlotService do). Any failure
/// falls back to the rules result, so the bot degrades to the menu rather than
/// breaking. A flow button is always honoured by the rules and never reaches the LLM,
/// which keeps prompt injection (E14) out of the booking controls.
/// </summary>
public sealed class LlmIntentInterpreter : IIntentInterpreter
{
    private readonly ILlmClient _llm;

    public LlmIntentInterpreter(ILlmClient llm) => _llm = llm;

    public async Task<IntentResult> InterpretAsync(InterpretRequest request, CancellationToken ct = default)
    {
        var rules = RuleBasedIntentInterpreter.Interpret(request);

        // A tapped button, or a confident non-booking match the rules already handle:
        // trust the rules, skip the model.
        if (!ShouldAskModel(request, rules))
        {
            return rules;
        }

        var text = await _llm.CompleteAsync(BuildSystem(request), BuildUser(request), ct);
        var extraction = Parse(text);
        if (extraction is null)
        {
            return rules; // model failed or gave nothing usable -> rules
        }

        return Map(extraction, request, rules);
    }

    // Call the model only for free text (never a button) that the rules can't fully
    // handle: an unknown message, or a booking that carries a date/time the rules
    // cannot parse.
    private static bool ShouldAskModel(InterpretRequest request, IntentResult rules)
    {
        if (!string.IsNullOrEmpty(request.ReplyId))
        {
            return false;
        }

        if (rules.Intent == Intent.Unknown)
        {
            return true;
        }

        return rules.Intent == Intent.BookService && HasSchedulingHint(request.Text);
    }

    private static readonly string[] TimeHintsEn =
        { "today", "tomorrow", "morning", "afternoon", "evening", "am", "pm", "o'clock", "oclock", "next", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday", "at " };

    private static readonly string[] TimeHintsAr =
        { "النهارده", "النهاردة", "بكره", "بكرة", "الصبح", "الظهر", "بعد الضهر", "بالليل", "مساء", "ساعة", "الساعه", "الساعة", "يوم", "الاسبوع" };

    private static bool HasSchedulingHint(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (text.Any(char.IsDigit) || text.Any(c => c is >= '\u0660' and <= '\u0669')) // latin or arabic-indic digits
        {
            return true;
        }

        var lower = text.ToLowerInvariant();
        return Array.Exists(TimeHintsEn, lower.Contains) || Array.Exists(TimeHintsAr, text.Contains);
    }

    private string BuildSystem(InterpretRequest r)
    {
        var sb = new StringBuilder();
        sb.Append("You read ONE WhatsApp message to a dental clinic and extract structured data. ");
        sb.Append("You never write a reply and you never decide whether a time is free. ");
        sb.Append("Reply with ONLY a compact JSON object, no prose, no code fences.\n\n");

        sb.Append("Clinic: ").Append(r.ClinicName ?? "the clinic").Append('\n');
        if (!string.IsNullOrEmpty(r.HoursSummary))
        {
            sb.Append("Working hours: ").Append(r.HoursSummary).Append('\n');
        }

        sb.Append("Today is ").Append(r.Today.ToString("yyyy-MM-dd (dddd)", CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(r.Timezone))
        {
            sb.Append(" in ").Append(r.Timezone);
        }

        sb.Append(".\nServices (use the exact code):\n");
        foreach (var s in r.Services)
        {
            sb.Append("- ").Append(s.Code).Append(": ").Append(s.NameEn).Append(" / ").Append(s.NameAr);
            if (s.DurationMinutes > 0)
            {
                sb.Append(" (").Append(s.DurationMinutes).Append(" min)");
            }

            sb.Append('\n');
        }

        sb.Append('\n');
        sb.Append("JSON fields:\n");
        sb.Append("  intent: one of book, prices, hours, location, my_appointment, insurance, human, emergency, medical, cancel, greeting, thanks, other\n");
        sb.Append("  service: the matching service code from the list above, or null\n");
        sb.Append("  date: the requested calendar date as yyyy-MM-dd (resolve 'tomorrow' etc. against today), or null\n");
        sb.Append("  time: the requested start time as HH:mm 24-hour, or null\n");
        sb.Append("  name: a name the patient states for themselves, or null\n");
        sb.Append("  phone: a phone number the patient states, digits only, or null\n");
        sb.Append("  confidence: 0.0-1.0, how sure you are of the intent\n\n");
        sb.Append("Rules: return ONLY the fields this message actually mentions and set every other field to null. ");
        sb.Append("If the message gives just a time, service MUST be null — do not infer or carry over a service. ");
        sb.Append("Never guess a service that is not in the list. Never output a time the patient did not ask for. ");
        sb.Append("A refusal ('no', 'forget it') is intent cancel, never book. Output JSON only.");
        return sb.ToString();
    }

    private static string BuildUser(InterpretRequest r)
    {
        var sb = new StringBuilder();
        if (r.RecentMessages is { Count: > 0 })
        {
            sb.Append("Recent conversation:\n");
            foreach (var line in r.RecentMessages)
            {
                sb.Append(line).Append('\n');
            }

            sb.Append('\n');
        }

        sb.Append("New message from patient:\n").Append(r.Text);
        return sb.ToString();
    }

    private static BookingExtraction? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var json = ExtractJsonObject(text);
        if (json is null)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return new BookingExtraction(
                Intent: Str(root, "intent") ?? "other",
                Service: Str(root, "service"),
                Date: Str(root, "date"),
                Time: Str(root, "time"),
                Name: Str(root, "name"),
                Phone: Str(root, "phone"),
                Confidence: Num(root, "confidence"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Tolerate a model that wraps JSON in prose or ``` fences.
    private static string? ExtractJsonObject(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : null;
    }

    private IntentResult Map(BookingExtraction e, InterpretRequest request, IntentResult rules)
    {
        var serviceCode = ResolveService(e.Service, request.Services);
        var date = ParseDate(e.Date);
        var time = ParseTime(e.Time);
        var name = Clean(e.Name);
        var phone = CleanPhone(e.Phone);

        var intent = e.Intent?.ToLowerInvariant() switch
        {
            "book" => Intent.BookService,
            "prices" => Intent.Prices,
            "hours" => Intent.Hours,
            "location" => Intent.Location,
            "my_appointment" => Intent.MyAppointment,
            "insurance" => Intent.Insurance,
            "human" => Intent.RequestHuman,
            "emergency" => Intent.Emergency,
            "medical" => Intent.MedicalQuestion,
            "greeting" => Intent.Greeting,
            "thanks" => Intent.Thanks,
            _ => Intent.Unknown, // "cancel" and "other": cancel is caught by words in the state machine
        };

        // Low confidence with a plausible service -> let the state machine name it and
        // ask ("did you mean X?"), instead of guessing (instinct #5). We signal this as
        // Unknown carrying a service code, which the rules never produce.
        if (e.Confidence < 0.5)
        {
            return serviceCode is not null
                ? new IntentResult(Intent.Unknown, e.Confidence, ServiceCode: serviceCode)
                : rules.Intent != Intent.Unknown ? rules : new IntentResult(Intent.Unknown, 0.0);
        }

        return new IntentResult(
            intent, e.Confidence, serviceCode,
            RequestedDate: date, RequestedTime: time, ProvidedName: name, ProvidedPhone: phone);
    }

    private static string? ResolveService(string? value, IReadOnlyList<ServiceKeyword> services)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var v = value.Trim();
        var byCode = services.FirstOrDefault(s => string.Equals(s.Code, v, StringComparison.OrdinalIgnoreCase));
        if (byCode is not null)
        {
            return byCode.Code;
        }

        var byName = services.FirstOrDefault(s =>
            v.Contains(s.NameEn, StringComparison.OrdinalIgnoreCase) || v.Contains(s.NameAr, StringComparison.Ordinal)
            || s.NameEn.Contains(v, StringComparison.OrdinalIgnoreCase));
        return byName?.Code;
    }

    private static DateOnly? ParseDate(string? value)
        => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;

    private static TimeOnly? ParseTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        foreach (var fmt in new[] { "HH:mm", "H:mm", "HH\\:mm", "H" })
        {
            if (TimeOnly.TryParseExact(value, fmt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
            {
                return t;
            }
        }

        return TimeOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var any) ? any : null;
    }

    private static string? Clean(string? value)
    {
        var v = value?.Trim();
        return string.IsNullOrEmpty(v) || v.Length > 60 ? null : v;
    }

    private static string? CleanPhone(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var digits = new string(value.Where(char.IsDigit).ToArray());
        return digits.Length is >= 7 and <= 15 ? digits : null;
    }

    private static string? Str(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? (string.IsNullOrWhiteSpace(v.GetString()) ? null : v.GetString())
            : null;

    private static double Num(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)
            ? d : 0.0;
}
