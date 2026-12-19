using DbDTimer.Core.Services;

namespace DbDTimer.Tests;

public class DownDetectorTests
{
    private sealed class FakeDetector : IDownDetector
    {
        public event EventHandler<DbDTimer.Core.Models.DownEvent>? DownDetected;

        public bool IsWatching { get; private set; }

        public void StartWatching() => IsWatching = true;

        public void StopWatching() => IsWatching = false;

        public void Raise(string source) =>
            DownDetected?.Invoke(this, new DbDTimer.Core.Models.DownEvent
            {
                DetectedAtUtc = DateTime.UtcNow,
                Source = source,
            });
    }

    [Fact]
    public void ManualDetector_RaisesEvent()
    {
        var detector = new ManualDownDetector();
        DbDTimer.Core.Models.DownEvent? received = null;
        detector.DownDetected += (_, e) => received = e;

        detector.TriggerDown("Player1");

        Assert.NotNull(received);
        Assert.Equal("manual", received!.Source);
        Assert.Equal("Player1", received.PlayerName);
    }

    [Fact]
    public void Composite_StartsAndStopsAllSources()
    {
        var a = new FakeDetector();
        var b = new FakeDetector();
        var composite = new CompositeDownDetector(new[] { a, b });

        composite.StartWatching();
        Assert.True(a.IsWatching && b.IsWatching);

        composite.StopWatching();
        Assert.False(a.IsWatching && b.IsWatching);
    }

    [Fact]
    public void Composite_ForwardsDownFromAnySource()
    {
        var a = new FakeDetector();
        var composite = new CompositeDownDetector(new[] { a });
        int received = 0;
        composite.DownDetected += (_, _) => received++;

        composite.StartWatching();
        a.Raise("log");

        Assert.Equal(1, received);
    }

    [Fact]
    public void Composite_DeduplicatesRapidDuplicates()
    {
        var a = new FakeDetector();
        var b = new FakeDetector();
        var composite = new CompositeDownDetector(new[] { a, b });
        int received = 0;
        composite.DownDetected += (_, _) => received++;

        composite.StartWatching();
        a.Raise("log");
        b.Raise("manual"); // within dedup window -> suppressed

        Assert.Equal(1, received);
    }

    [Fact]
    public void ManualDetector_StartStop_AreNoOps()
    {
        var detector = new ManualDownDetector();
        detector.StartWatching();
        detector.StopWatching();
        // Should not throw; nothing to assert beyond absence of exceptions.
    }
}
