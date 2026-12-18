# PROJECT CONTEXT — DbDTimer (полный технический контекст)

Этот файл — справочное состояние проекта. Передавай его нейросети вместе
с `AI_INSTRUCTIONS.md` и исходниками.

- **Репозиторий:** https://github.com/Zonexe/DbDTimer.git (публичный, ветка `main`)
- **Локально:** `D:\Папочка с папочками\Projects\DbDTimer`
- **Состояние:** приложение собирается и запускается, 20/20 тестов зелёные.
- **Окружение разработчика:** Windows, dotnet SDK 10.0.401 (рантайма .NET 8 нет,
  поэтому `RollForward=LatestMajor` в App и Tests), git 2.52. Токен GitHub —
  только в Windows Credential Manager, в репозитории его нет.

## Сборка / запуск / тесты

```powershell
dotnet build                          # 0 ошибок, 0 предупреждений
dotnet test src\DbDTimer.Tests        # 20/20 зелёные
dotnet run --project src/DbDTimer.App # запуск приложения
```

## Дерево проекта

```
DbDTimer/
├── DbDTimer.sln
├── .gitignore                 (bin/obj/.vs/*.user/*.db/logs/*.log)
├── README.md                  (полная документация: сборка, хоткеи, ограничения)
├── docs/
│   ├── AI_INSTRUCTIONS.md     (инструкция для нейросети)
│   └── PROJECT_CONTEXT.md     (этот файл)
└── src/
    ├── DbDTimer.Core/         (net8.0, чистая логика, без зависимостей)
    ├── DbDTimer.Infrastructure/ (net8.0-windows, UseWPF, Microsoft.Data.Sqlite 8.0.10)
    ├── DbDTimer.App/          (net8.0-windows, WinExe, UseWPF+UseWindowsForms, DI)
    └── DbDTimer.Tests/        (net8.0, xUnit 2.9.3, RollForward LatestMajor)
```

## Core (DbDTimer.Core) — назначение файлов

| Файл | Назначение |
|---|---|
| `Models/TimerState.cs` | enum Idle/Running/Paused/Stopped |
| `Models/MatchRecord.cs` | Id, StartedAt, FirstDownAt?, TimeToFirstDownMs?, MapName?, KillerName?, Notes? |
| `Models/DownEvent.cs` | DetectedAtUtc, Source="unknown", PlayerName? |
| `Services/ITimerService.cs` | State, Elapsed, TimeToFirstDown, события StateChanged/DownRecorded; Start/Pause/Reset/Stop/NotifyDown |
| `Services/TimerService.cs` | Stopwatch + `_accumulated`; Start: Running→noop, Paused→resume (`_stopwatch.Restart()`), иначе полный сброс; Pause копит время; NotifyDown фиксирует только первый даун |
| `Services/IDownDetector.cs` | DownDetected, StartWatching, StopWatching |
| `Services/ManualDownDetector.cs` | TriggerDown(playerName?) → Source="manual" |
| `Services/CompositeDownDetector.cs` | мержит источники, дедупликация в окне 2 сек (`DeduplicationWindow`) под lock |
| `Services/IStatisticsService.cs` | StatisticsResult: TotalMatches, MatchesWithDown, Average/Median/Min/Max (nullable), ByMap/ByKiller GroupStatistic |
| `Services/StatisticsService.cs` | чистая логика; median при чётном числе — среднее двух средних |
| `Repositories/IMatchRepository.cs` | Add(MatchRecord), GetAll() — синхронные |
| `Events/EventBus.cs` | IEventBus/EventBus, pub/sub по типам с lock; DownDetectedEvent, TimerStoppedEvent |
| `Formatting/TimeFormatter.cs` | FormatElapsed(TimeSpan)→"mm:ss.ff"; FormatMillisecondsOrNull(long?)→"—" при null |

## Infrastructure — назначение файлов

| Файл | Назначение |
|---|---|
| `Configuration/AppConfig.cs` | DownPatternRegex (дефолт `(?i)\b(downed|incapacitated)\b`), PlayerNamePatternRegex?, HotkeyConfig (F8=0x77, F9=0x78, F10=0x79), OverlayVisible, AutostartWithWindows, MainWindowOnTop |
| `Configuration/AppConfigStore.cs` | JSON в `%APPDATA%\DbDTimer\config.json`; Load с дефолтами при отсутствии; Save |
| `Logging/AppLogger.cs` | `%APPDATA%\DbDTimer\logs\app.log`; Debug/Info/Warn/Error; lock; IOException глотается |
| `Native/NativeMethods.cs` | internal static P/Invoke: WM_HOTKEY, GWL_EXSTYLE, WS_EX_LAYERED/TRANSPARENT/TOOLWINDOW/NOACTIVATE, RegisterHotKey/Unregister, Set/GetWindowLongPtr, SetWindowPos, MOD_NOREPEAT |
| `Input/GlobalHotkeyService.cs` | public sealed IDisposable; Ids: IdToggleTimer=1, IdResetTimer=2, IdToggleOverlay=3; ctor(Window, AppLogger) через HwndSource.AddHook(WndProc); Register(id, vk)→bool + записи в Registrations; Dispose снимает всё |
| `Detection/LogFileWatcher.cs` | IDownDetector; путь по умолчанию `%LOCALAPPDATA%\DeadByDaylight\Saved\Logs\DeadByDaylight.log`; FileSystemWatcher + Timer 2 сек; FileStream(FileShare.ReadWrite); детект ротации (length < position → с конца); leftover-буфер для неполных строк; дедуп хэшем (макс 5000); событие LogLineReceived(Line, IsMatch, ReceivedAtUtc) |
| `Overlay/OverlayWindow.xaml(.cs)` | WindowStyle=None, AllowsTransparency, Topmost; в OnSourceInitialized — ex-styles + HWND_TOPMOST; `public ContentControl Host => HostContent;` — контент внедряет App |
| `Persistence/SqliteMatchRepository.cs` | `%APPDATA%\DbDTimer\dbdTimer.db`; CREATE TABLE IF NOT EXISTS Matches(Id INTEGER PK AUTOINCREMENT, StartedAt TEXT, FirstDownAt TEXT NULL, TimeToFirstDownMs INTEGER NULL, MapName/KillerName/Notes TEXT NULL); INSERT параметризованный; GetAll ORDER BY Id DESC |
| `Startup/AutostartService.cs` | HKCU `Software\Microsoft\Windows\CurrentVersion\Run`, имя "DbDTimer"; IsEnabled/SetEnabled(Environment.ProcessPath) |

## App — назначение файлов

| Файл | Назначение |
|---|---|
| `App.xaml` | Без StartupUri; мержит `Themes/DarkTheme.xaml` |
| `App.xaml.cs` | DI-контейнер (Microsoft.Extensions.DependencyInjection), статический `Services`; регистрация: AppConfig/Store/Logger/TimerService/StatisticsService/SqliteMatchRepository/ManualDownDetector/LogFileWatcher + **composite IDownDetector** (logWatcher+manual); окно, оверлей, хоткеи, трей, глобальные обработчики исключений, очистка в OnExit |
| `Themes/DarkTheme.xaml` | Background #0D0D0D, Panel #1A1A1A, Accent #8B0000, AccentLight #B22222, Text #F2F2F2, Muted #9A9A9A, Border #3A3A3A; стили кнопок/табов/CheckBox/DataGrid; LogLineRowStyle (IsMatch→#3A0D0D) |
| `Common/RelayCommand.cs` | ICommand + Action/Func<bool>, CanExecuteChanged через CommandManager.RequerySuggested |
| `ViewModels/ViewModelBase.cs` | INotifyPropertyChanged, OnPropertyChanged([CallerMemberName]), SetField |
| `ViewModels/MainViewModel.cs` | Таймер+дауны+лог+хоткеи+настройки; DispatcherTimer 100ms (DispatcherPriority.Render) → RefreshTimerText + Overlay.UpdateFrom; команды StartPauseToggle/ResetTimer/StopTimer/SaveMatch/SimulateDown/ToggleOverlay/RefreshHotkeys; события OverlayToggleRequested (Action) и TopmostChanged (Action<bool>); `Hotkeys { get; set; }` ставит App |
| `ViewModels/OverlayViewModel.cs` | TimerText/FirstDownText/StatusText; UpdateFrom(TimeSpan, TimeSpan?, string) через TimeFormatter |
| `ViewModels/StatsViewModel.cs` | RefreshCommand; SummaryText/GroupByMapText/GroupByKillerText; RecentMatches (50 последних); MatchRow(Id, StartedAt, TimeToFirstDown, MapName, KillerName) |
| `Views/MainWindow.xaml(.cs)` | TabControl: Таймер (крупный таймер, кнопки, чекбоксы Topmost/Autostart), Статистика (`<views:StatsView/>`), Отладка (симуляция/тест оверлея/статусы/DataGrid DebugLogLines 200 строк) |
| `Views/StatsView.xaml(.cs)` | DataContext = `App.Services.GetRequiredService<StatsViewModel>()` — требует статический App.Services |
| `Views/OverlayView.xaml(.cs)` | Тёмный полупрозрачный Border (#CC0D0D0D), биндинги к OverlayViewModel |

## Tests

- `TimerServiceTests.cs` — 9 тестов (resume-накапливает, сброс, первый даун
  только один раз, последовательность StateChanged [Running,Paused,Running,Stopped],
  пауза при Idle — noop и т.д.).
- `StatisticsServiceTests.cs` — 6 (пусто→null, avg/median/min/max, median чётного
  числа = 250, null-дауны исключены, группировки по count desc, null-имена не группируются).
- `DownDetectorTests.cs` — 5 (manual поднимает, composite пробрасывает start/stop/
  события, дедуп в окне, manual после старта — noop).

## Данные и пути

- `%APPDATA%\DbDTimer\config.json` — конфигурация (создаётся при первом запуске)
- `%APPDATA%\DbDTimer\dbdTimer.db` — SQLite
- `%APPDATA%\DbDTimer\logs\app.log` — лог приложения
- `%LOCALAPPDATA%\DeadByDaylight\Saved\Logs\DeadByDaylight.log` — лог игры

## Git-история (Conventional Commits)

```
26e04ad docs: finalize README with runtime, config and detection notes
41bdffe feat(app): add DI container, tray icon, hotkey wiring and autostart
2283cdc feat(app): wire MainViewModel to TimerService with debug panel and stats views
72e208c feat(app): add shared time formatting, relay command and DBD dark theme
52d8cea feat(infra): add SqliteMatchRepository, AppConfig store, file logger and autostart
1d11e17 feat(detection): add LogFileWatcher with configurable regex, polling and deduplication
940b23d feat(infra): add GlobalHotkeyService and click-through OverlayWindow with Win32 styles
307637d feat(core): add models, TimerService, down detectors, statistics, event bus
27d1451 chore: initialize solution structure
```

## Roadmap / возможные следующие улучшения

1. Уточнить формат лога DBD по данным из вкладки «Отладка» и финализировать
   regex + при желании PlayerNamePatternRegex.
2. Привязка карты/убийцы к матчу (из лога или ручного ввода).
3. Уведомления о завершении матча (звук уже есть при стопе).
4. Экспорт статистики (только по запросу — сейчас осознанно отклонён, YAGNI).
5. Публикация релиза (GitHub Releases) — по запросу.

Не добавляй ничего из roadmap без прямого запроса — это осознанно отложенное
(YAGNI).