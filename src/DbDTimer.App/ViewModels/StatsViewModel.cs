using System.Collections.ObjectModel;
using DbDTimer.App.Common;
using DbDTimer.Core.Formatting;
using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;
using DbDTimer.Core.Services;

namespace DbDTimer.App.ViewModels;

/// <summary>Displays aggregate statistics and recent match history.</summary>
public sealed class StatsViewModel : ViewModelBase
{
    private readonly IMatchRepository _repository;
    private readonly IStatisticsService _statistics;

    public StatsViewModel(IMatchRepository repository, IStatisticsService statistics)
    {
        _repository = repository;
        _statistics = statistics;
        RefreshCommand = new RelayCommand(Refresh);
    }

    public RelayCommand RefreshCommand { get; }

    private string _summaryText = "Нет данных";
    private string _groupByMapText = "";
    private string _groupByKillerText = "";

    public string SummaryText
    {
        get => _summaryText;
        set => SetField(ref _summaryText, value);
    }

    public string GroupByMapText
    {
        get => _groupByMapText;
        set => SetField(ref _groupByMapText, value);
    }

    public string GroupByKillerText
    {
        get => _groupByKillerText;
        set => SetField(ref _groupByKillerText, value);
    }

    public ObservableCollection<MatchRow> RecentMatches { get; } = new();

    /// <summary>Pre-formatted row for the recent-matches grid.</summary>
    public sealed record MatchRow(int Id, string StartedAt, string TimeToFirstDown, string MapName, string KillerName);

    public void Refresh()
    {
        var matches = _repository.GetAll();
        var stats = _statistics.Compute(matches);

        SummaryText = stats.TotalMatches == 0
            ? "Нет данных"
            : $"Всего матчей: {stats.TotalMatches}\n" +
              $"Матчей с зафиксированным падением: {stats.MatchesWithDown}\n" +
              $"Среднее время до первого падения: {TimeFormatter.FormatMillisecondsOrNull(ToNullable(stats.AverageTimeToFirstDownMs))}\n" +
              $"Медиана: {TimeFormatter.FormatMillisecondsOrNull(ToNullable(stats.MedianTimeToFirstDownMs))}\n" +
              $"Минимум: {TimeFormatter.FormatMillisecondsOrNull(stats.MinTimeToFirstDownMs)}\n" +
              $"Максимум: {TimeFormatter.FormatMillisecondsOrNull(stats.MaxTimeToFirstDownMs)}";

        GroupByMapText = FormatGroups(stats.ByMap);
        GroupByKillerText = FormatGroups(stats.ByKiller);

        RecentMatches.Clear();
        foreach (var match in matches.Take(50))
        {
            RecentMatches.Add(new MatchRow(
                match.Id,
                match.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                TimeFormatter.FormatMillisecondsOrNull(match.TimeToFirstDownMs),
                match.MapName ?? "",
                match.KillerName ?? ""));
        }
    }

    private static long? ToNullable(double? value) =>
        value is double d ? (long)Math.Round(d) : null;

    private static string FormatGroups(IReadOnlyList<GroupStatistic> groups) =>
        groups.Count == 0
            ? ""
            : string.Join("\n", groups.Select(g =>
                $"{g.Name}: {g.Count} матчей, среднее {TimeFormatter.FormatMillisecondsOrNull(ToNullable(g.AverageTimeToFirstDownMs))}"));
}
