using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>Pure computations over match records. No I/O, no state.</summary>
public sealed class StatisticsService : IStatisticsService
{
    public StatisticsResult Compute(IReadOnlyList<MatchRecord> matches)
    {
        var downs = matches
            .Where(m => m.TimeToFirstDownMs.HasValue)
            .Select(m => m.TimeToFirstDownMs!.Value)
            .OrderBy(t => t)
            .ToList();

        var result = new StatisticsResult
        {
            TotalMatches = matches.Count,
            MatchesWithDown = downs.Count,
            AverageTimeToFirstDownMs = downs.Count > 0 ? downs.Average() : null,
            MedianTimeToFirstDownMs = Median(downs),
            MinTimeToFirstDownMs = downs.Count > 0 ? downs[0] : null,
            MaxTimeToFirstDownMs = downs.Count > 0 ? downs[^1] : null,
            ByMap = Group(matches, m => m.MapName),
            ByKiller = Group(matches, m => m.KillerName),
        };

        return result;
    }

    private static double? Median(IReadOnlyList<long> sorted)
    {
        if (sorted.Count == 0)
        {
            return null;
        }

        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1
            ? sorted[middle]
            : (sorted[middle - 1] + sorted[middle]) / 2.0;
    }

    private static IReadOnlyList<GroupStatistic> Group(
        IReadOnlyList<MatchRecord> matches,
        Func<MatchRecord, string?> keySelector)
    {
        return matches
            .Where(m => !string.IsNullOrWhiteSpace(keySelector(m)))
            .GroupBy(keySelector!)
            .Select(g => new GroupStatistic
            {
                Name = g.Key!,
                Count = g.Count(),
                AverageTimeToFirstDownMs = g
                    .Where(m => m.TimeToFirstDownMs.HasValue)
                    .Select(m => (double?)m.TimeToFirstDownMs)
                    .DefaultIfEmpty()
                    .Average(),
            })
            .OrderByDescending(g => g.Count)
            .ToList();
    }
}
