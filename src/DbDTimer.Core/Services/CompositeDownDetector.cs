using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>
/// Merges several <see cref="IDownDetector"/> sources into one and suppresses
/// duplicate events that arrive within <see cref="DeduplicationWindow"/> of an
/// already-raised down (e.g. the same event seen by the log watcher and the
/// manual trigger).
/// </summary>
public sealed class CompositeDownDetector : IDownDetector
{
    public static readonly TimeSpan DeduplicationWindow = TimeSpan.FromSeconds(2);

    private readonly IReadOnlyList<IDownDetector> _sources;
    private readonly object _lock = new();
    private DateTime _lastRaisedUtc;

    public event EventHandler<DownEvent>? DownDetected;

    public CompositeDownDetector(IEnumerable<IDownDetector> sources)
    {
        _sources = sources.ToList();
    }

    public void StartWatching()
    {
        foreach (var source in _sources)
        {
            source.DownDetected += OnSourceDownDetected;
            source.StartWatching();
        }
    }

    public void StopWatching()
    {
        foreach (var source in _sources)
        {
            source.DownDetected -= OnSourceDownDetected;
            source.StopWatching();
        }
    }

    private void OnSourceDownDetected(object? sender, DownEvent downEvent)
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            if (now - _lastRaisedUtc < DeduplicationWindow)
            {
                return;
            }

            _lastRaisedUtc = now;
            DownDetected?.Invoke(this, downEvent);
        }
    }
}
