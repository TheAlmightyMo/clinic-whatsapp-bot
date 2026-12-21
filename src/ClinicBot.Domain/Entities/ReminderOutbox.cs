namespace ClinicBot.Domain.Entities;

/// <summary>DATA_MODEL.md 2.8 — reminder_outbox</summary>
public class ReminderOutbox
{
    public Guid Id { get; set; }

    /// <summary>One reminder per appointment (unique).</summary>
    public Guid AppointmentId { get; set; }
    public DateTime DueAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
