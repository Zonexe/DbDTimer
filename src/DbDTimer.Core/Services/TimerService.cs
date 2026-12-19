using System.Diagnostics;
using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>
/// Pure-logic timer built on <see cref="Stopwatch"/>. Time is kept as
/// accumulated elapsed plus the running stopwatch, so pause/resume is exact.
/// </summary>
public sealed class TimerService : ITimerService
{
    private readonly Stopwatch _stopwatch = new();
    private TimeSpan _accumulated;
    private TimeSpan? _timeToFirstDown;

    public TimerState State { get; private set; } = TimerState.Idle;

    public TimeSpan Elapsed =>
        State == TimerState.Running ? _accumulated + _stopwatch.Elapsed : _accumulated;

    public TimeSpan? TimeToFirstDown => _timeToFirstDown;

    public event EventHandler? StateChanged;

    public event EventHandler<DownEvent>? DownRecorded;

    public void Start()
    {
        switch (State)
        {
            case TimerState.Running:
                return;
            case TimerState.Paused:
                // Resume: keep accumulated time, continue the stopwatch.
                _stopwatch.Restart();
                SetState(TimerState.Running);
                return;
            default:
                // A fresh match resets any previous state (Idle/Stopped).
                _accumulated = TimeSpan.Zero;
                _stopwatch.Restart();
                _timeToFirstDown = null;
                SetState(TimerState.Running);
                return;
        }
    }

    public void Pause()
    {
        if (State != TimerState.Running)
        {
            return;
        }

        _accumulated += _stopwatch.Elapsed;
        _stopwatch.Stop();
        SetState(TimerState.Paused);
    }

    public void Reset()
    {
        _stopwatch.Reset();
        _accumulated = TimeSpan.Zero;
        _timeToFirstDown = null;
        SetState(TimerState.Idle);
    }

    public void Stop()
    {
        if (State is not (TimerState.Running or TimerState.Paused))
        {
            return;
        }

        if (State == TimerState.Running)
        {
            _accumulated += _stopwatch.Elapsed;
            _stopwatch.Stop();
        }

        SetState(TimerState.Stopped);
    }

    public void NotifyDown(DownEvent downEvent)
    {
        // Only the first down per match is the key metric.
        if (_timeToFirstDown is not null)
        {
            return;
        }

        _timeToFirstDown = Elapsed;
        DownRecorded?.Invoke(this, downEvent);
    }

    private void SetState(TimerState newState)
    {
        if (State == newState)
        {
            return;
        }

        State = newState;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
