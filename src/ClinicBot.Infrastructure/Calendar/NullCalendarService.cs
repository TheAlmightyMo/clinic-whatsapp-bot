using ClinicBot.Domain.Calendar;
using Microsoft.Extensions.Logging;

namespace ClinicBot.Infrastructure.Calendar;

/// <summary>
/// Stand-in for <see cref="ICalendarService"/> when no Google credentials are
/// configured: it does NOT call Google; it logs and reports a stub success, so the
/// app and its tests run end to end without credentials. The real
/// <see cref="GoogleCalendarService"/> is wired in once a service account is set.
/// </summary>
public sealed class NullCalendarService : ICalendarService
{
    private readonly ILogger<NullCalendarService> _logger;

    public NullCalendarService(ILogger<NullCalendarService> logger) => _logger = logger;

    public Task<CalendarSyncResult> CreateEventAsync(CalendarEvent calendarEvent, CancellationToken ct = default)
    {
        _logger.LogInformation("[stub calendar] would create event for {Booking}", calendarEvent.BookingNumber);
        return Task.FromResult(CalendarSyncResult.Synced("stub-" + Guid.NewGuid().ToString("N")));
    }

    public Task<CalendarSyncResult> DeleteEventAsync(string eventId, CancellationToken ct = default)
    {
        _logger.LogInformation("[stub calendar] would delete event {EventId}", eventId);
        return Task.FromResult(CalendarSyncResult.Synced(eventId));
    }

    public Task<bool> IsHealthyAsync(CancellationToken ct = default) => Task.FromResult(true);
}
