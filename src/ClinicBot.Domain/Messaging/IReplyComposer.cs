using System.Text;
using ClinicBot.Domain.Conversation;

namespace ClinicBot.Domain.Messaging;

/// <summary>
/// Writes the patient-facing sentence from the facts the state machine produced.
/// Returning null means "use the BotMessages text" — every caller must treat the
/// fallback as the normal outcome, not an error path.
/// </summary>
public interface IReplyComposer
{
    Task<string?> ComposeAsync(ReplyFacts facts, string fallback, string language, CancellationToken ct = default);
}

/// <summary>The default: never compose, always use BotMessages. Used when no model is
/// configured, so the bot behaves exactly as the specified wording.</summary>
public sealed class NullReplyComposer : IReplyComposer
{
    public Task<string?> ComposeAsync(ReplyFacts facts, string fallback, string language, CancellationToken ct = default)
        => Task.FromResult<string?>(null);
}

/// <summary>
/// Composes with an <see cref="ILlmClient"/>, then validates the result against the
/// facts (<see cref="ReplyValidator"/>). The model only chooses wording: the service,
/// the price, the slot and the next step all come from the state machine, and a reply
/// that states anything else is discarded in favour of BotMessages.
/// </summary>
public sealed class LlmReplyComposer : IReplyComposer
{
    private readonly ILlmClient _llm;

    public LlmReplyComposer(ILlmClient llm) => _llm = llm;

    public async Task<string?> ComposeAsync(ReplyFacts facts, string fallback, string language, CancellationToken ct = default)
    {
        var text = await _llm.CompleteAsync(BuildSystem(facts, language), fallback, ct);
        var cleaned = Clean(text);
        return ReplyValidator.IsFaithful(cleaned, facts, fallback) ? cleaned : null;
    }

    private static string BuildSystem(ReplyFacts facts, string language)
    {
        var sb = new StringBuilder();
        sb.Append("You write ONE short WhatsApp message for a dental clinic, ");
        sb.Append(language == "en" ? "in English." : "in simple Egyptian Arabic.");
        sb.Append(" Rephrase the approved message you are given so it reads naturally.\n\n");

        sb.Append("You may use ONLY these facts. Do not add, change or invent any service, ");
        sb.Append("price, duration, time, date or number that is not listed:\n");
        sb.Append("- purpose: ").Append(facts.Kind).Append('\n');
        Add(sb, "service", facts.ServiceName);
        Add(sb, "price", facts.Price?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        Add(sb, "currency", facts.Currency);
        Add(sb, "duration (minutes)", facts.DurationMinutes?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Add(sb, "appointment", facts.SlotLabel);
        Add(sb, "patient name", facts.PatientName);
        Add(sb, "address", facts.Address);
        Add(sb, "booking number", facts.BookingNumber);
        Add(sb, "still missing", facts.MissingField);

        if (facts.SlotLabels is { Count: > 0 })
        {
            sb.Append("- times on offer (keep them numbered, in this order):\n");
            for (var i = 0; i < facts.SlotLabels.Count; i++)
            {
                sb.Append("    ").Append(i + 1).Append(") ").Append(facts.SlotLabels[i]).Append('\n');
            }
        }

        if (!string.IsNullOrWhiteSpace(facts.BookingRange))
        {
            sb.Append("- END the message with this line, copied EXACTLY as written:\n    ")
              .Append(facts.BookingRange).Append('\n');
        }

        sb.Append('\n');
        sb.Append("Rules: keep every number exactly as written above. Never mention another ");
        sb.Append("treatment. Never promise a time that is not listed. No greeting unless the ");
        sb.Append("approved message has one. No emoji beyond what it uses. No placeholders. ");
        sb.Append("Reply with the message text only — no quotes, no explanation.");
        return sb.ToString();
    }

    private static void Add(StringBuilder sb, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            sb.Append("- ").Append(label).Append(": ").Append(value).Append('\n');
        }
    }

    // Models like to wrap a sentence in quotes or add a prefix line.
    private static string? Clean(string? text)
    {
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t))
        {
            return null;
        }

        if (t.Length > 1 && ((t[0] == '"' && t[^1] == '"') || (t[0] == '\'' && t[^1] == '\'')))
        {
            t = t[1..^1].Trim();
        }

        return t.Length == 0 ? null : t;
    }
}
