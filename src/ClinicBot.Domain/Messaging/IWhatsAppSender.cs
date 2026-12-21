namespace ClinicBot.Domain.Messaging;

public sealed record SendResult(bool Success, string? WaMessageId, string? ErrorCode);

/// <summary>
/// The single place every outbound message leaves through (CONSTITUTION art. 3).
/// The real Graph-API implementation is built in Session 3; until then a stub
/// stands in. The recipient is addressed by user_id (and wa_id when Meta sent one).
/// </summary>
public interface IWhatsAppSender
{
    Task<SendResult> SendAsync(
        string recipientUserId,
        string? recipientWaId,
        OutboundMessage message,
        CancellationToken ct = default);
}
