namespace ClinicBot.Domain.Entities;

/// <summary>DATA_MODEL.md 2.2 — working_hours</summary>
public class WorkingHour
{
    public Guid Id { get; set; }
    public Guid ClinicId { get; set; }

    /// <summary>Matches .NET DayOfWeek: 0 = Sunday ... 5 = Friday, 6 = Saturday.</summary>
    public short DayOfWeek { get; set; }
    public bool IsClosed { get; set; }
    public TimeOnly? OpensAt { get; set; }
    public TimeOnly? ClosesAt { get; set; }
}
