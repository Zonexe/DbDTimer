using System;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;
using DbDTimer.App.ViewModels;
using DbDTimer.App.Views;
using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;
using DbDTimer.Core.Services;
using DbDTimer.Infrastructure.Capture;
using DbDTimer.Infrastructure.Configuration;
using DbDTimer.Infrastructure.Detection;
using DbDTimer.Infrastructure.Input;
using DbDTimer.Infrastructure.Logging;
using DbDTimer.Infrastructure.Overlay;
using DbDTimer.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace DbDTimer.App;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;
    private MainWindow? _mainWindow;
    private OverlayWindow? _overlayWindow;
    private GlobalHotkeyService? _hotkeys;
    private NotifyIcon? _trayIcon;

    /// <summary>Service provider, used by views for lightweight lookup.</summary>
    public static IServiceProvider Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        var configStore = new AppConfigStore();
        var config = configStore.Load();
        var logger = new AppLogger();
        logger.Info("Приложение запускается");

        _services = new ServiceCollection()
            .AddSingleton(config)
            .AddSingleton(configStore)
            .AddSingleton(logger)
            .AddSingleton<ITimerService, TimerService>()
            .AddSingleton<IStatisticsService, StatisticsService>()
            .AddSingleton<IMatchRepository>(_ => new SqliteMatchRepository())
            .AddSingleton<IMatchStatisticsService, MatchStatisticsService>()
            .AddSingleton(sp => new DuelDatabase(sp.GetRequiredService<AppLogger>()))
            .AddSingleton<IPlayerRepository, SqlitePlayerRepository>()
            .AddSingleton<IKillerRepository, SqliteKillerRepository>()
            .AddSingleton<IDuelMatchRepository, SqliteDuelMatchRepository>()
            .AddSingleton<IAttemptRepository, SqliteAttemptRepository>()
            .AddSingleton<MatchSessionService>()
            .AddSingleton<ManualDownDetector>()
            .AddSingleton<LogFileWatcher>()
            .AddSingleton<SwitchableFrameSource>()
            .AddSingleton<IFrameSource>(sp => sp.GetRequiredService<SwitchableFrameSource>())
            .AddSingleton<ITemplateMatcher, NormalizedTemplateMatcher>()
            .AddSingleton<HudTemplateStorage>()
            .AddSingleton<HudDownDetector>(sp => new HudDownDetector(
                sp.GetRequiredService<IFrameSource>(),
                sp.GetRequiredService<ITemplateMatcher>(),
                sp.GetRequiredService<AppConfig>().HudDetection))
            // Единый объединённый источник падений с дедупликацией между HUD, логом и ручной симуляцией.
            .AddSingleton<IDownDetector>(sp => new CompositeDownDetector(new IDownDetector[]
            {
                sp.GetRequiredService<HudDownDetector>(),
                sp.GetRequiredService<LogFileWatcher>(),
                sp.GetRequiredService<ManualDownDetector>(),
            }))
            .AddSingleton<OverlayViewModel>()
            .AddSingleton<StatsViewModel>()
            .AddSingleton<MatchHistoryViewModel>()
            .AddSingleton<PlayerStatsViewModel>()
            .AddSingleton<MatchSetupViewModel>()
            .AddSingleton<MainViewModel>()
            .BuildServiceProvider();
        Services = _services;

        _ = _services.GetRequiredService<DuelDatabase>();

        var mainVm = _services.GetRequiredService<MainViewModel>();
        mainVm.LoadSettings();
        mainVm.TopmostChanged += topmost =>
        {
            if (_mainWindow is not null)
            {
                _mainWindow.Topmost = topmost;
            }
        };
        mainVm.CalibrateHudRequested += () =>
        {
            if (_mainWindow is null)
            {
                return;
            }

            bool wasVisible = _mainWindow.Visibility == Visibility.Visible;
            if (wasVisible)
            {
                _mainWindow.Hide();
            }

            try
            {
                var calibration = new CalibrationWindow();
                if (calibration.ShowDialog() == true && calibration.SelectedRegion is not null)
                {
                    mainVm.SetHudRegion(calibration.SelectedRegion);
                }
            }
            finally
            {
                if (wasVisible)
                {
                    _mainWindow.Show();
                    _mainWindow.Activate();
                }
            }
        };

        _mainWindow = new MainWindow { DataContext = mainVm };
        _mainWindow.Closed += (_, _) => Shutdown();
        _mainWindow.Show();

        SetupOverlay(mainVm, config, logger);
        SetupHotkeys(mainVm, config, logger);
        SetupTrayIcon(mainVm);

        mainVm.RefreshHotkeyStatus();
    }

    private void SetupOverlay(MainViewModel mainVm, AppConfig config, AppLogger logger)
    {
        var overlayVm = _services!.GetRequiredService<OverlayViewModel>();
        var configStore = _services!.GetRequiredService<AppConfigStore>();

        overlayVm.Opacity = Math.Clamp(config.OverlayOpacity, 0.15, 1.0);

        _overlayWindow = new OverlayWindow();
        _overlayWindow.Host.Content = new OverlayView { DataContext = overlayVm };

        // Проверяем, попадает ли сохранённая позиция в текущий виртуальный экран (защита при отключении 2-го монитора).
        bool isOnScreen =
            config.OverlayLeft is double savedLeft &&
            config.OverlayTop is double savedTop &&
            savedLeft >= SystemParameters.VirtualScreenLeft - 40 &&
            savedLeft <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 40 &&
            savedTop >= SystemParameters.VirtualScreenTop - 20 &&
            savedTop <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 20;

        if (isOnScreen)
        {
            _overlayWindow.Left = config.OverlayLeft!.Value;
            _overlayWindow.Top = config.OverlayTop!.Value;
        }
        else
        {
            _overlayWindow.Left = 20;
            _overlayWindow.Top = 20;
        }

        _overlayWindow.PositionChanged += (left, top) =>
        {
            config.OverlayLeft = left;
            config.OverlayTop = top;
            configStore.Save(config);
            logger.Info($"Позиция оверлея сохранена: X={left:0}, Y={top:0}");
        };

        mainVm.OverlayDragModeChanged += enabled =>
        {
            if (_overlayWindow is null)
            {
                return;
            }

            if (enabled && !_overlayWindow.IsVisible)
            {
                _overlayWindow.Show();
                config.OverlayVisible = true;
                configStore.Save(config);
            }

            _overlayWindow.SetClickThrough(!enabled);
        };

        mainVm.OverlayResetPositionRequested += () =>
        {
            if (_overlayWindow is null)
            {
                return;
            }

            _overlayWindow.Left = 20;
            _overlayWindow.Top = 20;
            config.OverlayLeft = 20;
            config.OverlayTop = 20;
            configStore.Save(config);
            logger.Info("Позиция оверлея сброшена: X=20, Y=20");
        };

        mainVm.OverlayToggleRequested += () =>
        {
            if (_overlayWindow is null)
            {
                return;
            }

            if (_overlayWindow.IsVisible)
            {
                mainVm.OverlayDragMode = false;
                _overlayWindow.Hide();
                config.OverlayVisible = false;
            }
            else
            {
                _overlayWindow.Show();
                config.OverlayVisible = true;
            }

            configStore.Save(config);
            logger.Info($"Оверлей переключён: {(_overlayWindow.IsVisible ? "показан" : "скрыт")}");
        };

        if (config.OverlayVisible)
        {
            _overlayWindow.Show();
        }
    }

    private void SetupHotkeys(MainViewModel mainVm, AppConfig config, AppLogger logger)
    {
        _hotkeys = new GlobalHotkeyService(_mainWindow!, logger);
        mainVm.Hotkeys = _hotkeys;

        bool toggleOk = _hotkeys.Register(GlobalHotkeyService.IdToggleTimer, config.Hotkeys.ToggleTimerVk);
        bool resetOk = _hotkeys.Register(GlobalHotkeyService.IdResetTimer, config.Hotkeys.ResetTimerVk);
        bool overlayOk = _hotkeys.Register(GlobalHotkeyService.IdToggleOverlay, config.Hotkeys.ToggleOverlayVk);

        _hotkeys.HotkeyPressed += id => Dispatcher.Invoke(() =>
        {
            switch (id)
            {
                case GlobalHotkeyService.IdToggleTimer:
                    mainVm.StartPauseToggle();
                    break;
                case GlobalHotkeyService.IdResetTimer:
                    mainVm.ResetTimer();
                    break;
                case GlobalHotkeyService.IdToggleOverlay:
                    mainVm.ToggleOverlay();
                    break;
            }
        });

        mainVm.RefreshHotkeyStatus();

        if (!toggleOk || !resetOk || !overlayOk)
        {
            var failed = string.Join(", ", new[]
            {
                (!toggleOk ? "F8" : null),
                (!resetOk ? "F9" : null),
                (!overlayOk ? "F10" : null),
            }.Where(k => k is not null));

            System.Windows.MessageBox.Show(
                _mainWindow!,
                $"Не удалось зарегистрировать хоткеи: {failed}. " +
                "Вероятно, комбинация занята другим приложением — освободите её или измените в config.json.",
                "DbDTimer", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SetupTrayIcon(MainViewModel mainVm)
    {
        var menu = new ContextMenuStrip();

        menu.Items.Add("Показать / Скрыть", null, (_, _) => Dispatcher.Invoke(() =>
        {
            if (_mainWindow is null)
            {
                return;
            }

            bool visible = _mainWindow.Visibility == Visibility.Visible;
            _mainWindow.Visibility = visible ? Visibility.Hidden : Visibility.Visible;
            if (!visible)
            {
                _mainWindow.Activate();
            }
        }));

        menu.Items.Add("Старт / Пауза", null, (_, _) => Dispatcher.Invoke(mainVm.StartPauseToggle));

        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add("Выход", null, (_, _) => Dispatcher.Invoke(() =>
        {
            DisposeTray();
            Shutdown();
        }));

        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Visible = true,
            Text = "DbDTimer",
            ContextMenuStrip = menu,
        };

        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(() =>
        {
            if (_mainWindow is not null)
            {
                _mainWindow.Visibility = Visibility.Visible;
                _mainWindow.Activate();
            }
        });
    }

    private void DisposeTray()
    {
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DisposeTray();
        _hotkeys?.Dispose();
        _services?.GetRequiredService<HudDownDetector>().Dispose();
        _services?.GetRequiredService<LogFileWatcher>().Dispose();
        _services?.GetRequiredService<IFrameSource>().Dispose();
        _services?.GetRequiredService<AppLogger>().Info("Application exiting");
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _services?.GetRequiredService<AppLogger>().Error("Unhandled dispatcher exception", e.Exception);
        System.Windows.MessageBox.Show(
            _mainWindow,
            $"Непредвиденная ошибка: {e.Exception.Message}",
            "DbDTimer", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        _services?.GetRequiredService<AppLogger>()
            .Error("Unhandled domain exception", e.ExceptionObject as Exception);
    }
}
