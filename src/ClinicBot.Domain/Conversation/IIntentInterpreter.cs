using ClinicBot.Domain.Enums;

namespace ClinicBot.Domain.Conversation;

/// <summary>An active service the interpreter can match a name against.</summary>
public sealed record ServiceKeyword(string Code, string NameAr, string NameEn);

public sealed record InterpretRequest(
    string Text,
    string? ReplyId,
    string Language,
    ConversationState State,
    IReadOnlyList<ServiceKeyword> Services,
    IReadOnlyList<string>? Insurers = null);

public sealed record IntentResult(
    Intent Intent,
    double Confidence,
    string? ServiceCode = null,
    string? MatchedKeyword = null,
    string? MatchedInsurer = null);

/// <summary>
/// CONVERSATION_SPEC.md section 10. The default implementation is rule-based; a
/// "claude" implementation is out of scope (SRS O8) but the seam exists so the
/// brain can be swapped without touching the state machine.
/// </summary>
public interface IIntentInterpreter
{
    Task<IntentResult> InterpretAsync(InterpretRequest request, CancellationToken ct = default);
}
