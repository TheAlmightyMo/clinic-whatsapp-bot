using ClinicBot.Domain.Enums;

namespace ClinicBot.Domain.Conversation;

/// <summary>An active service the interpreter can match a name against. Price and
/// duration are optional context for the LLM extractor (the rules ignore them).</summary>
public sealed record ServiceKeyword(
    string Code,
    string NameAr,
    string NameEn,
    decimal Price = 0,
    int DurationMinutes = 0);

public sealed record InterpretRequest(
    string Text,
    string? ReplyId,
    string Language,
    ConversationState State,
    IReadOnlyList<ServiceKeyword> Services,
    IReadOnlyList<string>? Insurers = null,
    // --- optional context, used only by the LLM extractor ---
    IReadOnlyList<string>? RecentMessages = null, // last few turns, oldest first: "patient: ..." / "bot: ..."
    string? ClinicName = null,
    string? HoursSummary = null,
    string? Timezone = null,
    DateOnly Today = default);

public sealed record IntentResult(
    Intent Intent,
    double Confidence,
    string? ServiceCode = null,
    string? MatchedKeyword = null,
    string? MatchedInsurer = null,
    // --- proposed booking details (from free text via the LLM); validated downstream ---
    DateOnly? RequestedDate = null,
    TimeOnly? RequestedTime = null,
    string? ProvidedName = null,
    string? ProvidedPhone = null);

/// <summary>
/// CONVERSATION_SPEC.md section 10. The default implementation is rule-based; the
/// "claude" implementation (<see cref="LlmIntentInterpreter"/>) runs the rules first
/// and calls an LLM only when the rules are not confident. Either way the state
/// machine is untouched — one layer swaps.
/// </summary>
public interface IIntentInterpreter
{
    Task<IntentResult> InterpretAsync(InterpretRequest request, CancellationToken ct = default);
}
