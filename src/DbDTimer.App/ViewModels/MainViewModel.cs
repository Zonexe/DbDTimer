using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Media;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DbDTimer.App.Common;
using DbDTimer.Core.Formatting;
using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;
using DbDTimer.Core.Services;
using DbDTimer.Infrastructure.Capture;
using DbDTimer.Infrastructure.Configuration;
using DbDTimer.Infrastructure.Detection;
using DbDTimer.Infrastructure.Input;
using DbDTimer.Infrastructure.Logging;
using DbDTimer.Infrastructure.Startup;

namespace DbDTimer.App.ViewModels;

/// <summary>Drives the timer UI, match persistence, debug panel and hotkeys.</summary>
public sealed class MainViewModel : ViewModelBase
{
    private const int MaxDebugLogLines = 200;
    private const int MaxAppLogLines = 200;

    private readonly ITimerService _timer;
    private readonly IMatchRepository _repository;
    private readonly ManualDownDetector _manualDetector;
    private readonly LogFileWatcher _logWatcher;
    private readonly IFrameSource _frameSource;
    private readonly SwitchableFrameSource _switchableFrameSource;
    private readonly NormalizedTemplateMatcher _diagnosticMatcher = new();
    private DateTime _lastScoresUpdateUtc;
    private readonly HudDownDetector _hudDetector;
    private readonly HudTemplateStorage _templateStorage;
    private readonly MatchSessionService _matchSession;
    private readonly MatchSetupViewModel _matchSetup;
    private readonly IMatchStatisticsService _matchStats;
    private IReadOnlyList<HudTemplate> _loadedTemplates = Array.Empty<HudTemplate>();
    private volatile HudFrame? _lastCapturedFrame;
    private DateTime _lastHudUiUpdateUtc;
    private readonly IDownDetector _downSource;
    private readonly AppConfig _config;
    private readonly AppConfigStore _configStore;
    private readonly AppLogger _logger;
    private readonly Dispatcher _dispatcher;

    private readonly DispatcherTimer _uiTimer;
    private readonly DispatcherTimer _overlaySaveTimer;
    private DateTime _matchStartedAt;

    public MainViewModel(
        ITimerService timer,
        IMatchRepository repository,
        ManualDownDetector manualDetector,
        LogFileWatcher logWatcher,
        IFrameSource frameSource,
        SwitchableFrameSource switchableFrameSource,
        HudDownDetector hudDetector,
        HudTemplateStorage templateStorage,
        MatchSessionService matchSession,
        MatchSetupViewModel matchSetup,
        IMatchStatisticsService matchStats,
        IDownDetector downSource,
        AppConfig config,
        AppConfigStore configStore,
        AppLogger logger,
        OverlayViewModel overlayViewModel)
    {
        _timer = timer;
        _repository = repository;
        _manualDetector = manualDetector;
        _logWatcher = logWatcher;
        _frameSource = frameSource;
        _switchableFrameSource = switchableFrameSource;
        _hudDetector = hudDetector;
        _templateStorage = templateStorage;
        _matchSession = matchSession;
        _matchSetup = matchSetup;
        _matchStats = matchStats;
        _downSource = downSource;
        _config = config;
        _configStore = configStore;
        _logger = logger;
        Overlay = overlayViewModel;
        _dispatcher = Dispatcher.CurrentDispatcher;

        StartCommand = new RelayCommand(StartPauseToggle);
        ResetCommand = new RelayCommand(ResetTimer);
        StopCommand = new RelayCommand(StopTimer, () => _timer.State is TimerState.Running or TimerState.Paused);
        SaveMatchCommand = new RelayCommand(SaveMatch, () => _timer.State is TimerState.Running or TimerState.Paused or TimerState.Stopped);
        SimulateDownCommand = new RelayCommand(() => _manualDetector.TriggerDown("manual"));
        ToggleOverlayCommand = new RelayCommand(ToggleOverlay);
        ResetOverlayPositionCommand = new RelayCommand(() => OverlayResetPositionRequested?.Invoke());
        RefreshHotkeysCommand = new RelayCommand(RefreshHotkeyStatus);
        CalibrateHudCommand = new RelayCommand(() => CalibrateHudRequested?.Invoke());
        ToggleHudPreviewCommand = new RelayCommand(ToggleHudPreview);
        SaveHudTemplateCommand = new RelayCommand(SaveHudTemplate);
        ReloadTemplatesCommand = new RelayCommand(ReloadTemplates);
        OpenTemplatesFolderCommand = new RelayCommand(OpenTemplatesFolder);
        StartDuelMatchCommand = new RelayCommand(StartDuelMatch, () => _matchSession.ActiveMatch is null);
        FinishDuelMatchCommand = new RelayCommand(FinishDuelMatch, () => _matchSession.ActiveMatch is not null);
        CycleAttemptStatusCommand = new RelayCommand(CycleSelectedAttemptStatus, () => SelectedActiveAttempt is not null);
        DeleteActiveAttemptCommand = new RelayCommand(DeleteSelectedAttempt, () => SelectedActiveAttempt is not null);

        _timer.StateChanged += OnTimerStateChanged;
        _timer.DownRecorded += OnDownRecorded;
        // A single composite source (log + manual) keeps deduplication in one place.
        downSource.DownDetected += OnDetectorDown;
        _logWatcher.LogLineReceived += OnLogLine;
        _logWatcher.BinaryDetectedChanged += OnBinaryDetectedChanged;
        _matchSession.SessionChanged += (_, _) => _dispatcher.BeginInvoke(RefreshActiveMatchUi);

        foreach (var entry in _logger.GetRecentEntries())
        {
            AddAppLogRow(entry);
        }
        _logger.LogWritten += OnAppLogWritten;

        // UI refresh at 100 ms: smooth enough for centiseconds, cheap for the CPU.
        _uiTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(100),
        };
        _uiTimer.Tick += (_, _) => RefreshTimerText();
        _uiTimer.Start();

        _overlaySaveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        _overlaySaveTimer.Tick += (_, _) =>
        {
            _overlaySaveTimer.Stop();
            _configStore.Save(_config);
        };

        HudRegionText = FormatHudRegion(_config.HudRegion);

        _loadedTemplates = _templateStorage.LoadAll();
        TemplatesCountText = $"шаблонов: {_loadedTemplates.Count}";
        _hudDetector.UpdateConfiguration(_config.HudRegion, _loadedTemplates);
        _hudDetector.FrameAnalyzed += OnHudFrameAnalyzed;

        LogFilePathText = _logWatcher.LogFilePath;
        WatcherStatusText = "остановлен";
        // Starts all merged sources (log watcher + manual) and wires their handlers.
        _downSource.StartWatching();
        WatcherStatusText = "запущен";

        RefreshHotkeyStatus();
    }

    public OverlayViewModel Overlay { get; }

    public RelayCommand StartCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand SaveMatchCommand { get; }
    public RelayCommand SimulateDownCommand { get; }
    public RelayCommand ToggleOverlayCommand { get; }
    public RelayCommand RefreshHotkeysCommand { get; }

    /// <summary>Raised when the overlay visibility should be toggled (App owns the window).</summary>
    public event Action? OverlayToggleRequested;
    public RelayCommand CalibrateHudCommand { get; }
    public RelayCommand ToggleHudPreviewCommand { get; }
    public RelayCommand SaveHudTemplateCommand { get; }
    public RelayCommand ReloadTemplatesCommand { get; }
    public RelayCommand OpenTemplatesFolderCommand { get; }
    public RelayCommand ResetOverlayPositionCommand { get; }
    public RelayCommand StartDuelMatchCommand { get; }
    public RelayCommand FinishDuelMatchCommand { get; }
    public RelayCommand CycleAttemptStatusCommand { get; }
    public RelayCommand DeleteActiveAttemptCommand { get; }

    /// <summary>Вызывается при включении/выключении режима перетаскивания оверлея.</summary>
    public event Action<bool>? OverlayDragModeChanged;

    /// <summary>Вызывается для сброса позиции оверлея в угол по умолчанию.</summary>
    public event Action? OverlayResetPositionRequested;

    public IReadOnlyList<SurvivorHudState> TemplateStates { get; } = new[]
    {
        SurvivorHudState.Healthy,
        SurvivorHudState.Injured,
        SurvivorHudState.Dying,
        SurvivorHudState.Carried,
        SurvivorHudState.Hooked,
    };

    public IReadOnlyList<CaptureBackend> CaptureBackends { get; } = new[]
    {
        CaptureBackend.Dxgi,
        CaptureBackend.Gdi,
    };

    /// <summary>Вызывается, когда нужно открыть окно калибровки области HUD.</summary>
    public event Action? CalibrateHudRequested;

    /// <summary>Set by the App after the main window handle exists.</summary>
    public GlobalHotkeyService? Hotkeys { get; set; }

    public sealed record ActiveAttemptRow(
        Attempt Model,
        int Number,
        string DurationText,
        string StatusText,
        string SourceText);

    public ObservableCollection<ActiveAttemptRow> ActiveAttempts { get; } = new();

    private string _timerText = "00:00.00";
    private string _firstDownText = "Первое падение: —";
    private string _statusText = "Ожидание";
    private string _hotkeyStatusText = "";
    private string _lastDownText = "—";
    private string _logFilePathText = "";
    private string _watcherStatusText = "";
    private string _hudRegionText = "не задана";
    private string _captureStatusText = "превью выключено";
    private ImageSource? _hudPreviewImage;
    private bool _isHudPreviewRunning;
    private string _hudStateText = "Не определено";
    private string _hudConfidenceText = "—";
    private string _hudWarningText = "";
    private string _templatesCountText = "шаблонов: 0";
    private SurvivorHudState _selectedTemplateState = SurvivorHudState.Dying;
    private CaptureBackend _selectedCaptureBackend;
    private string _templateScoresText = "—";
    private bool _autoStopOnFirstDown = true;
    private bool _topmost;
    private bool _autostart;
    private bool _overlayDragMode;
    private double _overlayOpacity = 0.85;
    private string _overlayOpacityText = "85%";
    private bool _hasActiveMatch;
    private string _activeMatchSummaryText = "Свободный таймер (матч 1v1 не запущен)";
    private ActiveAttemptRow? _selectedActiveAttempt;

    public string TimerText
    {
        get => _timerText;
        set => SetField(ref _timerText, value);
    }

    public string FirstDownText
    {
        get => _firstDownText;
        set => SetField(ref _firstDownText, value);
    }

    public string StatusText
    {
        get => _statusText;
        set => SetField(ref _statusText, value);
    }

    public string HotkeyStatusText
    {
        get => _hotkeyStatusText;
        set => SetField(ref _hotkeyStatusText, value);
    }

    public string LastDownText
    {
        get => _lastDownText;
        set => SetField(ref _lastDownText, value);
    }

    public string LogFilePathText
    {
        get => _logFilePathText;
        set => SetField(ref _logFilePathText, value);
    }

    public string WatcherStatusText
    {
        get => _watcherStatusText;
        set => SetField(ref _watcherStatusText, value);
    }

    public string HudRegionText
    {
        get => _hudRegionText;
        set => SetField(ref _hudRegionText, value);
    }

    public string CaptureStatusText
    {
        get => _captureStatusText;
        set => SetField(ref _captureStatusText, value);
    }

    public ImageSource? HudPreviewImage
    {
        get => _hudPreviewImage;
        set => SetField(ref _hudPreviewImage, value);
    }

    public bool IsHudPreviewRunning
    {
        get => _isHudPreviewRunning;
        set => SetField(ref _isHudPreviewRunning, value);
    }

    public string HudStateText
    {
        get => _hudStateText;
        set => SetField(ref _hudStateText, value);
    }

    public string HudConfidenceText
    {
        get => _hudConfidenceText;
        set => SetField(ref _hudConfidenceText, value);
    }

    public string HudWarningText
    {
        get => _hudWarningText;
        set => SetField(ref _hudWarningText, value);
    }

    public string TemplatesCountText
    {
        get => _templatesCountText;
        set => SetField(ref _templatesCountText, value);
    }

    public SurvivorHudState SelectedTemplateState
    {
        get => _selectedTemplateState;
        set => SetField(ref _selectedTemplateState, value);
    }

    public CaptureBackend SelectedCaptureBackend
    {
        get => _selectedCaptureBackend;
        set
        {
            if (SetField(ref _selectedCaptureBackend, value))
            {
                _config.CaptureBackend = value;
                _configStore.Save(_config);
                _switchableFrameSource.SetBackend(value);
            }
        }
    }

    public string TemplateScoresText
    {
        get => _templateScoresText;
        set => SetField(ref _templateScoresText, value);
    }

    public bool AutoStopOnFirstDown
    {
        get => _autoStopOnFirstDown;
        set
        {
            if (SetField(ref _autoStopOnFirstDown, value))
            {
                _config.AutoStopOnFirstDown = value;
                _configStore.Save(_config);
                _logger.Info($"Автостоп при первом падении: {(value ? "включён" : "выключен")}");
            }
        }
    }

    public bool Topmost
    {
        get => _topmost;
        set
        {
            if (SetField(ref _topmost, value))
            {
                _config.MainWindowOnTop = value;
                _configStore.Save(_config);
                TopmostChanged?.Invoke(value);
            }
        }
    }

    public event Action<bool>? TopmostChanged;

    public bool Autostart
    {
        get => _autostart;
        set
        {
            if (SetField(ref _autostart, value))
            {
                try
                {
                    AutostartService.SetEnabled(value);
                    _config.AutostartWithWindows = value;
                    _configStore.Save(_config);
                }
                catch (Exception ex)
                {
                    _logger.Error("Autostart toggle failed", ex);
                }
            }
        }
    }

    public bool OverlayDragMode
    {
        get => _overlayDragMode;
        set
        {
            if (SetField(ref _overlayDragMode, value))
            {
                Overlay.IsDragMode = value;
                OverlayDragModeChanged?.Invoke(value);
                _logger.Info($"Режим перетаскивания оверлея: {(value ? "включён" : "выключен")}");
            }
        }
    }

    public double OverlayOpacity
    {
        get => _overlayOpacity;
        set
        {
            double clamped = Math.Clamp(value, 0.15, 1.0);
            if (SetField(ref _overlayOpacity, clamped))
            {
                Overlay.Opacity = clamped;
                OverlayOpacityText = $"{clamped * 100:0}%";
                _config.OverlayOpacity = clamped;
                _overlaySaveTimer.Stop();
                _overlaySaveTimer.Start();
            }
        }
    }

    public string OverlayOpacityText
    {
        get => _overlayOpacityText;
        set => SetField(ref _overlayOpacityText, value);
    }

    public bool HasActiveMatch
    {
        get => _hasActiveMatch;
        set => SetField(ref _hasActiveMatch, value);
    }

    public string ActiveMatchSummaryText
    {
        get => _activeMatchSummaryText;
        set => SetField(ref _activeMatchSummaryText, value);
    }

    public ActiveAttemptRow? SelectedActiveAttempt
    {
        get => _selectedActiveAttempt;
        set => SetField(ref _selectedActiveAttempt, value);
    }

    public sealed record AppLogRow(string Timestamp, string Level, string Message, bool IsWarning, bool IsError);

    public ObservableCollection<AppLogRow> AppLogLines { get; } = new();

    public ObservableCollection<LogLineInfo> DebugLogLines { get; } = new();

    public void LoadSettings()
    {
        _topmost = _config.MainWindowOnTop;
        OnPropertyChanged(nameof(Topmost));
        _autostart = AutostartService.IsEnabled();
        OnPropertyChanged(nameof(Autostart));
        _autoStopOnFirstDown = _config.AutoStopOnFirstDown;
        OnPropertyChanged(nameof(AutoStopOnFirstDown));
        _selectedCaptureBackend = _config.CaptureBackend;
        OnPropertyChanged(nameof(SelectedCaptureBackend));

        _overlayOpacity = Math.Clamp(_config.OverlayOpacity, 0.15, 1.0);
        _overlayOpacityText = $"{_overlayOpacity * 100:0}%";
        Overlay.Opacity = _overlayOpacity;
        OnPropertyChanged(nameof(OverlayOpacity));
        OnPropertyChanged(nameof(OverlayOpacityText));
    }

    public void StartPauseToggle()
    {
        if (_timer.State == TimerState.Running)
        {
            _timer.Pause();
            _logger.Info($"Таймер поставлен на паузу ({TimeFormatter.FormatElapsed(_timer.Elapsed)})");
            SystemSounds.Beep.Play();
        }
        else
        {
            bool isFreshMatch = _timer.State is TimerState.Idle or TimerState.Stopped;
            if (isFreshMatch)
            {
                _matchStartedAt = DateTime.UtcNow;
                _hudDetector.ResetTracker();
                if (_matchSession.ActiveMatch is not null)
                {
                    _matchSession.BeginAttempt(_matchStartedAt);
                }
            }

            _timer.Start();
            _logger.Info(isFreshMatch
                ? "Таймер запущен (новый матч)"
                : $"Таймер продолжен ({TimeFormatter.FormatElapsed(_timer.Elapsed)})");
            SystemSounds.Asterisk.Play();
        }
    }

    public void ResetTimer()
    {
        _timer.Reset();
        _hudDetector.ResetTracker();
        if (_matchSession.ActiveMatch is not null)
        {
            _matchSession.DiscardOpenAttempt();
        }
        LastDownText = "—";
        _logger.Info("Таймер сброшен");
    }

    public void StopTimer()
    {
        _timer.Stop();
        if (_matchSession.ActiveMatch is not null && _matchSession.IsAttemptInProgress)
        {
            var saved = _matchSession.RecordCompletedAttempt(_timer.Elapsed, "manual");
            if (saved is not null)
            {
                _logger.Info($"Попытка №{saved.AttemptNumber} сохранена вручную: {TimeFormatter.FormatElapsed(_timer.Elapsed)}");
            }
        }
        _logger.Info($"Матч остановлен ({TimeFormatter.FormatElapsed(_timer.Elapsed)})");
        SystemSounds.Hand.Play();
    }

    public void SaveMatch()
    {
        if (_timer.State == TimerState.Idle)
        {
            return;
        }

        var record = new MatchRecord
        {
            StartedAt = _matchStartedAt == default ? DateTime.UtcNow : _matchStartedAt,
            FirstDownAt = _timer.TimeToFirstDown is TimeSpan t ? _matchStartedAt.Add(t) : null,
            TimeToFirstDownMs = _timer.TimeToFirstDown is TimeSpan ttd ? (long)ttd.TotalMilliseconds : null,
        };

        try
        {
            _repository.Add(record);
            _logger.Info($"Матч сохранён: время до первого падения = {TimeFormatter.FormatMillisecondsOrNull(record.TimeToFirstDownMs)}");
        }
        catch (Exception ex)
        {
            _logger.Error("Не удалось сохранить матч", ex);
        }

        _timer.Reset();
    }

    public void ToggleOverlay() => OverlayToggleRequested?.Invoke();

    public void SetHudRegion(HudRegion region)
    {
        _config.HudRegion = region;
        _configStore.Save(_config);
        HudRegionText = FormatHudRegion(region);
        _hudDetector.UpdateConfiguration(region, _loadedTemplates);
        _logger.Info($"Область HUD сохранена: {HudRegionText}");
        UpdateHudPreviewOnce();
    }

    public void ToggleHudPreview()
    {
        if (IsHudPreviewRunning)
        {
            IsHudPreviewRunning = false;
            CaptureStatusText = "превью выключено";
            _logger.Info("Превью области HUD остановлено");
            return;
        }

        if (_config.HudRegion is not { IsValid: true })
        {
            CaptureStatusText = "сначала выполните калибровку области HUD";
            _logger.Warn("Попытка включить превью HUD без калибровки области");
            return;
        }

        IsHudPreviewRunning = true;
        UpdateHudPreviewOnce();
        _logger.Info("Превью области HUD запущено");
    }

    public void SaveHudTemplate()
    {
        var region = _config.HudRegion;
        if (region is not { IsValid: true })
        {
            CaptureStatusText = "сначала выполните калибровку области HUD";
            _logger.Warn("Не удалось сохранить шаблон: область HUD не откалибрована");
            return;
        }

        var frame = _frameSource.CaptureFrame(region) ?? _lastCapturedFrame;
        if (frame is null)
        {
            CaptureStatusText = _frameSource.StatusWarning ?? "нет кадра для сохранения шаблона";
            _logger.Warn($"Не удалось сохранить шаблон: {CaptureStatusText}");
            return;
        }

        _templateStorage.SaveTemplate(SelectedTemplateState, frame);
        ReloadTemplates();
    }

    public void ReloadTemplates()
    {
        _loadedTemplates = _templateStorage.LoadAll();
        TemplatesCountText = $"шаблонов: {_loadedTemplates.Count}";
        _hudDetector.UpdateConfiguration(_config.HudRegion, _loadedTemplates);
    }

    public void OpenTemplatesFolder()
    {
        try
        {
            _templateStorage.EnsureDirectory();
            Process.Start(new ProcessStartInfo(HudTemplateStorage.TemplatesDirectory)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            _logger.Error("Не удалось открыть папку шаблонов HUD", ex);
        }
    }

    private void UpdateHudPreviewOnce()
    {
        var region = _config.HudRegion;
        if (region is not { IsValid: true })
        {
            CaptureStatusText = "область HUD не откалибрована";
            return;
        }

        var frame = _frameSource.CaptureFrame(region);
        if (frame is null)
        {
            CaptureStatusText = _frameSource.StatusWarning ?? "не удалось захватить кадр";
            return;
        }

        _lastCapturedFrame = frame;
        SetPreviewBitmap(frame);
        CaptureStatusText = $"активно ({frame.Width}×{frame.Height})";
    }

    private void OnHudFrameAnalyzed(HudDetectionResult result, HudFrame? frame, string? warning)
    {
        if (frame is not null)
        {
            _lastCapturedFrame = frame;
        }

        var now = DateTime.UtcNow;
        if ((now - _lastHudUiUpdateUtc).TotalMilliseconds < 100)
        {
            return;
        }

        _lastHudUiUpdateUtc = now;

        _dispatcher.BeginInvoke(() =>
        {
            HudStateText = FormatHudState(result.State);
            HudConfidenceText = result.Confidence > 0 ? $"{result.Confidence * 100:0}%" : "—";
            HudWarningText = warning ?? "";

            if (IsHudPreviewRunning && frame is not null)
            {
                SetPreviewBitmap(frame);
                CaptureStatusText = $"активно ({frame.Width}×{frame.Height})";
            }
            else if (warning is not null)
            {
                CaptureStatusText = warning;
            }

            if (frame is not null && _loadedTemplates.Count > 0 &&
                (now - _lastScoresUpdateUtc).TotalMilliseconds >= 250)
            {
                _lastScoresUpdateUtc = now;
                var scores = _diagnosticMatcher.ScoreAll(frame, _loadedTemplates);
                TemplateScoresText = scores.Count == 0
                    ? "—"
                    : string.Join(" | ", scores.Take(5).Select(s => $"{s.Name}: {s.Score * 100:0}%"));
            }
        });
    }

    private void SetPreviewBitmap(HudFrame frame)
    {
        // PixelFormats.Bgr32 игнорирует альфа-байт от BitBlt (иначе картинка может быть прозрачной).
        var bitmap = BitmapSource.Create(
            frame.Width,
            frame.Height,
            96,
            96,
            PixelFormats.Bgr32,
            null,
            frame.BgraPixels,
            frame.Stride);
        bitmap.Freeze();
        HudPreviewImage = bitmap;
    }

    private static string FormatHudState(SurvivorHudState state) => state switch
    {
        SurvivorHudState.Healthy => "Здоров",
        SurvivorHudState.Injured => "Ранен",
        SurvivorHudState.Dying => "Падение (Dying)",
        SurvivorHudState.Carried => "На плече",
        SurvivorHudState.Hooked => "На крюке",
        _ => "Не определено",
    };

    private static string FormatHudRegion(HudRegion? region) =>
        region is { IsValid: true }
            ? $"X={region.X}, Y={region.Y}, {region.Width}×{region.Height} (экран {region.ReferenceWidth}×{region.ReferenceHeight})"
            : "не задана";

    public void RefreshHotkeyStatus()
    {
        if (Hotkeys is null)
        {
            HotkeyStatusText = "Хоткеи не инициализированы";
            return;
        }

        var lines = Hotkeys.Registrations.Select(r =>
            $"id={r.Id} vk=0x{r.VirtualKey:X2} → {(r.Registered ? "зарегистрирован" : "ЗАНЯТ/ошибка")}");
        HotkeyStatusText = Hotkeys.Registrations.Count == 0
            ? "Хоткеи не зарегистрированы"
            : string.Join(Environment.NewLine, lines);
    }

    private void OnTimerStateChanged(object? sender, EventArgs e)
    {
        RefreshTimerText();
    }

    private void OnDownRecorded(object? sender, DownEvent downEvent)
    {
        _dispatcher.BeginInvoke(() =>
        {
            LastDownText = $"{TimeFormatter.FormatElapsed(_timer.TimeToFirstDown ?? TimeSpan.Zero)} " +
                                       $"(источник: {downEvent.Source}" +
                                       $"{(downEvent.PlayerName is null ? "" : $", игрок: {downEvent.PlayerName}")})";
            _logger.Info($"Зафиксировано первое падение: {LastDownText}");

            if (_matchSession.ActiveMatch is not null && _matchSession.IsAttemptInProgress)
            {
                var duration = _timer.TimeToFirstDown ?? _timer.Elapsed;
                var saved = _matchSession.RecordCompletedAttempt(duration, downEvent.Source);
                if (saved is not null)
                {
                    _logger.Info($"Попытка №{saved.AttemptNumber} сохранена: {TimeFormatter.FormatElapsed(duration)} (источник: {saved.Source})");
                }
            }

            if (AutoStopOnFirstDown && _timer.State == TimerState.Running)
            {
                _timer.Stop();
                _logger.Info($"Таймер автоматически остановлен ({TimeFormatter.FormatElapsed(_timer.Elapsed)})");
            }

            SystemSounds.Exclamation.Play();
        });
    }

    private void OnDetectorDown(object? sender, DownEvent downEvent)
    {
        // Detectors fire on background threads; NotifyDown is lock-free enough
        // for the timer, UI updates happen via DownRecorded/RefreshTimerText.
        _timer.NotifyDown(downEvent);
    }

    private void OnLogLine(LogLineInfo info)
    {
        _dispatcher.BeginInvoke(() =>
        {
            DebugLogLines.Add(info);
            while (DebugLogLines.Count > MaxDebugLogLines)
            {
                DebugLogLines.RemoveAt(0);
            }
        });
    }

    private void OnBinaryDetectedChanged(bool isBinary)
    {
        _dispatcher.BeginInvoke(() =>
        {
            WatcherStatusText = isBinary
                ? "запущен (файл лога игры зашифрован/бинарный — чтение приостановлено)"
                : "запущен";
        });
    }

    private void OnAppLogWritten(AppLogEntry entry)
    {
        _dispatcher.BeginInvoke(() => AddAppLogRow(entry));
    }

    private void AddAppLogRow(AppLogEntry entry)
    {
        AppLogLines.Add(new AppLogRow(
            entry.Timestamp.ToString("HH:mm:ss.fff"),
            FormatLogLevel(entry.Level),
            entry.Message,
            entry.Level == LogLevel.Warn,
            entry.Level == LogLevel.Error));

        while (AppLogLines.Count > MaxAppLogLines)
        {
            AppLogLines.RemoveAt(0);
        }
    }

    private static string FormatLogLevel(LogLevel level) => level switch
    {
        LogLevel.Debug => "Отладка",
        LogLevel.Info => "Инфо",
        LogLevel.Warn => "Предупр.",
        LogLevel.Error => "Ошибка",
        _ => level.ToString(),
    };

    private void RefreshTimerText()
    {
        TimerText = TimeFormatter.FormatElapsed(_timer.Elapsed);
        FirstDownText = _timer.TimeToFirstDown is TimeSpan t
            ? $"Первое падение: {TimeFormatter.FormatElapsed(t)}"
            : "Первое падение: —";
        StatusText = _timer.State switch
        {
            TimerState.Running => "Таймер идёт",
            TimerState.Paused => "Пауза",
            TimerState.Stopped => "Матч остановлен — сохраните",
            _ => "Ожидание",
        };

        string attemptText = _matchSession.ActiveMatch is not null && _matchSession.CurrentAttemptNumber is int num
            ? $"Попытка №{num}"
            : "";
        Overlay.UpdateFrom(_timer.Elapsed, _timer.TimeToFirstDown, StatusText, attemptText);
    }

    private void StartDuelMatch()
    {
        var survivor = _matchSetup.SelectedSurvivor;
        var killerPlayer = _matchSetup.SelectedKillerPlayer;
        var killerCard = _matchSetup.SelectedKillerCard;

        if (survivor is null || killerPlayer is null || killerCard is null)
        {
            ActiveMatchSummaryText = "Сначала выберите игроков и убийцу во вкладке «Матч 1v1»";
            _logger.Warn("Не удалось начать матч 1v1: не выбраны игроки или убийца");
            return;
        }

        try
        {
            var match = _matchSession.StartMatch(survivor.Id, killerPlayer.Id, killerCard.Id);
            _timer.Reset();
            _hudDetector.ResetTracker();
            LastDownText = "—";
            _logger.Info($"Начат матч 1v1 #{match.Id}: {survivor.Nickname} vs {killerPlayer.Nickname} ({killerCard.Name})");
            RefreshActiveMatchUi();
        }
        catch (Exception ex)
        {
            ActiveMatchSummaryText = ex.Message;
            _logger.Warn($"Ошибка запуска матча 1v1: {ex.Message}");
        }
    }

    private void FinishDuelMatch()
    {
        var openElapsed = _timer.State is TimerState.Running or TimerState.Paused ? _timer.Elapsed : (TimeSpan?)null;
        var finished = _matchSession.FinishMatch(openElapsed);
        if (finished is null)
        {
            return;
        }

        _timer.Reset();
        _hudDetector.ResetTracker();
        LastDownText = "—";
        _logger.Info($"Матч 1v1 #{finished.Id} завершён со статусом {finished.Status}");
        RefreshActiveMatchUi();
    }

    private void CycleSelectedAttemptStatus()
    {
        var row = SelectedActiveAttempt;
        if (row is null)
        {
            return;
        }

        row.Model.Status = row.Model.Status switch
        {
            AttemptStatus.Completed => AttemptStatus.Incomplete,
            AttemptStatus.Incomplete => AttemptStatus.Cancelled,
            _ => AttemptStatus.Completed,
        };

        _matchSession.UpdateAttempt(row.Model);
        _logger.Info($"Попытка №{row.Number}: статус изменён на {FormatAttemptStatus(row.Model.Status)}");
    }

    private void DeleteSelectedAttempt()
    {
        var row = SelectedActiveAttempt;
        if (row is null)
        {
            return;
        }

        _matchSession.DeleteAttempt(row.Model.Id);
        _logger.Info($"Удалена попытка №{row.Number}");
    }

    private void RefreshActiveMatchUi()
    {
        var match = _matchSession.ActiveMatch;
        HasActiveMatch = match is not null;

        ActiveAttempts.Clear();

        if (match is null)
        {
            ActiveMatchSummaryText = "Свободный таймер (матч 1v1 не запущен)";
            RefreshTimerText();
            return;
        }

        var attempts = _matchSession.ActiveMatchAttempts;
        var summary = _matchStats.ComputeMatchSummary(match.Id, attempts);
        var survivorName = _matchSetup.Players.FirstOrDefault(p => p.Id == match.SurvivorPlayerId)?.Nickname ?? $"#{match.SurvivorPlayerId}";
        var killerPlayerName = _matchSetup.Players.FirstOrDefault(p => p.Id == match.KillerPlayerId)?.Nickname ?? $"#{match.KillerPlayerId}";
        var killerName = _matchSetup.FilteredKillers.FirstOrDefault(k => k.Id == match.KillerId)?.Name
                         ?? _matchSetup.SelectedKillerCard?.Name
                         ?? $"#{match.KillerId}";

        ActiveMatchSummaryText =
            $"Матч #{match.Id}: {survivorName} vs {killerPlayerName} ({killerName})  •  " +
            $"Попыток: {summary.CompletedAttemptCount}  •  " +
            $"Среднее: {TimeFormatter.FormatDurationOrDash(summary.AverageDurationMs is double a ? (long)Math.Round(a) : null)}  •  " +
            $"Сумма: {TimeFormatter.FormatDurationOrDash(summary.TotalDurationMs)}";

        foreach (var attempt in attempts)
        {
            ActiveAttempts.Add(new ActiveAttemptRow(
                attempt,
                attempt.AttemptNumber,
                TimeFormatter.FormatMillisecondsOrNull(attempt.DurationMs),
                FormatAttemptStatus(attempt.Status),
                attempt.Source));
        }

        RefreshTimerText();
    }

    private static string FormatAttemptStatus(AttemptStatus status) => status switch
    {
        AttemptStatus.Completed => "Завершена",
        AttemptStatus.Incomplete => "Не завершена",
        AttemptStatus.Cancelled => "Отменена",
        _ => status.ToString(),
    };
}
