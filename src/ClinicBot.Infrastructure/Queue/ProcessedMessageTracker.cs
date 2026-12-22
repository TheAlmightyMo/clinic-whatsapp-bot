namespace ClinicBot.Infrastructure.Queue;

/// <summary>
/// A small, bounded, in-memory set of recently seen wa_message_ids. Meta re-delivers
/// a webhook on any retry (and occasionally twice even without one); this guard drops
/// a duplicate at the door — before it can enqueue a second turn and send a second
/// reply — so one inbound message produces exactly one outbound response. It sits in
/// front of the durable wa_message_id dedup in <see cref="InboundProcessor"/>
/// (CONSTITUTION art. 5), which remains the authority across restarts. Thread-safe;
/// FIFO eviction keeps memory bounded. A missing id is never deduped (let it through).
/// </summary>
public sealed class ProcessedMessageTracker
{
    private readonly int _capacity;
    private readonly object _gate = new();
    private readonly HashSet<string> _set;
    private readonly Queue<string> _order;

    public ProcessedMessageTracker(int capacity = 5000)
    {
        _capacity = capacity < 1 ? 1 : capacity;
        _set = new HashSet<string>(StringComparer.Ordinal);
        _order = new Queue<string>();
    }

    /// <summary>
    /// Records <paramref name="messageId"/> and returns true if it had not been seen
    /// before; returns false for a repeat (the caller should skip it).
    /// </summary>
    public bool TryMarkNew(string? messageId)
    {
        if (string.IsNullOrEmpty(messageId))
        {
            return true; // nothing to key on — do not swallow the message
        }

        lock (_gate)
        {
            if (!_set.Add(messageId))
            {
                return false; // already seen — a Meta retry
            }

            _order.Enqueue(messageId);
            if (_order.Count > _capacity)
            {
                _set.Remove(_order.Dequeue());
            }

            return true;
        }
    }
}
