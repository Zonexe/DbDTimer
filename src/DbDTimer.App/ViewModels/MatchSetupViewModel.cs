using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using DbDTimer.App.Common;
using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;
using DbDTimer.Infrastructure.Logging;
using DbDTimer.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace DbDTimer.App.ViewModels;

/// <summary>Управление игроками (выживший/убийца) и визуальный выбор игрового убийцы для матча 1v1.</summary>
public sealed class MatchSetupViewModel : ViewModelBase
{
    private readonly IPlayerRepository _playerRepository;
    private readonly IKillerRepository _killerRepository;
    private readonly AppLogger _logger;
    private readonly List<KillerCardViewModel> _allKillerCards = new();

    private Player? _selectedSurvivor;
    private Player? _selectedKillerPlayer;
    private KillerCardViewModel? _selectedKillerCard;
    private string _newPlayerNickname = "";
    private string _killerSearchText = "";
    private string _statusText = "";
    private string _selectionSummaryText = "Выберите игроков и убийцу";

    public MatchSetupViewModel(
        IPlayerRepository playerRepository,
        IKillerRepository killerRepository,
        AppLogger logger)
    {
        _playerRepository = playerRepository;
        _killerRepository = killerRepository;
        _logger = logger;

        AddPlayerCommand = new RelayCommand(AddPlayer);
        DeleteSurvivorCommand = new RelayCommand(() => DeletePlayer(SelectedSurvivor), () => SelectedSurvivor is not null);
        SwapRolesCommand = new RelayCommand(SwapRoles);
        RefreshCommand = new RelayCommand(LoadAll);
        AttachKillerIconCommand = new RelayCommand(AttachKillerIcon, () => SelectedKillerCard is not null);
        OpenKillersFolderCommand = new RelayCommand(OpenKillersFolder);

        LoadAll();
    }

    public ObservableCollection<Player> Players { get; } = new();

    public ObservableCollection<KillerCardViewModel> FilteredKillers { get; } = new();

    public RelayCommand AddPlayerCommand { get; }
    public RelayCommand DeleteSurvivorCommand { get; }
    public RelayCommand SwapRolesCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand AttachKillerIconCommand { get; }
    public RelayCommand OpenKillersFolderCommand { get; }

    public Player? SelectedSurvivor
    {
        get => _selectedSurvivor;
        set
        {
            if (SetField(ref _selectedSurvivor, value))
            {
                UpdateSummary();
            }
        }
    }

    public Player? SelectedKillerPlayer
    {
        get => _selectedKillerPlayer;
        set
        {
            if (SetField(ref _selectedKillerPlayer, value))
            {
                UpdateSummary();
            }
        }
    }

    public KillerCardViewModel? SelectedKillerCard
    {
        get => _selectedKillerCard;
        private set
        {
            if (_selectedKillerCard == value)
            {
                return;
            }

            if (_selectedKillerCard is not null)
            {
                _selectedKillerCard.IsSelected = false;
            }

            _selectedKillerCard = value;
            if (_selectedKillerCard is not null)
            {
                _selectedKillerCard.IsSelected = true;
            }

            OnPropertyChanged();
            UpdateSummary();
        }
    }

    public string NewPlayerNickname
    {
        get => _newPlayerNickname;
        set => SetField(ref _newPlayerNickname, value);
    }

    public string KillerSearchText
    {
        get => _killerSearchText;
        set
        {
            if (SetField(ref _killerSearchText, value))
            {
                ApplyKillerFilter();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        set => SetField(ref _statusText, value);
    }

    public string SelectionSummaryText
    {
        get => _selectionSummaryText;
        set => SetField(ref _selectionSummaryText, value);
    }

    public void LoadAll()
    {
        LoadPlayers();
        LoadKillers();
        UpdateSummary();
    }

    private void LoadPlayers(int? selectSurvivorId = null, int? selectKillerPlayerId = null)
    {
        int? previousSurvivorId = selectSurvivorId ?? _selectedSurvivor?.Id;
        int? previousKillerId = selectKillerPlayerId ?? _selectedKillerPlayer?.Id;

        Players.Clear();
        foreach (var player in _playerRepository.GetAll())
        {
            Players.Add(player);
        }

        _selectedSurvivor = Players.FirstOrDefault(p => p.Id == previousSurvivorId);
        _selectedKillerPlayer = Players.FirstOrDefault(p => p.Id == previousKillerId);
        OnPropertyChanged(nameof(SelectedSurvivor));
        OnPropertyChanged(nameof(SelectedKillerPlayer));
    }

    private void LoadKillers()
    {
        int? previousKillerId = _selectedKillerCard?.Id;

        _allKillerCards.Clear();
        foreach (var killer in _killerRepository.GetAll())
        {
            _allKillerCards.Add(new KillerCardViewModel(killer, OnKillerCardSelected));
        }

        var selected = _allKillerCards.FirstOrDefault(c => c.Id == previousKillerId)
                       ?? _allKillerCards.FirstOrDefault();
        _selectedKillerCard = null;
        SelectedKillerCard = selected;

        ApplyKillerFilter();
    }

    private void ApplyKillerFilter()
    {
        var query = _killerSearchText.Trim();
        FilteredKillers.Clear();

        foreach (var card in _allKillerCards)
        {
            if (query.Length == 0 || card.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                FilteredKillers.Add(card);
            }
        }
    }

    private void OnKillerCardSelected(KillerCardViewModel card)
    {
        SelectedKillerCard = card;
        StatusText = $"Выбран убийца: {card.Name}";
    }

    private void AddPlayer()
    {
        var nickname = _newPlayerNickname.Trim();
        if (nickname.Length == 0)
        {
            StatusText = "Введите никнейм игрока.";
            return;
        }

        if (_playerRepository.GetByNickname(nickname) is not null)
        {
            StatusText = $"Игрок «{nickname}» уже существует.";
            return;
        }

        try
        {
            var player = new Player
            {
                Nickname = nickname,
                CreatedAt = DateTime.UtcNow,
            };
            int newId = _playerRepository.Add(player);
            NewPlayerNickname = "";

            int? targetSurvivorId = _selectedSurvivor is null ? newId : _selectedSurvivor.Id;
            int? targetKillerId = _selectedSurvivor is not null && _selectedKillerPlayer is null
                ? newId
                : _selectedKillerPlayer?.Id;

            LoadPlayers(targetSurvivorId, targetKillerId);
            UpdateSummary();

            StatusText = $"Игрок «{nickname}» добавлен.";
            _logger.Info($"Добавлен игрок: {nickname} (id={newId})");
        }
        catch (Exception ex)
        {
            StatusText = $"Не удалось добавить игрока: {ex.Message}";
            _logger.Error("Ошибка добавления игрока", ex);
        }
    }

    private void DeletePlayer(Player? player)
    {
        if (player is null)
        {
            return;
        }

        try
        {
            _playerRepository.Delete(player.Id);
            LoadPlayers();
            UpdateSummary();

            StatusText = $"Игрок «{player.Nickname}» удалён.";
            _logger.Info($"Удалён игрок: {player.Nickname} (id={player.Id})");
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            StatusText = $"Нельзя удалить «{player.Nickname}»: игрок уже участвует в матчах.";
            _logger.Warn($"Удаление игрока «{player.Nickname}» заблокировано внешним ключом");
        }
        catch (Exception ex)
        {
            StatusText = $"Не удалось удалить игрока: {ex.Message}";
            _logger.Error("Ошибка удаления игрока", ex);
        }
    }

    private void SwapRoles()
    {
        var survivor = _selectedSurvivor;
        var killer = _selectedKillerPlayer;
        _selectedSurvivor = killer;
        _selectedKillerPlayer = survivor;
        OnPropertyChanged(nameof(SelectedSurvivor));
        OnPropertyChanged(nameof(SelectedKillerPlayer));
        UpdateSummary();
        StatusText = "Роли игроков поменяны местами.";
    }

    private void AttachKillerIcon()
    {
        var card = _selectedKillerCard;
        if (card is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"Выберите портрет для «{card.Name}»",
            Filter = "Изображения|*.png;*.jpg;*.jpeg;*.webp|Все файлы|*.*",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(DuelDatabase.KillersIconsDirectory);
            var ext = Path.GetExtension(dialog.FileName);
            var targetPath = Path.Combine(DuelDatabase.KillersIconsDirectory, $"killer_{card.Id}{ext}");

            if (!string.Equals(Path.GetFullPath(dialog.FileName), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(dialog.FileName, targetPath, overwrite: true);
            }

            card.Model.IconPath = targetPath;
            _killerRepository.Update(card.Model);
            card.ReloadIcon();

            StatusText = $"Портрет для «{card.Name}» обновлён.";
            _logger.Info($"Назначена иконка убийце «{card.Name}»: {Path.GetFileName(targetPath)}");
        }
        catch (Exception ex)
        {
            StatusText = $"Не удалось сохранить портрет: {ex.Message}";
            _logger.Error("Ошибка назначения иконки убийце", ex);
        }
    }

    private void OpenKillersFolder()
    {
        try
        {
            Directory.CreateDirectory(DuelDatabase.KillersIconsDirectory);
            Process.Start(new ProcessStartInfo(DuelDatabase.KillersIconsDirectory)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            StatusText = $"Не удалось открыть папку иконок: {ex.Message}";
            _logger.Error("Ошибка открытия папки иконок убийц", ex);
        }
    }

    private void UpdateSummary()
    {
        if (SelectedSurvivor is null || SelectedKillerPlayer is null || SelectedKillerCard is null)
        {
            SelectionSummaryText = "Выберите выжившего, игрока-убийцу и персонажа-убийцу";
            return;
        }

        var warning = SelectedSurvivor.Id == SelectedKillerPlayer.Id
            ? " (внимание: выбран один и тот же игрок)"
            : "";

        SelectionSummaryText =
            $"Пара 1v1: Выживший «{SelectedSurvivor.Nickname}» vs Убийца «{SelectedKillerPlayer.Nickname}» ({SelectedKillerCard.Name}){warning}";
    }
}
