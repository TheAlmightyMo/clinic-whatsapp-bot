using ClinicBot.Infrastructure.Queue;

namespace ClinicBot.Api.BackgroundServices;

/// <summary>
/// Drains the <see cref="IInboundQueue"/>, takes a per-sender lock so one
/// customer's messages are processed in order, and runs <see cref="InboundProcessor"/>
/// in a fresh DI scope per message (ARCHITECTURE.md section 3).
/// </summary>
public sealed class InboundWorker : BackgroundService
{
    private readonly IInboundQueue _queue;
    private readonly KeyedAsyncLock _locks;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<InboundWorker> _logger;

    public InboundWorker(
        IInboundQueue queue,
        KeyedAsyncLock locks,
        IServiceScopeFactory scopeFactory,
        ILogger<InboundWorker> logger)
    {
        _queue = queue;
        _locks = locks;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in _queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var gate = await _locks.AcquireAsync(message.UserId, stoppingToken);
                using var scope = _scopeFactory.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<InboundProcessor>();
                await processor.ProcessAsync(message, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Inbound worker failed to process a message");
            }
        }
    }
}
