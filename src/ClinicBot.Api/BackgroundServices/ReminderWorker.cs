using ClinicBot.Infrastructure.Reminders;

namespace ClinicBot.Api.BackgroundServices;

/// <summary>
/// Periodically runs <see cref="ReminderDispatcher"/> in a fresh DI scope to send any
/// due appointment reminders (DATA_MODEL 2.8). The dispatcher holds the logic and is
/// tested on its own; this worker only supplies the clock and the loop.
/// </summary>
public sealed class ReminderWorker : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ReminderWorker> _logger;

    public ReminderWorker(IServiceScopeFactory scopeFactory, ILogger<ReminderWorker> logger)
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
                var dispatcher = scope.ServiceProvider.GetRequiredService<ReminderDispatcher>();
                var sent = await dispatcher.DispatchDueAsync(DateTime.UtcNow, stoppingToken);
                if (sent > 0)
                {
                    _logger.LogInformation("Sent {Count} appointment reminder(s)", sent);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Reminder sweep failed");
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
