using DbDTimer.Core.Models;
using DbDTimer.Core.Services;

namespace DbDTimer.Tests;

public class TimerServiceTests
{
    private static DownEvent AnyDown() => new() { DetectedAtUtc = DateTime.UtcNow, Source = "test" };

    [Fact]
    public void NewService_IsIdle_ZeroElapsed()
    {
        var timer = new TimerService();

        Assert.Equal(TimerState.Idle, timer.State);
        Assert.Equal(TimeSpan.Zero, timer.Elapsed);
        Assert.Null(timer.TimeToFirstDown);
    }

    [Fact]
    public void Start_TransitionsToRunning_AndElapsedGrows()
    {
        var timer = new TimerService();

        timer.Start();

        Assert.Equal(TimerState.Running, timer.State);
        Thread.Sleep(50);
        Assert.True(timer.Elapsed > TimeSpan.Zero);
    }

    [Fact]
    public void Pause_FreezesElapsed()
    {
        var timer = new TimerService();
        timer.Start();
        Thread.Sleep(30);
        timer.Pause();

        var frozen = timer.Elapsed;
        Thread.Sleep(30);

        Assert.Equal(TimerState.Paused, timer.State);
        Assert.Equal(frozen, timer.Elapsed);
    }

    [Fact]
    public void PauseAfterResume_KeepsAccumulatedTime()
    {
        var timer = new TimerService();
        timer.Start();
        Thread.Sleep(20);
        timer.Pause();
        timer.Start(); // resume
        Thread.Sleep(20);
        timer.Pause();

        Assert.True(timer.Elapsed >= TimeSpan.FromMilliseconds(40));
    }

    [Fact]
    public void Reset_ReturnsToIdleAndClearsEverything()
    {
        var timer = new TimerService();
        timer.Start();
        timer.NotifyDown(AnyDown());
        timer.Reset();

        Assert.Equal(TimerState.Idle, timer.State);
        Assert.Equal(TimeSpan.Zero, timer.Elapsed);
        Assert.Null(timer.TimeToFirstDown);
    }

    [Fact]
    public void StartAfterStop_ResetsPreviousMatchState()
    {
        var timer = new TimerService();
        timer.Start();
        Thread.Sleep(20);
        timer.NotifyDown(AnyDown());
        timer.Stop();

        timer.Start();

        Assert.Equal(TimerState.Running, timer.State);
        Assert.Null(timer.TimeToFirstDown);
        Assert.True(timer.Elapsed < TimeSpan.FromMilliseconds(20));
    }

    [Fact]
    public void NotifyDown_RecordsFirstDownOnlyOnce()
    {
        var timer = new TimerService();
        timer.Start();
        Thread.Sleep(20);
        timer.NotifyDown(AnyDown());

        var first = timer.TimeToFirstDown;
        Assert.NotNull(first);

        Thread.Sleep(30);
        timer.NotifyDown(AnyDown());

        Assert.Equal(first, timer.TimeToFirstDown);
    }

    [Fact]
    public void StateChanged_RaisedOnTransitions()
    {
        var timer = new TimerService();
        var transitions = new List<TimerState>();
        timer.StateChanged += (_, _) => transitions.Add(timer.State);

        timer.Start();
        timer.Pause();
        timer.Start();
        timer.Stop();

        Assert.Equal(
            new[] { TimerState.Running, TimerState.Paused, TimerState.Running, TimerState.Stopped },
            transitions);
    }

    [Fact]
    public void Pause_WhenNotRunning_IsNoOp()
    {
        var timer = new TimerService();

        timer.Pause();
        timer.Stop();

        Assert.Equal(TimerState.Idle, timer.State);
    }
}
