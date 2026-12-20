using DbDTimer.Core.Models;
using DbDTimer.Core.Services;

namespace DbDTimer.Tests;

public class MatchStatisticsServiceTests
{
    private static DuelMatch MakeMatch(
        int id,
        int survivorId,
        int killerPlayerId,
        int killerId,
        int dayOffset) =>
        new()
        {
            Id = id,
            SurvivorPlayerId = survivorId,
            KillerPlayerId = killerPlayerId,
            KillerId = killerId,
            StartedAt = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc).AddDays(dayOffset),
            Status = MatchStatus.Completed,
        };

    private static Attempt MakeAttempt(
        int id,
        int matchId,
        int number,
        long? durationMs,
        AttemptStatus status = AttemptStatus.Completed) =>
        new()
        {
            Id = id,
            MatchId = matchId,
            AttemptNumber = number,
            StartedAt = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc),
            DurationMs = durationMs,
            Status = status,
        };

    [Fact]
    public void MatchSummary_UsesOnlyCompletedAttemptsWithDuration()
    {
        var attempts = new[]
        {
            MakeAttempt(1, matchId: 1, number: 1, durationMs: 30_000),
            MakeAttempt(2, matchId: 1, number: 2, durationMs: 90_000),
            MakeAttempt(3, matchId: 1, number: 3, durationMs: 10_000, status: AttemptStatus.Incomplete),
            MakeAttempt(4, matchId: 1, number: 4, durationMs: 5_000, status: AttemptStatus.Cancelled),
            MakeAttempt(5, matchId: 2, number: 1, durationMs: 120_000),
        };

        var summary = new MatchStatisticsService().ComputeMatchSummary(matchId: 1, attempts);

        Assert.Equal(2, summary.CompletedAttemptCount);
        Assert.Equal(1, summary.IncompleteAttemptCount);
        Assert.Equal(1, summary.CancelledAttemptCount);
        Assert.Equal(120_000, summary.TotalDurationMs);
        Assert.Equal(60_000, summary.AverageDurationMs);
        Assert.Equal(30_000, summary.MinDurationMs);
        Assert.Equal(90_000, summary.MaxDurationMs);
    }

    [Fact]
    public void MatchSummary_NoCompletedAttempts_ReturnsNullAverages()
    {
        var attempts = new[]
        {
            MakeAttempt(1, matchId: 1, number: 1, durationMs: null, status: AttemptStatus.Incomplete),
        };

        var summary = new MatchStatisticsService().ComputeMatchSummary(matchId: 1, attempts);

        Assert.Equal(0, summary.CompletedAttemptCount);
        Assert.Equal(1, summary.IncompleteAttemptCount);
        Assert.Equal(0, summary.TotalDurationMs);
        Assert.Null(summary.AverageDurationMs);
        Assert.Null(summary.MinDurationMs);
        Assert.Null(summary.MaxDurationMs);
    }

    [Fact]
    public void PlayerStatistics_SeparatesSurvivorAndKillerRoles()
    {
        var matches = new[]
        {
            MakeMatch(id: 1, survivorId: 10, killerPlayerId: 20, killerId: 1, dayOffset: 0),
            MakeMatch(id: 2, survivorId: 20, killerPlayerId: 10, killerId: 2, dayOffset: 1),
        };
        var attempts = new[]
        {
            MakeAttempt(1, matchId: 1, number: 1, durationMs: 40_000),
            MakeAttempt(2, matchId: 1, number: 2, durationMs: 80_000),
            MakeAttempt(3, matchId: 2, number: 1, durationMs: 25_000),
            MakeAttempt(4, matchId: 2, number: 2, durationMs: 55_000),
        };

        var service = new MatchStatisticsService();
        var asSurvivor = service.ComputePlayerStatistics(10, PlayerRole.Survivor, matches, attempts);
        var asKiller = service.ComputePlayerStatistics(10, PlayerRole.Killer, matches, attempts);

        // Как выживший: лучшее = дольше (80s), худшее = быстрее (40s).
        Assert.Equal(1, asSurvivor.MatchCount);
        Assert.Equal(2, asSurvivor.CompletedAttemptCount);
        Assert.Equal(60_000, asSurvivor.AverageDurationMs);
        Assert.Equal(80_000, asSurvivor.BestDurationMs);
        Assert.Equal(40_000, asSurvivor.WorstDurationMs);

        // Как убийца: лучшее = быстрее (25s), худшее = дольше (55s).
        Assert.Equal(1, asKiller.MatchCount);
        Assert.Equal(2, asKiller.CompletedAttemptCount);
        Assert.Equal(40_000, asKiller.AverageDurationMs);
        Assert.Equal(25_000, asKiller.BestDurationMs);
        Assert.Equal(55_000, asKiller.WorstDurationMs);
    }

    [Fact]
    public void PlayerStatistics_AppliesOpponentAndKillerFilters_AndOrdersTrend()
    {
        var matches = new[]
        {
            MakeMatch(id: 1, survivorId: 10, killerPlayerId: 20, killerId: 1, dayOffset: 2),
            MakeMatch(id: 2, survivorId: 10, killerPlayerId: 20, killerId: 1, dayOffset: 0),
            MakeMatch(id: 3, survivorId: 10, killerPlayerId: 30, killerId: 1, dayOffset: 1),
            MakeMatch(id: 4, survivorId: 10, killerPlayerId: 20, killerId: 2, dayOffset: 3),
        };
        var attempts = new[]
        {
            MakeAttempt(1, matchId: 1, number: 1, durationMs: 50_000),
            MakeAttempt(2, matchId: 2, number: 2, durationMs: 35_000),
            MakeAttempt(3, matchId: 2, number: 1, durationMs: 20_000),
            MakeAttempt(4, matchId: 3, number: 1, durationMs: 99_000),
            MakeAttempt(5, matchId: 4, number: 1, durationMs: 77_000),
        };

        var stats = new MatchStatisticsService().ComputePlayerStatistics(
            playerId: 10,
            role: PlayerRole.Survivor,
            matches,
            attempts,
            opponentPlayerId: 20,
            killerId: 1);

        Assert.Equal(2, stats.MatchCount);
        Assert.Equal(3, stats.CompletedAttemptCount);
        Assert.Equal(new[] { 20_000L, 35_000L, 50_000L }, stats.Trend.Select(t => t.DurationMs));
    }
}
