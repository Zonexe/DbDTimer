using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>Debug detector: the UI triggers downs manually.</summary>
public sealed class ManualDownDetector : IDownDetector
{
    public event EventHandler<DownEvent>? DownDetected;

    public void StartWatching() { /* manual source: nothing to watch */ }

    public void StopWatching() { }

    public void TriggerDown(string? playerName = null)
    {
        DownDetected?.Invoke(this, new DownEvent
        {
            DetectedAtUtc = DateTime.UtcNow,
            Source = "manual",
            PlayerName = playerName,
        });
    }
}
