using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>Match timer: start/pause/reset/stop plus first-down tracking.</summary>
public interface ITimerService
{
    TimerState State { get; }

    /// <summary>Elapsed match time (wall time between Start and Pause/Stop).</summary>
    TimeSpan Elapsed { get; }

    /// <summary>Time from start to the first recorded down. Null until a down is recorded.</summary>
    TimeSpan? TimeToFirstDown { get; }

    event EventHandler? StateChanged;

    /// <summary>Raised once when the first down of the current match is recorded.</summary>
    event EventHandler<DownEvent>? DownRecorded;

    void Start();
    void Pause();
    void Reset();
    void Stop();

    /// <summary>Record a survivor down. Only the first one per match counts.</summary>
    void NotifyDown(DownEvent downEvent);
}
