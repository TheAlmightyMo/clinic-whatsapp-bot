namespace ClinicBot.Api.Dashboard;

/// <summary>
/// A tiny sliding-window limiter for manual replies (API_CONTRACT.md section 2,
/// rate_limited): at most <c>max</c> acquisitions per <c>window</c>, process-wide.
/// </summary>
public sealed class ReplyRateLimiter
{
    private readonly int _max;
    private readonly TimeSpan _window;
    private readonly Queue<DateTime> _hits = new();
    private readonly object _gate = new();

    public ReplyRateLimiter(int max, TimeSpan window)
    {
        _max = max;
        _window = window;
    }

    public bool TryAcquire()
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            while (_hits.Count > 0 && now - _hits.Peek() > _window)
            {
                _hits.Dequeue();
            }

            if (_hits.Count >= _max)
            {
                return false;
            }

            _hits.Enqueue(now);
            return true;
        }
    }
}
