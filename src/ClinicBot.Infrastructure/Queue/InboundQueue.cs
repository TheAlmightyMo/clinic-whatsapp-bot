using System.Threading.Channels;

namespace ClinicBot.Infrastructure.Queue;

public interface IInboundQueue
{
    ValueTask EnqueueAsync(InboundMessage message, CancellationToken ct = default);
    IAsyncEnumerable<InboundMessage> ReadAllAsync(CancellationToken ct);

    /// <summary>Messages waiting to be processed (for /health queueDepth).</summary>
    int Count { get; }
}

/// <summary>
/// In-process inbound queue (ARCHITECTURE.md section 7): an unbounded, single-reader
/// System.Threading.Channel. One instance per process; the distributed queue is
/// out of scope for the demo.
/// </summary>
public sealed class InboundQueue : IInboundQueue
{
    private readonly Channel<InboundMessage> _channel =
        Channel.CreateUnbounded<InboundMessage>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        });

    public ValueTask EnqueueAsync(InboundMessage message, CancellationToken ct = default)
        => _channel.Writer.WriteAsync(message, ct);

    public IAsyncEnumerable<InboundMessage> ReadAllAsync(CancellationToken ct)
        => _channel.Reader.ReadAllAsync(ct);

    public int Count => _channel.Reader.CanCount ? _channel.Reader.Count : 0;
}
