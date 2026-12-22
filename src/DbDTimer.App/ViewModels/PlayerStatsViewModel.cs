using System.Collections.ObjectModel;
using DbDTimer.App.Common;
using DbDTimer.Core.Formatting;
using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;
using DbDTimer.Core.Services;

namespace DbDTimer.App.ViewModels;

/// <summary>
/// Персональная статистика игроков с жёстким разделением по ролям (Выживший / Убийца),
/// фильтрами по противнику и персонажу-убийце, историей и динамикой попыток.
/// </summary>
public sealed class PlayerStatsViewModel : ViewModelBase
{
    private const int MaxTrendBars = 30;
    private const double MinBarHeight = 10.0;
    private const double MaxBarHeight = 82.0;

    public sealed record FilterOption(int? Id, string Name);

    public sealed record TrendBarRow(
        string ShortLabel,
        string DurationText,
        string TooltipText,
        double BarHeight);

    public sealed record RoleMatchRow(
        int MatchId,
        string DateText,
        string OpponentName,
        string KillerName,
        int Attempts,
        string AverageText,
        string TotalText);

    private readonly IPlayerRepository _playerRepository;
    private readonly IKillerRepository _killerRepository;
    private readonly IDuelMatchRepository _matchRepository;
    private readonly IAttemptRepository _attemptRepository;
    private readonly IMatchStatisticsService _matchStats;
    private readonly MatchSessionService _matchSession;

    private List<DuelMatch> _allMatches = new();
    private List<Attempt> _allAttempts = new();
    private Dictionary<int, string> _playerNames = new();
    private Dictionary<int, string> _killerNames = new();

    private Player? _selectedPlayer;
    private FilterOption? _selectedOpponentFilter;
    private FilterOption? _selectedKillerFilter;
    private string _headerText = "Выберите игрока слева";
    private string _survivorSummaryText = "—";
    private string _killerSummaryText = "—";
    private bool _hasSelectedPlayer;
    private bool _hasSurvivorTrend;
    private bool _hasKillerTrend;
    private bool _suppressRecalc;

    public PlayerStatsViewModel(
        IPlayerRepository playerRepository,
        IKillerRepository killerRepository,
        IDuelMatchRepository matchRepository,
        IAttemptRepository attemptRepository,
        IMatchStatisticsService matchStats,
        MatchSessionService matchSession)
    {
        _playerRepository = playerRepository;
        _killerRepository = killerRepository;
        _matchRepository = matchRepository;
        _attemptRepository = attemptRepository;
        _matchStats = matchStats;
        _matchSession = matchSession;

        RefreshCommand = new RelayCommand(Refresh);

        _matchSession.SessionChanged += (_, _) =>
        {
            var app = System.Windows.Application.Current;
            if (app is not null)
            {
                app.Dispatcher.BeginInvoke(Refresh);
            }
        };

        Refresh();
    }

    public ObservableCollection<Player> Players { get; } = new();

    public ObservableCollection<FilterOption> OpponentFilters { get; } = new();

    public ObservableCollection<FilterOption> KillerFilters { get; } = new();

    public ObservableCollection<TrendBarRow> SurvivorTrendBars { get; } = new();

    public ObservableCollection<TrendBarRow> KillerTrendBars { get; } = new();

    public ObservableCollection<RoleMatchRow> SurvivorMatches { get; } = new();

    public ObservableCollection<RoleMatchRow> KillerMatches { get; } = new();

    public RelayCommand RefreshCommand { get; }

    public Player? SelectedPlayer
    {
        get => _selectedPlayer;
        set
        {
            if (SetField(ref _selectedPlayer, value) && !_suppressRecalc)
            {
                Recalculate();
            }
        }
    }

    public FilterOption? SelectedOpponentFilter
    {
        get => _selectedOpponentFilter;
        set
        {
            if (SetField(ref _selectedOpponentFilter, value) && !_suppressRecalc)
            {
                Recalculate();
            }
        }
    }

    public FilterOption? SelectedKillerFilter
    {
        get => _selectedKillerFilter;
        set
        {
            if (SetField(ref _selectedKillerFilter, value) && !_suppressRecalc)
            {
                Recalculate();
            }
        }
    }

    public string HeaderText
    {
        get => _headerText;
        set => SetField(ref _headerText, value);
    }

    public string SurvivorSummaryText
    {
        get => _survivorSummaryText;
        set => SetField(ref _survivorSummaryText, value);
    }

    public string KillerSummaryText
    {
        get => _killerSummaryText;
        set => SetField(ref _killerSummaryText, value);
    }

    public bool HasSelectedPlayer
    {
        get => _hasSelectedPlayer;
        set => SetField(ref _hasSelectedPlayer, value);
    }

    public bool HasSurvivorTrend
    {
        get => _hasSurvivorTrend;
        set => SetField(ref _hasSurvivorTrend, value);
    }

    public bool HasKillerTrend
    {
        get => _hasKillerTrend;
        set => SetField(ref _hasKillerTrend, value);
    }

    public void Refresh()
    {
        int? previousPlayerId = _selectedPlayer?.Id;
        int? previousOpponentId = _selectedOpponentFilter?.Id;
        int? previousKillerId = _selectedKillerFilter?.Id;

        var players = _playerRepository.GetAll();
        var killers = _killerRepository.GetAll();
        _allMatches = _matchRepository.GetAll().ToList();
        _allAttempts = _attemptRepository.GetAll().ToList();

        _playerNames = players.ToDictionary(p => p.Id, p => p.Nickname);
        _killerNames = killers.ToDictionary(k => k.Id, k => k.Name);

        _suppressRecalc = true;
        try
        {
            Players.Clear();
            foreach (var player in players)
            {
                Players.Add(player);
            }

            OpponentFilters.Clear();
            OpponentFilters.Add(new FilterOption(null, "Все"));
            foreach (var player in players)
            {
                OpponentFilters.Add(new FilterOption(player.Id, player.Nickname));
            }

            KillerFilters.Clear();
            KillerFilters.Add(new FilterOption(null, "Все"));
            foreach (var killer in killers)
            {
                KillerFilters.Add(new FilterOption(killer.Id, killer.Name));
            }

            _selectedPlayer = Players.FirstOrDefault(p => p.Id == previousPlayerId) ?? Players.FirstOrDefault();
            _selectedOpponentFilter = OpponentFilters.FirstOrDefault(o => o.Id == previousOpponentId) ?? OpponentFilters[0];
            _selectedKillerFilter = KillerFilters.FirstOrDefault(k => k.Id == previousKillerId) ?? KillerFilters[0];

            OnPropertyChanged(nameof(SelectedPlayer));
            OnPropertyChanged(nameof(SelectedOpponentFilter));
            OnPropertyChanged(nameof(SelectedKillerFilter));
        }
        finally
        {
            _suppressRecalc = false;
        }

        Recalculate();
    }

    private void Recalculate()
    {
        SurvivorTrendBars.Clear();
        KillerTrendBars.Clear();
        SurvivorMatches.Clear();
        KillerMatches.Clear();

        var player = _selectedPlayer;
        HasSelectedPlayer = player is not null;

        if (player is null)
        {
            HeaderText = "Выберите игрока слева (или добавьте во вкладке «Матч 1v1»)";
            SurvivorSummaryText = "—";
            KillerSummaryText = "—";
            HasSurvivorTrend = false;
            HasKillerTrend = false;
            return;
        }

        int? opponentId = _selectedOpponentFilter?.Id;
        int? killerId = _selectedKillerFilter?.Id;

        var survivorStats = _matchStats.ComputePlayerStatistics(
            player.Id,
            PlayerRole.Survivor,
            _allMatches,
            _allAttempts,
            opponentId,
            killerId);

        var killerStats = _matchStats.ComputePlayerStatistics(
            player.Id,
            PlayerRole.Killer,
            _allMatches,
            _allAttempts,
            opponentId,
            killerId);

        HeaderText = $"Игрок: {player.Nickname}  •  Всего матчей: {survivorStats.MatchCount + killerStats.MatchCount}  •  Завершённых попыток: {survivorStats.CompletedAttemptCount + killerStats.CompletedAttemptCount}";

        SurvivorSummaryText = FormatRoleSummary(survivorStats, bestLabel: "лучшее (дольше)", worstLabel: "худшее (быстрее)");
        KillerSummaryText = FormatRoleSummary(killerStats, bestLabel: "лучшее (быстрее)", worstLabel: "худшее (дольше)");

        PopulateTrendBars(SurvivorTrendBars, survivorStats.Trend);
        PopulateTrendBars(KillerTrendBars, killerStats.Trend);
        HasSurvivorTrend = SurvivorTrendBars.Count > 0;
        HasKillerTrend = KillerTrendBars.Count > 0;

        PopulateRoleMatches(SurvivorMatches, player.Id, PlayerRole.Survivor, opponentId, killerId);
        PopulateRoleMatches(KillerMatches, player.Id, PlayerRole.Killer, opponentId, killerId);
    }

    private static string FormatRoleSummary(PlayerRoleStatistics stats, string bestLabel, string worstLabel)
    {
        if (stats.MatchCount == 0)
        {
            return "Матчей в этой роли по текущим фильтрам нет.";
        }

        long? avgMs = stats.AverageDurationMs is double avg ? (long)Math.Round(avg) : null;
        return $"Матчей: {stats.MatchCount}  •  Завершённых попыток: {stats.CompletedAttemptCount} (не заверш.: {stats.IncompleteAttemptCount})\n" +
               $"Среднее: {TimeFormatter.FormatDurationOrDash(avgMs)}  •  " +
               $"{bestLabel}: {TimeFormatter.FormatDurationOrDash(stats.BestDurationMs)}  •  " +
               $"{worstLabel}: {TimeFormatter.FormatDurationOrDash(stats.WorstDurationMs)}  •  " +
               $"Сумма: {TimeFormatter.FormatDurationOrDash(stats.TotalDurationMs)}";
    }

    private static void PopulateTrendBars(ObservableCollection<TrendBarRow> target, IReadOnlyList<PlayerTrendPoint> trend)
    {
        var points = trend.TakeLast(MaxTrendBars).ToList();
        if (points.Count == 0)
        {
            return;
        }

        double maxMs = Math.Max(1.0, points.Max(p => p.DurationMs));
        foreach (var point in points)
        {
            double ratio = point.DurationMs / maxMs;
            double height = MinBarHeight + (ratio * (MaxBarHeight - MinBarHeight));
            string durationText = TimeFormatter.FormatDurationOrDash(point.DurationMs);
            string dateText = point.MatchStartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

            target.Add(new TrendBarRow(
                $"#{point.AttemptNumber}",
                durationText,
                $"{dateText}\nМатч #{point.MatchId}, попытка №{point.AttemptNumber}: {durationText}",
                height));
        }
    }

    private void PopulateRoleMatches(
        ObservableCollection<RoleMatchRow> target,
        int playerId,
        PlayerRole role,
        int? opponentId,
        int? killerId)
    {
        var attemptsByMatch = _allAttempts
            .GroupBy(a => a.MatchId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Attempt>)g.ToList());

        var filtered = _allMatches
            .Where(m => role == PlayerRole.Survivor
                ? m.SurvivorPlayerId == playerId
                : m.KillerPlayerId == playerId)
            .Where(m => opponentId is null ||
                (role == PlayerRole.Survivor
                    ? m.KillerPlayerId == opponentId.Value
                    : m.SurvivorPlayerId == opponentId.Value))
            .Where(m => killerId is null || m.KillerId == killerId.Value)
            .OrderByDescending(m => m.StartedAt)
            .ThenByDescending(m => m.Id);

        foreach (var match in filtered)
        {
            var matchAttempts = attemptsByMatch.TryGetValue(match.Id, out var list)
                ? list
                : Array.Empty<Attempt>();
            var summary = _matchStats.ComputeMatchSummary(match.Id, matchAttempts);
            long? avgMs = summary.AverageDurationMs is double avg ? (long)Math.Round(avg) : null;

            int matchOpponentId = role == PlayerRole.Survivor
                ? match.KillerPlayerId
                : match.SurvivorPlayerId;

            target.Add(new RoleMatchRow(
                match.Id,
                match.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                GetPlayerName(matchOpponentId),
                GetKillerName(match.KillerId),
                summary.CompletedAttemptCount,
                TimeFormatter.FormatDurationOrDash(avgMs),
                TimeFormatter.FormatDurationOrDash(summary.TotalDurationMs)));
        }
    }

    private string GetPlayerName(int id) =>
        _playerNames.TryGetValue(id, out var name) ? name : $"#{id}";

    private string GetKillerName(int id) =>
        _killerNames.TryGetValue(id, out var name) ? name : $"#{id}";
}
