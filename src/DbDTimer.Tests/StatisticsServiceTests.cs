using DbDTimer.Core.Models;
using DbDTimer.Core.Services;

namespace DbDTimer.Tests;

public class StatisticsServiceTests
{
    private static MatchRecord Match(long? timeToFirstDownMs, string? map = null, string? killer = null) =>
        new()
        {
            StartedAt = DateTime.UtcNow,
            TimeToFirstDownMs = timeToFirstDownMs,
            MapName = map,
            KillerName = killer,
        };

    [Fact]
    public void EmptyList_ReturnsNulls()
    {
        var result = new StatisticsService().Compute(Array.Empty<MatchRecord>());

        Assert.Equal(0, result.TotalMatches);
        Assert.Equal(0, result.MatchesWithDown);
        Assert.Null(result.AverageTimeToFirstDownMs);
        Assert.Null(result.MedianTimeToFirstDownMs);
        Assert.Null(result.MinTimeToFirstDownMs);
        Assert.Null(result.MaxTimeToFirstDownMs);
    }

    [Fact]
    public void ComputesAverageMedianMinMax()
    {
        var matches = new[] { Match(100), Match(300), Match(200) };

        var result = new StatisticsService().Compute(matches);

        Assert.Equal(3, result.TotalMatches);
        Assert.Equal(3, result.MatchesWithDown);
        Assert.Equal(200, result.AverageTimeToFirstDownMs);
        Assert.Equal(200, result.MedianTimeToFirstDownMs);
        Assert.Equal(100, result.MinTimeToFirstDownMs);
        Assert.Equal(300, result.MaxTimeToFirstDownMs);
    }

    [Fact]
    public void MedianOfEvenCount_IsAverageOfMiddleTwo()
    {
        var matches = new[] { Match(100), Match(200), Match(300), Match(400) };

        var result = new StatisticsService().Compute(matches);

        Assert.Equal(250, result.MedianTimeToFirstDownMs);
    }

    [Fact]
    public void MatchesWithoutDown_AreExcludedFromTimeStats()
    {
        var matches = new[] { Match(100), Match(null), Match(300) };

        var result = new StatisticsService().Compute(matches);

        Assert.Equal(3, result.TotalMatches);
        Assert.Equal(2, result.MatchesWithDown);
        Assert.Equal(200, result.AverageTimeToFirstDownMs);
    }

    [Fact]
    public void GroupsByMapAndKiller()
    {
        var matches = new[]
        {
            Match(100, map: "Oak Lodge", killer: "Trapper"),
            Match(300, map: "Oak Lodge", killer: "Trapper"),
            Match(200, map: "MacMillan", killer: "Wraith"),
        };

        var result = new StatisticsService().Compute(matches);

        Assert.Equal(2, result.ByMap.Count);
        Assert.Equal("Oak Lodge", result.ByMap[0].Name); // most frequent first
        Assert.Equal(2, result.ByMap[0].Count);
        Assert.Equal(200, result.ByMap[0].AverageTimeToFirstDownMs);

        Assert.Equal("Trapper", result.ByKiller[0].Name);
        Assert.Equal(2, result.ByKiller[0].Count);
    }

    [Fact]
    public void NullMapsAndKillers_AreNotGrouped()
    {
        var matches = new[] { Match(100), Match(200, map: null, killer: null) };

        var result = new StatisticsService().Compute(matches);

        Assert.Empty(result.ByMap);
        Assert.Empty(result.ByKiller);
    }
}
