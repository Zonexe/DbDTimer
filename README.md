# DbDTimer

A Windows desktop timer for **Dead by Daylight** that measures the time from
match start until the **first survivor down**. It also keeps a local history of
matches and shows statistics (average, median, min/max, distribution by map /
killer).

## Features

- Millisecond-precision timer (Start / Pause / Reset, hotkey-driven).
- Automatic down detection via the DBD log file (`LogFileWatcher` with a
  configurable regex) plus a manual detector for debugging.
- Click-through overlay on top of the game (Win32 styles: `WS_EX_LAYERED |
  WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`).
- Global hotkeys via `RegisterHotKey` (no keyboard/mouse hooks).
- Match history in SQLite (`%APPDATA%\DbDTimer\dbdTimer.db`).
- Statistics view and a Debug panel (log viewer, manual down trigger, hotkey
  status, overlay toggle).
- Tray icon, optional autostart with Windows, optional topmost main window.

## Requirements

- Windows 10/11, x64.
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) to build.
- The projects target `net8.0-windows` with `RollForward=LatestMajor`, so the
  app also runs on newer installed runtimes (e.g. .NET 10) when the .NET 8
  runtime is not installed.

## Build

```powershell
dotnet build
```

## Run

```powershell
dotnet run --project src/DbDTimer.App
```

## Test

```powershell
dotnet test
```

## Default hotkeys

| Key  | Action                     |
|------|----------------------------|
| F8   | Start / Pause (toggle)     |
| F9   | Reset timer                |
| F10  | Show / hide overlay        |

Hotkeys, the down-detection regex, overlay settings and autostart are
configured in `%APPDATA%\DbDTimer\config.json` (created on first run).
The match database is `%APPDATA%\DbDTimer\dbdTimer.db`, logs are written to
`%APPDATA%\DbDTimer\logs\app.log`.

To adapt down detection to the real DBD log format, edit
`DownPatternRegex` (and optionally `PlayerNamePatternRegex`) in `config.json`;
all new log lines are visible in the Debug tab so the pattern can be verified
against real lines without recompiling.

## Important limitations

- **Overlay and exclusive fullscreen**: the overlay is a normal window, so in
  *exclusive fullscreen* mode it will not be visible. Run Dead by Daylight in
  **Borderless Windowed** mode (a platform limitation, not a bug).
- **Log format**: the exact DBD log line format is not officially documented.
  `LogFileWatcher` uses a configurable regex (see `config.json`); all watched
  log lines are shown in the Debug panel so the pattern can be adjusted after
  manual inspection. If the log does not identify which player was downed, the
  watcher cannot filter by the local player — this limitation is documented
  here intentionally.
- **Anticheat**: the app only reads a log file and draws overlay windows. It
  does not touch the game process (no memory reads, no input injection), so it
  is safe with anticheat.

## Dependencies

- `Microsoft.Extensions.DependencyInjection` — DI container.
- `Microsoft.Data.Sqlite` — lightweight SQLite access (chosen over EF Core to
  keep the dependency footprint minimal, per KISS/YAGNI).
- `xUnit` — unit tests for Core logic.
- Windows Forms (built-in) — tray icon only.