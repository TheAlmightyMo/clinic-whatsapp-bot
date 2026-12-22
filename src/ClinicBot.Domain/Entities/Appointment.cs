using ClinicBot.Domain.Enums;

namespace ClinicBot.Domain.Entities;

/// <summary>DATA_MODEL.md 2.7 — appointments</summary>
public class Appointment
{
    public Guid Id { get; set; }
    public Guid ClinicId { get; set; }
    public Guid PatientId { get; set; }
    public Guid ConversationId { get; set; }
    public Guid ServiceId { get; set; }

    /// <summary>e.g. SL-1042 — unique per clinic.</summary>
    public string BookingNumber { get; set; } = null!;

    /// <summary>UTC.</summary>
    public DateTime StartsAt { get; set; }

    /// <summary>UTC = StartsAt + service duration.</summary>
    public DateTime EndsAt { get; set; }
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Booked;

    /// <summary>Snapshot of the price at booking time.</summary>
    public decimal PriceAmount { get; set; }

    /// <summary>Snapshot of the currency at booking time.</summary>
    public string Currency { get; set; } = null!;
    public string? GoogleEventId { get; set; }
    public CalendarSync CalendarSync { get; set; } = CalendarSync.Pending;
    public string? CalendarError { get; set; }
    public DateTime? ReminderSentAt { get; set; }

    /// <summary>When the post-visit Google review message was sent (null = not yet).</summary>
    public DateTime? ReviewRequestedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
