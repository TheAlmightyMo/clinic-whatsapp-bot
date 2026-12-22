namespace ClinicBot.Domain.Calendar;

/// <summary>The event to create in the clinic calendar for a confirmed booking (ARCHITECTURE.md section 6).</summary>
public sealed record CalendarEvent(
    string BookingNumber,
    string Summary,
    string Description,
    DateTime StartUtc,
    DateTime EndUtc,
    string TimeZone,
    string? Location);

/// <summary>Outcome of a calendar sync: the Google event id on success, or the reason it failed.</summary>
public sealed record CalendarSyncResult(bool Success, string? EventId, string? Error)
{
    public static CalendarSyncResult Synced(string eventId) => new(true, eventId, null);

    public static CalendarSyncResult Failed(string error) => new(false, null, error);
}

/// <summary>
/// Creates a booking's event in the clinic's Google Calendar (SRS US-03). The real
/// implementation calls Google; a stub stands in when no credentials are configured,
/// so the pipeline runs and is testable without them (CONSTITUTION art. 1 — the seam
/// stays an interface).
/// </summary>
public interface ICalendarService
{
    Task<CalendarSyncResult> CreateEventAsync(CalendarEvent calendarEvent, CancellationToken ct = default);

    /// <summary>A light, cached reachability check for /health (ARCHITECTURE.md section 9).</summary>
    Task<bool> IsHealthyAsync(CancellationToken ct = default);
}
