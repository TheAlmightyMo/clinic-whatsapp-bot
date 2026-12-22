using ClinicBot.Infrastructure.Calendar;

namespace ClinicBot.Api.BackgroundServices;

/// <summary>
/// Periodically runs <see cref="CalendarDispatcher"/> in a fresh DI scope to sync any
/// pending bookings to Google Calendar (SRS US-03). The dispatcher holds the logic and
/// is tested on its own; this worker only supplies the clock and the loop.
/// </summary>
public sealed class CalendarWorker : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(20);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<CalendarWorker> _logger;

    public CalendarWorker(IServiceScopeFactory scopeFactory, ILogger<CalendarWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<CalendarDispatcher>();
                var synced = await dispatcher.DispatchPendingAsync(DateTime.UtcNow, stoppingToken);
                if (synced > 0)
                {
                    _logger.LogInformation("Synced {Count} booking(s) to Google Calendar", synced);
                }

                // Re-attempt what failed earlier — a create that never landed, or a
                // delete that left a stale event blocking a cancelled slot.
                var repaired = await dispatcher.RetryFailedAsync(DateTime.UtcNow, stoppingToken);
                if (repaired > 0)
                {
                    _logger.LogInformation("Repaired {Count} failed calendar sync(s) on retry", repaired);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Calendar sweep failed");
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
