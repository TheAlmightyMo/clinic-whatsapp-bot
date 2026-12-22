using ClinicBot.Infrastructure.Reviews;

namespace ClinicBot.Api.BackgroundServices;

/// <summary>
/// Periodically runs <see cref="ReviewDispatcher"/> in a fresh scope to send post-visit
/// Google-review requests. The dispatcher holds the logic and is tested on its own;
/// this worker only supplies the clock and the loop.
/// </summary>
public sealed class ReviewWorker : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(60);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ReviewWorker> _logger;

    public ReviewWorker(IServiceScopeFactory scopeFactory, ILogger<ReviewWorker> logger)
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
                var dispatcher = scope.ServiceProvider.GetRequiredService<ReviewDispatcher>();
                var sent = await dispatcher.DispatchDueAsync(DateTime.UtcNow, stoppingToken);
                if (sent > 0)
                {
                    _logger.LogInformation("Sent {Count} review request(s)", sent);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Review sweep failed");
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
