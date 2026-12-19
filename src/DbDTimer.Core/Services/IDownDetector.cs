using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>Abstraction over a source of survivor-down signals.</summary>
public interface IDownDetector
{
    event EventHandler<DownEvent>? DownDetected;

    /// <summary>Begin watching (no-op for manual detectors).</summary>
    void StartWatching();

    /// <summary>Stop watching and release resources.</summary>
    void StopWatching();
}
