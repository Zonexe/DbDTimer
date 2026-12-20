using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using DbDTimer.App.Common;
using DbDTimer.Core.Formatting;
using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;
using DbDTimer.Core.Services;
using DbDTimer.Infrastructure.Logging;

namespace DbDTimer.App.ViewModels;

/// <summary>История матчей 1v1: фильтрация, сортировка, карточка деталей, редактирование и удаление.</summary>
public sealed class MatchHistoryViewModel : ViewModelBase
{
    public sealed record PlayerFilterOption(int? Id, string Name);

    public sealed record KillerFilterOption(int? Id, string Name);

    public sealed record StatusFilterOption(MatchStatus? Status, string Name);

    public sealed record AttemptStatusOption(AttemptStatus Status, string Name);

    public sealed record MatchHistoryRow(
        DuelMatch Model,
        int Id,
        string DateText,
        string PlayersText,
        string KillerName,
        string StatusText,
        int CompletedAttempts,
        string AverageTimeText,
        string TotalTimeText,
        long? AverageDurationMs,
        long TotalDurationMs,
        DateTime StartedAtUtc);

    public sealed record HistoryAttemptRow(
        Attempt Model,
        int Number,
        string DurationText,
        string StatusText,
        string SourceText,
        string NotesText);

    private readonly IDuelMatchRepository _matchRepository;
    private readonly IAttemptRepository _attemptRepository;
    private readonly IPlayerRepository _playerRepository;
    private readonly IKillerRepository _killerRepository;
    private readonly IMatchStatisticsService _matchStats;
    private readonly MatchSessionService _matchSession;
    private readonly AppLogger _logger;

    private List<DuelMatch> _allMatches = new();
    private List<Attempt> _allAttempts = new();
    private Dictionary<int, string> _playerNames = new();
    private Dictionary<int, string> _killerNames = new();

    private PlayerFilterOption? _selectedPlayerFilter;
    private KillerFilterOption? _selectedKillerFilter;
    private StatusFilterOption? _selectedStatusFilter;
    private string _selectedSortOption = "Дата (новые сверху)";
    private MatchHistoryRow? _selectedMatch;
    private HistoryAttemptRow? _selectedAttempt;
    private string _selectedMatchSummaryText = "Выберите матч в таблице выше";
    private string _editAttemptDurationText = "";
    private AttemptStatusOption? _editAttemptStatus;
    private string _editAttemptNotes = "";
    private string _statusText = "";
    private bool _suppressReload;

    public MatchHistoryViewModel(
        IDuelMatchRepository matchRepository,
        IAttemptRepository attemptRepository,
        IPlayerRepository playerRepository,
        IKillerRepository killerRepository,
        IMatchStatisticsService matchStats,
        MatchSessionService matchSession,
        AppLogger logger)
    {
        _matchRepository = matchRepository;
        _attemptRepository = attemptRepository;
        _playerRepository = playerRepository;
        _killerRepository = killerRepository;
        _matchStats = matchStats;
        _matchSession = matchSession;
        _logger = logger;

        StatusFilters = new[]
        {
            new StatusFilterOption(null, "Все"),
            new StatusFilterOption(MatchStatus.Completed, "Завершён"),
            new StatusFilterOption(MatchStatus.Incomplete, "Не завершён"),
            new StatusFilterOption(MatchStatus.Active, "Активен"),
        };

        AttemptStatusOptions = new[]
        {
            new AttemptStatusOption(AttemptStatus.Completed, "Завершена"),
            new AttemptStatusOption(AttemptStatus.Incomplete, "Не завершена"),
            new AttemptStatusOption(AttemptStatus.Cancelled, "Отменена"),
        };

        SortOptions = new[]
        {
            "Дата (новые сверху)",
            "Дата (старые сверху)",
            "Попыток (больше сверху)",
            "Среднее (больше сверху)",
            "Общее время (больше сверху)",
        };

        _selectedStatusFilter = StatusFilters[0];
        _editAttemptStatus = AttemptStatusOptions[0];

        RefreshCommand = new RelayCommand(Refresh);
        CycleMatchStatusCommand = new RelayCommand(CycleSelectedMatchStatus, () => SelectedMatch is not null);
        DeleteMatchCommand = new RelayCommand(DeleteSelectedMatch, () => SelectedMatch is not null);
        SaveAttemptCommand = new RelayCommand(SaveSelectedAttempt, () => SelectedAttempt is not null);
        DeleteAttemptCommand = new RelayCommand(DeleteSelectedAttempt, () => SelectedAttempt is not null);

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

    public ObservableCollection<PlayerFilterOption> PlayerFilters { get; } = new();

    public ObservableCollection<KillerFilterOption> KillerFilters { get; } = new();

    public IReadOnlyList<StatusFilterOption> StatusFilters { get; }

    public IReadOnlyList<AttemptStatusOption> AttemptStatusOptions { get; }

    public IReadOnlyList<string> SortOptions { get; }

    public ObservableCollection<MatchHistoryRow> Matches { get; } = new();

    public ObservableCollection<HistoryAttemptRow> SelectedMatchAttempts { get; } = new();

    public RelayCommand RefreshCommand { get; }
    public RelayCommand CycleMatchStatusCommand { get; }
    public RelayCommand DeleteMatchCommand { get; }
    public RelayCommand SaveAttemptCommand { get; }
    public RelayCommand DeleteAttemptCommand { get; }

    public PlayerFilterOption? SelectedPlayerFilter
    {
        get => _selectedPlayerFilter;
        set
        {
            if (SetField(ref _selectedPlayerFilter, value) && !_suppressReload)
            {
                ApplyFiltersAndSort();
            }
        }
    }

    public KillerFilterOption? SelectedKillerFilter
    {
        get => _selectedKillerFilter;
        set
        {
            if (SetField(ref _selectedKillerFilter, value) && !_suppressReload)
            {
                ApplyFiltersAndSort();
            }
        }
    }

    public StatusFilterOption? SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (SetField(ref _selectedStatusFilter, value) && !_suppressReload)
            {
                ApplyFiltersAndSort();
            }
        }
    }

    public string SelectedSortOption
    {
        get => _selectedSortOption;
        set
        {
            if (SetField(ref _selectedSortOption, value) && !_suppressReload)
            {
                ApplyFiltersAndSort();
            }
        }
    }

    public MatchHistoryRow? SelectedMatch
    {
        get => _selectedMatch;
        set
        {
            if (SetField(ref _selectedMatch, value))
            {
                OnPropertyChanged(nameof(HasSelectedMatch));
                LoadSelectedMatchDetails();
            }
        }
    }

    public bool HasSelectedMatch => _selectedMatch is not null;

    public HistoryAttemptRow? SelectedAttempt
    {
        get => _selectedAttempt;
        set
        {
            if (SetField(ref _selectedAttempt, value))
            {
                LoadSelectedAttemptEditor();
            }
        }
    }

    public string SelectedMatchSummaryText
    {
        get => _selectedMatchSummaryText;
        set => SetField(ref _selectedMatchSummaryText, value);
    }

    public string EditAttemptDurationText
    {
        get => _editAttemptDurationText;
        set => SetField(ref _editAttemptDurationText, value);
    }

    public AttemptStatusOption? EditAttemptStatus
    {
        get => _editAttemptStatus;
        set => SetField(ref _editAttemptStatus, value);
    }

    public string EditAttemptNotes
    {
        get => _editAttemptNotes;
        set => SetField(ref _editAttemptNotes, value);
    }

    public string StatusText
    {
        get => _statusText;
        set => SetField(ref _statusText, value);
    }

    public void Refresh()
    {
        int? previousMatchId = _selectedMatch?.Id;
        int? previousAttemptId = _selectedAttempt?.Model.Id;
        int? previousPlayerFilterId = _selectedPlayerFilter?.Id;
        int? previousKillerFilterId = _selectedKillerFilter?.Id;

        var players = _playerRepository.GetAll();
        var killers = _killerRepository.GetAll();
        _allMatches = _matchRepository.GetAll().ToList();
        _allAttempts = _attemptRepository.GetAll().ToList();

        _playerNames = players.ToDictionary(p => p.Id, p => p.Nickname);
        _killerNames = killers.ToDictionary(k => k.Id, k => k.Name);

        _suppressReload = true;
        try
        {
            PlayerFilters.Clear();
            PlayerFilters.Add(new PlayerFilterOption(null, "Все"));
            foreach (var player in players)
            {
                PlayerFilters.Add(new PlayerFilterOption(player.Id, player.Nickname));
            }

            KillerFilters.Clear();
            KillerFilters.Add(new KillerFilterOption(null, "Все"));
            foreach (var killer in killers)
            {
                KillerFilters.Add(new KillerFilterOption(killer.Id, killer.Name));
            }

            _selectedPlayerFilter = PlayerFilters.FirstOrDefault(p => p.Id == previousPlayerFilterId) ?? PlayerFilters[0];
            _selectedKillerFilter = KillerFilters.FirstOrDefault(k => k.Id == previousKillerFilterId) ?? KillerFilters[0];
            OnPropertyChanged(nameof(SelectedPlayerFilter));
            OnPropertyChanged(nameof(SelectedKillerFilter));
        }
        finally
        {
            _suppressReload = false;
        }

        ApplyFiltersAndSort(previousMatchId, previousAttemptId);
    }

    private void ApplyFiltersAndSort(int? restoreMatchId = null, int? restoreAttemptId = null)
    {
        int? targetMatchId = restoreMatchId ?? _selectedMatch?.Id;
        int? targetAttemptId = restoreAttemptId ?? _selectedAttempt?.Model.Id;

        int? filterPlayerId = _selectedPlayerFilter?.Id;
        int? filterKillerId = _selectedKillerFilter?.Id;
        MatchStatus? filterStatus = _selectedStatusFilter?.Status;

        var attemptsByMatch = _allAttempts
            .GroupBy(a => a.MatchId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Attempt>)g.ToList());

        var rows = new List<MatchHistoryRow>();

        foreach (var match in _allMatches)
        {
            if (filterPlayerId is int pid && match.SurvivorPlayerId != pid && match.KillerPlayerId != pid)
            {
                continue;
            }

            if (filterKillerId is int kid && match.KillerId != kid)
            {
                continue;
            }

            if (filterStatus is MatchStatus st && match.Status != st)
            {
                continue;
            }

            var matchAttempts = attemptsByMatch.TryGetValue(match.Id, out var list)
                ? list
                : Array.Empty<Attempt>();
            var summary = _matchStats.ComputeMatchSummary(match.Id, matchAttempts);

            string survivorName = GetPlayerName(match.SurvivorPlayerId);
            string killerPlayerName = GetPlayerName(match.KillerPlayerId);
            string playersText;
            if (filterPlayerId is int selectedPid)
            {
                playersText = match.SurvivorPlayerId == selectedPid
                    ? $"{killerPlayerName} (выж.)"
                    : $"{survivorName} (уб.)";
            }
            else
            {
                playersText = $"{survivorName} vs {killerPlayerName}";
            }

            long? avgMs = summary.AverageDurationMs is double avg ? (long)Math.Round(avg) : null;

            rows.Add(new MatchHistoryRow(
                match,
                match.Id,
                match.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                playersText,
                GetKillerName(match.KillerId),
                FormatMatchStatus(match.Status),
                summary.CompletedAttemptCount,
                TimeFormatter.FormatDurationOrDash(avgMs),
                TimeFormatter.FormatDurationOrDash(summary.TotalDurationMs),
                avgMs,
                summary.TotalDurationMs,
                match.StartedAt));
        }

        IEnumerable<MatchHistoryRow> sorted = _selectedSortOption switch
        {
            "Дата (старые сверху)" => rows.OrderBy(r => r.StartedAtUtc).ThenBy(r => r.Id),
            "Попыток (больше сверху)" => rows.OrderByDescending(r => r.CompletedAttempts).ThenByDescending(r => r.StartedAtUtc),
            "Среднее (больше сверху)" => rows.OrderByDescending(r => r.AverageDurationMs ?? -1).ThenByDescending(r => r.StartedAtUtc),
            "Общее время (больше сверху)" => rows.OrderByDescending(r => r.TotalDurationMs).ThenByDescending(r => r.StartedAtUtc),
            _ => rows.OrderByDescending(r => r.StartedAtUtc).ThenByDescending(r => r.Id),
        };

        Matches.Clear();
        foreach (var row in sorted)
        {
            Matches.Add(row);
        }

        _selectedMatch = Matches.FirstOrDefault(r => r.Id == targetMatchId);
        OnPropertyChanged(nameof(SelectedMatch));
        OnPropertyChanged(nameof(HasSelectedMatch));
        LoadSelectedMatchDetails(targetAttemptId);
    }

    private void LoadSelectedMatchDetails(int? restoreAttemptId = null)
    {
        SelectedMatchAttempts.Clear();
        _selectedAttempt = null;

        var row = _selectedMatch;
        if (row is null)
        {
            SelectedMatchSummaryText = "Выберите матч в таблице выше";
            OnPropertyChanged(nameof(SelectedAttempt));
            LoadSelectedAttemptEditor();
            return;
        }

        var match = row.Model;
        var matchAttempts = _allAttempts
            .Where(a => a.MatchId == match.Id)
            .OrderBy(a => a.AttemptNumber)
            .ThenBy(a => a.Id)
            .ToList();
        var summary = _matchStats.ComputeMatchSummary(match.Id, matchAttempts);

        string survivorName = GetPlayerName(match.SurvivorPlayerId);
        string killerPlayerName = GetPlayerName(match.KillerPlayerId);
        string killerName = GetKillerName(match.KillerId);
        long? avgMs = summary.AverageDurationMs is double avg ? (long)Math.Round(avg) : null;

        SelectedMatchSummaryText =
            $"Матч #{match.Id} ({row.DateText}) • {survivorName} (выж.) vs {killerPlayerName} (уб., {killerName}) • " +
            $"Статус: {FormatMatchStatus(match.Status)}\n" +
            $"Завершено: {summary.CompletedAttemptCount}, не заверш.: {summary.IncompleteAttemptCount}, отмен.: {summary.CancelledAttemptCount} • " +
            $"Среднее: {TimeFormatter.FormatDurationOrDash(avgMs)} • " +
            $"Мин/Макс: {TimeFormatter.FormatDurationOrDash(summary.MinDurationMs)} / {TimeFormatter.FormatDurationOrDash(summary.MaxDurationMs)} • " +
            $"Сумма: {TimeFormatter.FormatDurationOrDash(summary.TotalDurationMs)}";

        foreach (var attempt in matchAttempts)
        {
            SelectedMatchAttempts.Add(new HistoryAttemptRow(
                attempt,
                attempt.AttemptNumber,
                TimeFormatter.FormatMillisecondsOrNull(attempt.DurationMs),
                FormatAttemptStatus(attempt.Status),
                attempt.Source,
                attempt.Notes ?? ""));
        }

        _selectedAttempt = SelectedMatchAttempts.FirstOrDefault(a => a.Model.Id == restoreAttemptId)
                           ?? SelectedMatchAttempts.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedAttempt));
        LoadSelectedAttemptEditor();
    }

    private void LoadSelectedAttemptEditor()
    {
        var row = _selectedAttempt;
        if (row is null)
        {
            EditAttemptDurationText = "";
            EditAttemptNotes = "";
            return;
        }

        EditAttemptDurationText = TimeFormatter.FormatMillisecondsOrNull(row.Model.DurationMs);
        EditAttemptStatus = AttemptStatusOptions.FirstOrDefault(o => o.Status == row.Model.Status) ?? AttemptStatusOptions[0];
        EditAttemptNotes = row.Model.Notes ?? "";
    }

    private void CycleSelectedMatchStatus()
    {
        var row = _selectedMatch;
        if (row is null)
        {
            return;
        }

        if (_matchSession.ActiveMatch?.Id == row.Id)
        {
            StatusText = "Нельзя менять статус активного матча вручную — завершите его во вкладке «Таймер».";
            return;
        }

        row.Model.Status = row.Model.Status switch
        {
            MatchStatus.Completed => MatchStatus.Incomplete,
            _ => MatchStatus.Completed,
        };

        _matchRepository.Update(row.Model);
        _logger.Info($"Матч #{row.Id}: статус изменён на {FormatMatchStatus(row.Model.Status)}");
        StatusText = $"Статус матча #{row.Id} обновлён.";
        Refresh();
    }

    private void DeleteSelectedMatch()
    {
        var row = _selectedMatch;
        if (row is null)
        {
            return;
        }

        if (_matchSession.ActiveMatch?.Id == row.Id)
        {
            StatusText = "Нельзя удалить активный матч — сначала завершите его во вкладке «Таймер».";
            return;
        }

        var answer = System.Windows.MessageBox.Show(
            $"Удалить матч #{row.Id} ({row.PlayersText}, {row.KillerName}) вместе со всеми его попытками?",
            "Подтверждение удаления",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        _matchRepository.Delete(row.Id);
        _logger.Info($"Удалён матч 1v1 #{row.Id}");
        StatusText = $"Матч #{row.Id} удалён.";
        Refresh();
    }

    private void SaveSelectedAttempt()
    {
        var row = _selectedAttempt;
        if (row is null)
        {
            return;
        }

        if (!TryParseDurationMs(_editAttemptDurationText, out long? parsedMs))
        {
            StatusText = "Неверный формат времени. Используйте mm:ss, mm:ss.ff, hh:mm:ss или секунды (например 45.2).";
            return;
        }

        row.Model.DurationMs = parsedMs;
        row.Model.Status = _editAttemptStatus?.Status ?? row.Model.Status;
        row.Model.Notes = string.IsNullOrWhiteSpace(_editAttemptNotes) ? null : _editAttemptNotes.Trim();

        if (_matchSession.ActiveMatch?.Id == row.Model.MatchId)
        {
            _matchSession.UpdateAttempt(row.Model);
        }
        else
        {
            _attemptRepository.Update(row.Model);
        }

        _logger.Info($"Обновлена попытка №{row.Number} матча #{row.Model.MatchId}: {TimeFormatter.FormatMillisecondsOrNull(parsedMs)}, {FormatAttemptStatus(row.Model.Status)}");
        StatusText = $"Попытка №{row.Number} сохранена.";
        Refresh();
    }

    private void DeleteSelectedAttempt()
    {
        var row = _selectedAttempt;
        if (row is null)
        {
            return;
        }

        var answer = System.Windows.MessageBox.Show(
            $"Удалить попытку №{row.Number} ({row.DurationText})?",
            "Подтверждение удаления",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        if (_matchSession.ActiveMatch?.Id == row.Model.MatchId)
        {
            _matchSession.DeleteAttempt(row.Model.Id);
        }
        else
        {
            _attemptRepository.Delete(row.Model.Id);
        }

        _logger.Info($"Удалена попытка №{row.Number} из матча #{row.Model.MatchId}");
        StatusText = $"Попытка №{row.Number} удалена.";
        Refresh();
    }

    private string GetPlayerName(int id) =>
        _playerNames.TryGetValue(id, out var name) ? name : $"#{id}";

    private string GetKillerName(int id) =>
        _killerNames.TryGetValue(id, out var name) ? name : $"#{id}";

    private static string FormatMatchStatus(MatchStatus status) => status switch
    {
        MatchStatus.Active => "Активен",
        MatchStatus.Completed => "Завершён",
        MatchStatus.Incomplete => "Не завершён",
        _ => status.ToString(),
    };

    private static string FormatAttemptStatus(AttemptStatus status) => status switch
    {
        AttemptStatus.Completed => "Завершена",
        AttemptStatus.Incomplete => "Не завершена",
        AttemptStatus.Cancelled => "Отменена",
        _ => status.ToString(),
    };

    private static bool TryParseDurationMs(string? text, out long? durationMs)
    {
        durationMs = null;
        if (string.IsNullOrWhiteSpace(text) || text.Trim() == "—")
        {
            return true;
        }

        var normalized = text.Trim().Replace(',', '.');
        var parts = normalized.Split(':');

        try
        {
            if (parts.Length == 1)
            {
                if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) || sec < 0)
                {
                    return false;
                }

                durationMs = (long)Math.Round(sec * 1000.0);
                return true;
            }

            if (parts.Length == 2)
            {
                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int min) || min < 0 ||
                    !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) || sec < 0 || sec >= 60)
                {
                    return false;
                }

                durationMs = (long)Math.Round(((min * 60.0) + sec) * 1000.0);
                return true;
            }

            if (parts.Length == 3)
            {
                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int hours) || hours < 0 ||
                    !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int min) || min < 0 || min >= 60 ||
                    !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) || sec < 0 || sec >= 60)
                {
                    return false;
                }

                durationMs = (long)Math.Round(((hours * 3600.0) + (min * 60.0) + sec) * 1000.0);
                return true;
            }
        }
        catch (OverflowException)
        {
            return false;
        }

        return false;
    }
}
