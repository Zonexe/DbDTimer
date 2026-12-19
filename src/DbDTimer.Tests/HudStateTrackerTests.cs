using DbDTimer.Core.Models;
using DbDTimer.Core.Services;

namespace DbDTimer.Tests;

public class HudStateTrackerTests
{
    private static HudDetectionResult Frame(SurvivorHudState state, double confidence = 0.9) =>
        new(state, confidence, DateTime.UtcNow);

    private static HudStateTracker CreateTracker(int requiredFrames = 3, double threshold = 0.75) =>
        new(new HudDetectionSettings
        {
            RequiredConsecutiveFrames = requiredFrames,
            ConfidenceThreshold = threshold,
        });

    [Fact]
    public void HealthyAndInjured_NeverConfirmDown()
    {
        var tracker = CreateTracker();

        Assert.False(tracker.Process(Frame(SurvivorHudState.Healthy)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Injured)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Injured)));

        Assert.Equal(SurvivorHudState.Injured, tracker.CurrentState);
        Assert.False(tracker.IsDownConfirmed);
    }

    [Fact]
    public void Dying_ConfirmsOnlyAfterRequiredConsecutiveFrames()
    {
        var tracker = CreateTracker(requiredFrames: 3);

        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying)));
        Assert.False(tracker.IsDownConfirmed);

        Assert.True(tracker.Process(Frame(SurvivorHudState.Dying)));
        Assert.True(tracker.IsDownConfirmed);
    }

    [Fact]
    public void Dying_LowConfidence_TreatedAsUnknownAndResetsStreak()
    {
        var tracker = CreateTracker(requiredFrames: 3, threshold: 0.75);

        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying, confidence: 0.9)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying, confidence: 0.9)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying, confidence: 0.5)));

        Assert.Equal(SurvivorHudState.Unknown, tracker.CurrentState);
        Assert.Equal(0, tracker.ConsecutiveDyingFrames);
        Assert.False(tracker.IsDownConfirmed);
    }

    [Fact]
    public void Dying_InterruptedByOcclusion_ResetsStreak()
    {
        var tracker = CreateTracker(requiredFrames: 3);

        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Unknown, confidence: 0.2)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying)));

        Assert.False(tracker.IsDownConfirmed);
        Assert.True(tracker.Process(Frame(SurvivorHudState.Dying)));
    }

    [Fact]
    public void SubsequentStatesAfterDown_DoNotTriggerSecondEvent()
    {
        var tracker = CreateTracker(requiredFrames: 2);

        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying)));
        Assert.True(tracker.Process(Frame(SurvivorHudState.Dying)));

        Assert.False(tracker.Process(Frame(SurvivorHudState.Carried)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Hooked)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Healthy)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying)));
        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying)));
    }

    [Fact]
    public void Reset_RearmsTrackerForNewMatch()
    {
        var tracker = CreateTracker(requiredFrames: 2);

        tracker.Process(Frame(SurvivorHudState.Dying));
        Assert.True(tracker.Process(Frame(SurvivorHudState.Dying)));

        tracker.Reset();

        Assert.False(tracker.IsDownConfirmed);
        Assert.Equal(SurvivorHudState.Unknown, tracker.CurrentState);
        Assert.Equal(0, tracker.ConsecutiveDyingFrames);

        Assert.False(tracker.Process(Frame(SurvivorHudState.Dying)));
        Assert.True(tracker.Process(Frame(SurvivorHudState.Dying)));
    }

    [Fact]
    public void HudRegion_DetectsResolutionChange()
    {
        var region = new HudRegion(100, 200, 80, 80, ReferenceWidth: 1920, ReferenceHeight: 1080);

        Assert.True(region.IsValid);
        Assert.True(region.MatchesResolution(1920, 1080));
        Assert.False(region.MatchesResolution(2560, 1440));
    }
}
