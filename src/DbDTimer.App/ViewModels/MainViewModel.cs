using System.Collections.ObjectModel;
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
    private readonly IDownDetector _downSource;
    private readonly AppConfig _config;
    private readonly AppConfigStore _configStore;
    private readonly AppLogger _logger;
    private readonly Dispatcher _dispatcher;

    private readonly DispatcherTimer _uiTimer;
    private readonly DispatcherTimer _previewTimer;
    private DateTime _matchStartedAt;

    public MainViewModel(
        ITimerService timer,
        IMatchRepository repository,
        ManualDownDetector manualDetector,
        LogFileWatcher logWatcher,
        IFrameSource frameSource,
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
        RefreshHotkeysCommand = new RelayCommand(RefreshHotkeyStatus);
        CalibrateHudCommand = new RelayCommand(() => CalibrateHudRequested?.Invoke());
        ToggleHudPreviewCommand = new RelayCommand(ToggleHudPreview);

        _timer.StateChanged += OnTimerStateChanged;
        _timer.DownRecorded += OnDownRecorded;
        // A single composite source (log + manual) keeps deduplication in one place.
        downSource.DownDetected += OnDetectorDown;
        _logWatcher.LogLineReceived += OnLogLine;
        _logWatcher.BinaryDetectedChanged += OnBinaryDetectedChanged;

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

        _previewTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(100),
        };
        _previewTimer.Tick += (_, _) => UpdateHudPreview();
        HudRegionText = FormatHudRegion(_config.HudRegion);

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

    /// <summary>Вызывается, когда нужно открыть окно калибровки области HUD.</summary>
    public event Action? CalibrateHudRequested;

    /// <summary>Set by the App after the main window handle exists.</summary>
    public GlobalHotkeyService? Hotkeys { get; set; }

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
    private bool _topmost;
    private bool _autostart;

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

    public sealed record AppLogRow(string Timestamp, string Level, string Message, bool IsWarning, bool IsError);

    public ObservableCollection<AppLogRow> AppLogLines { get; } = new();

    public ObservableCollection<LogLineInfo> DebugLogLines { get; } = new();

    public void LoadSettings()
    {
        _topmost = _config.MainWindowOnTop;
        OnPropertyChanged(nameof(Topmost));
        _autostart = AutostartService.IsEnabled();
        OnPropertyChanged(nameof(Autostart));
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
        LastDownText = "—";
        _logger.Info("Таймер сброшен");
    }

    public void StopTimer()
    {
        _timer.Stop();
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
        _logger.Info($"Область HUD сохранена: {HudRegionText}");
        UpdateHudPreview();
    }

    public void ToggleHudPreview()
    {
        if (IsHudPreviewRunning)
        {
            _previewTimer.Stop();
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
        UpdateHudPreview();
        _previewTimer.Start();
        _logger.Info("Превью области HUD запущено");
    }

    private void UpdateHudPreview()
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
        CaptureStatusText = $"активно ({frame.Width}×{frame.Height})";
    }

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

        Overlay.UpdateFrom(_timer.Elapsed, _timer.TimeToFirstDown, StatusText);
    }
}
