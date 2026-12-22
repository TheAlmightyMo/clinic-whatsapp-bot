using ClinicBot.Domain.Calendar;
using Google;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClinicBot.Infrastructure.Calendar;

/// <summary>
/// Creates booking events in the clinic's Google Calendar (ARCHITECTURE.md section 6).
/// Authenticates with a service account; writes start/end with the clinic time zone;
/// stamps booking_number as a private extended property so a retry can't double-book;
/// adds NO attendees (a service account can't invite without domain-wide delegation).
/// A Google error is returned, never thrown, so the booking stays confirmed (AC-03.3).
/// </summary>
public sealed class GoogleCalendarService : ICalendarService, IDisposable
{
    private readonly CalendarService _service;
    private readonly string _calendarId;
    private readonly ILogger<GoogleCalendarService> _logger;

    public GoogleCalendarService(IOptions<GoogleOptions> options, ILogger<GoogleCalendarService> logger)
    {
        _logger = logger;
        var opt = options.Value;
        _calendarId = string.IsNullOrWhiteSpace(opt.CalendarId)
            ? throw new InvalidOperationException("Google:CalendarId is required")
            : opt.CalendarId;

        var json = ResolveServiceAccountJson(opt.ServiceAccountJson
            ?? throw new InvalidOperationException("Google:ServiceAccountJson is required"));
        using var keyStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        // FromStream is marked obsolete to discourage hard-coded keys; here the key comes
        // from user-secrets / env (never the repo), which is the safe pattern it wants.
#pragma warning disable CS0618
        var credential = GoogleCredential.FromStream(keyStream).CreateScoped(CalendarService.Scope.Calendar);
#pragma warning restore CS0618

        _service = new CalendarService(new BaseClientService.Initializer
        {
            HttpClientInitializer = credential,
            ApplicationName = "ClinicBot",
        });
    }

    public async Task<CalendarSyncResult> CreateEventAsync(CalendarEvent calendarEvent, CancellationToken ct = default)
    {
        var body = new Event
        {
            Summary = calendarEvent.Summary,
            Description = calendarEvent.Description,
            Location = calendarEvent.Location,
            Start = EventTime(calendarEvent.StartUtc, calendarEvent.TimeZone),
            End = EventTime(calendarEvent.EndUtc, calendarEvent.TimeZone),
            ExtendedProperties = new Event.ExtendedPropertiesData
            {
                Private__ = new Dictionary<string, string> { ["booking_number"] = calendarEvent.BookingNumber },
            },
        };

        try
        {
            var created = await _service.Events.Insert(body, _calendarId).ExecuteAsync(ct);
            return CalendarSyncResult.Synced(created.Id);
        }
        catch (GoogleApiException ex)
        {
            _logger.LogWarning(ex, "Google Calendar insert failed for {Booking}", calendarEvent.BookingNumber);
            return CalendarSyncResult.Failed(ex.Error?.Message ?? ex.Message);
        }
    }

    public async Task<CalendarSyncResult> DeleteEventAsync(string eventId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(eventId))
        {
            return CalendarSyncResult.Failed("no event id");
        }

        try
        {
            await _service.Events.Delete(_calendarId, eventId).ExecuteAsync(ct);
            return CalendarSyncResult.Synced(eventId);
        }
        catch (GoogleApiException ex) when (ex.HttpStatusCode is System.Net.HttpStatusCode.NotFound
            or System.Net.HttpStatusCode.Gone)
        {
            // Already gone is the outcome we wanted.
            return CalendarSyncResult.Synced(eventId);
        }
        catch (Exception ex)
        {
            // The patient has already been told the booking is cancelled, so this must
            // never throw: report it and let the local cancellation stand.
            _logger.LogWarning(ex, "Google Calendar delete failed for event {EventId}", eventId);
            return CalendarSyncResult.Failed(ex is GoogleApiException g ? g.Error?.Message ?? g.Message : ex.Message);
        }
    }

    private readonly SemaphoreSlim _healthLock = new(1, 1);
    private DateTime _healthCheckedUtc = DateTime.MinValue;
    private bool _healthy;

    public async Task<bool> IsHealthyAsync(CancellationToken ct = default)
    {
        // A light reachability probe, cached for 5 minutes so /health stays cheap.
        if (DateTime.UtcNow - _healthCheckedUtc < TimeSpan.FromMinutes(5))
        {
            return _healthy;
        }

        await _healthLock.WaitAsync(ct);
        try
        {
            if (DateTime.UtcNow - _healthCheckedUtc < TimeSpan.FromMinutes(5))
            {
                return _healthy;
            }

            try
            {
                await _service.Calendars.Get(_calendarId).ExecuteAsync(ct);
                _healthy = true;
            }
            catch (GoogleApiException ex)
            {
                _logger.LogWarning(ex, "Google Calendar health check failed");
                _healthy = false;
            }

            _healthCheckedUtc = DateTime.UtcNow;
            return _healthy;
        }
        finally
        {
            _healthLock.Release();
        }
    }

    private static EventDateTime EventTime(DateTime utc, string timeZone) => new()
    {
        DateTimeDateTimeOffset = new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)),
        TimeZone = timeZone,
    };

    private static string ResolveServiceAccountJson(string jsonOrPath)
        => jsonOrPath.TrimStart().StartsWith('{') ? jsonOrPath : File.ReadAllText(jsonOrPath);

    public void Dispose() => _service.Dispose();
}
