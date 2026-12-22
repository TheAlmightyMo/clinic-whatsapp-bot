using ClinicBot.Infrastructure.Queue;
using Xunit;

namespace ClinicBot.Tests;

public class ProcessedMessageTrackerTests
{
    [Fact]
    public void First_sighting_is_new_repeat_is_not()
    {
        var tracker = new ProcessedMessageTracker();
        Assert.True(tracker.TryMarkNew("wamid.A"));
        Assert.False(tracker.TryMarkNew("wamid.A")); // Meta retry
        Assert.True(tracker.TryMarkNew("wamid.B"));
    }

    [Fact]
    public void A_missing_id_is_never_swallowed()
    {
        var tracker = new ProcessedMessageTracker();
        Assert.True(tracker.TryMarkNew(null));
        Assert.True(tracker.TryMarkNew(""));
    }

    [Fact]
    public void Oldest_ids_are_evicted_past_capacity()
    {
        var tracker = new ProcessedMessageTracker(capacity: 2);
        Assert.True(tracker.TryMarkNew("a"));
        Assert.True(tracker.TryMarkNew("b"));
        Assert.True(tracker.TryMarkNew("c")); // evicts "a"
        Assert.True(tracker.TryMarkNew("a"));  // "a" forgotten -> treated as new again
        Assert.False(tracker.TryMarkNew("c")); // "c" still remembered
    }
}
