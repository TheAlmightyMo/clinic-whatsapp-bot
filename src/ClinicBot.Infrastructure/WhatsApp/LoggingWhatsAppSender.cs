using ClinicBot.Domain.Messaging;
using Microsoft.Extensions.Logging;

namespace ClinicBot.Infrastructure.WhatsApp;

/// <summary>
/// Placeholder sender until Session 3 builds the real Graph-API WhatsAppSender.
/// It does NOT call Meta; it logs (number masked, CONSTITUTION art. 10) and returns
/// success with a synthetic id, so the pipeline (state machine -> outbound storage
/// -> conversation_events) runs and can be tested. Nothing reaches a real phone.
/// </summary>
public sealed class LoggingWhatsAppSender : IWhatsAppSender
{
    private readonly ILogger<LoggingWhatsAppSender> _logger;

    public LoggingWhatsAppSender(ILogger<LoggingWhatsAppSender> logger) => _logger = logger;

    public Task<SendResult> SendAsync(
        string recipientUserId, string? recipientWaId, OutboundMessage message, CancellationToken ct = default)
    {
        _logger.LogInformation("[stub send] {Type} to {Recipient}", message.GetType().Name, Mask(recipientUserId));
        return Task.FromResult(new SendResult(true, "stub." + Guid.NewGuid().ToString("N"), null));
    }

    private static string Mask(string id) => id.Length <= 3 ? "***" : "***" + id[^3..];
}
