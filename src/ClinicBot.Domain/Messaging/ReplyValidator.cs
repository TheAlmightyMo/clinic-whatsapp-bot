using System.Text;
using System.Text.RegularExpressions;
using ClinicBot.Domain.Conversation;

namespace ClinicBot.Domain.Messaging;

/// <summary>
/// Checks a composed reply against the facts it was given. A model writing the wording
/// must not be able to state a service, a price, a time or a booking number that the
/// state machine did not provide, so anything unfaithful is discarded and the
/// BotMessages text is sent instead.
///
/// The numeric rule is deliberately blunt: every number in the composed text must also
/// appear in the facts or in the approved fallback. An invented price (400 instead of
/// 250) or an invented time (9:00 instead of 12:00) is therefore impossible to send,
/// without needing to understand the sentence.
/// </summary>
public static class ReplyValidator
{
    public const int MaxLength = 700;

    public static bool IsFaithful(string? composed, ReplyFacts facts, string fallback)
    {
        if (string.IsNullOrWhiteSpace(composed) || composed.Length > MaxLength)
        {
            return false;
        }

        // A leaked placeholder would reach the patient as "{name}".
        if (composed.Contains('{', StringComparison.Ordinal) || composed.Contains('}', StringComparison.Ordinal))
        {
            return false;
        }

        // Another service's name means it is describing the wrong treatment.
        if (facts.OtherServiceNames is { Count: > 0 } others)
        {
            var tokens = PhraseMatch.Tokens(composed);
            foreach (var other in others)
            {
                if (!string.IsNullOrWhiteSpace(other)
                    && !string.Equals(other, facts.ServiceName, StringComparison.Ordinal)
                    && PhraseMatch.Contains(tokens, other))
                {
                    return false;
                }
            }
        }

        // A composed reply must not flip AM/PM on a time it was given. The labels are
        // correct at source; this stops the wording from turning noon into midnight.
        if (!MeridiemAgrees(composed, facts))
        {
            return false;
        }

        // Every number must come from the facts or the approved fallback.
        var allowed = AllowedNumbers(facts, fallback);
        return Numbers(composed).All(allowed.Contains);
    }

    private static readonly string[] ArabicMeridiems = { "صباح", "مساء" };

    private static bool MeridiemAgrees(string composed, ReplyFacts facts)
    {
        var labels = new List<string>();
        if (!string.IsNullOrEmpty(facts.SlotLabel))
        {
            labels.Add(facts.SlotLabel);
        }

        if (facts.SlotLabels is { Count: > 0 })
        {
            labels.AddRange(facts.SlotLabels);
        }

        if (labels.Count == 0)
        {
            return true; // no time was provided, so nothing to contradict
        }

        foreach (var meridiem in ArabicMeridiems)
        {
            var inFacts = labels.Any(l => l.Contains(meridiem, StringComparison.Ordinal));
            if (!inFacts && composed.Contains(meridiem, StringComparison.Ordinal))
            {
                return false; // states a half of the day none of the slots is in
            }
        }

        var tokens = PhraseMatch.Tokens(composed);
        foreach (var meridiem in new[] { "am", "pm" })
        {
            var inFacts = labels.Any(l => PhraseMatch.Contains(PhraseMatch.Tokens(l), meridiem));
            if (!inFacts && PhraseMatch.Contains(tokens, meridiem))
            {
                return false;
            }
        }

        return true;
    }

    private static HashSet<string> AllowedNumbers(ReplyFacts facts, string fallback)
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal);

        void Allow(string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                foreach (var number in Numbers(value))
                {
                    allowed.Add(number);
                }
            }
        }

        Allow(fallback); // already-approved wording, so its numbers are sanctioned
        Allow(facts.SlotLabel);
        Allow(facts.Address);
        Allow(facts.BookingNumber);
        Allow(facts.ServiceName);
        Allow(facts.Price?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        Allow(facts.DurationMinutes?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Allow(facts.BookingRange);

        if (facts.SlotLabels is { Count: > 0 })
        {
            foreach (var label in facts.SlotLabels)
            {
                Allow(label);
            }

            // The offer is numbered 1..n in the body.
            for (var i = 1; i <= facts.SlotLabels.Count; i++)
            {
                allowed.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return allowed;
    }

    /// <summary>Digit groups, with Arabic-Indic digits folded to latin and leading zeros
    /// dropped, so "٠٩:٠٠" and "9:00" compare equal.</summary>
    private static IEnumerable<string> Numbers(string text)
    {
        var latin = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            latin.Append(c is >= '\u0660' and <= '\u0669' ? (char)('0' + (c - '\u0660')) : c);
        }

        foreach (Match match in Regex.Matches(latin.ToString(), @"\d+"))
        {
            var trimmed = match.Value.TrimStart('0');
            yield return trimmed.Length == 0 ? "0" : trimmed;
        }
    }
}
