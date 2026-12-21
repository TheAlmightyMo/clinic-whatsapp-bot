using ClinicBot.Domain.Enums;

namespace ClinicBot.Domain.Entities;

/// <summary>DATA_MODEL.md 2.9 — webhook_events (raw log for idempotency)</summary>
public class WebhookEvent
{
    public Guid Id { get; set; }

    /// <summary>msg:{id} or status:{id}:{status}.</summary>
    public string EventKey { get; set; } = null!;
    public WebhookEventKind Kind { get; set; }
    public DateTime ReceivedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public string? Error { get; set; }

    /// <summary>The full event as JSON, for debugging.</summary>
    public string? Raw { get; set; }
}
