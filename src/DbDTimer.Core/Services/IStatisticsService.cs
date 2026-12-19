using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>Computes aggregate statistics over stored matches.</summary>
public interface IStatisticsService
{
    StatisticsResult Compute(IReadOnlyList<MatchRecord> matches);
}

/// <summary>Aggregate statistics. Nullable values mean "no data".</summary>
public sealed class StatisticsResult
{
    public int TotalMatches { get; init; }

    public int MatchesWithDown { get; init; }

    public double? AverageTimeToFirstDownMs { get; init; }

    public double? MedianTimeToFirstDownMs { get; init; }

    public long? MinTimeToFirstDownMs { get; init; }

    public long? MaxTimeToFirstDownMs { get; init; }

    public IReadOnlyList<GroupStatistic> ByMap { get; init; } = Array.Empty<GroupStatistic>();

    public IReadOnlyList<GroupStatistic> ByKiller { get; init; } = Array.Empty<GroupStatistic>();
}

/// <summary>Count and average time-to-first-down for one group (map or killer).</summary>
public sealed class GroupStatistic
{
    public required string Name { get; init; }

    public int Count { get; init; }

    public double? AverageTimeToFirstDownMs { get; init; }
}
