using DbDTimer.Core.Models;

namespace DbDTimer.Infrastructure.Configuration;

/// <summary>
/// Application settings persisted as JSON in %APPDATA%\DbDTimer\config.json.
/// The down-detection regex lives here so it can be adapted after manual
/// inspection of real DBD log lines without recompiling.
/// </summary>
public sealed class AppConfig
{
    /// <summary>Regex matched against each new DBD log line to detect a down. Default is a placeholder.</summary>
    public string DownPatternRegex { get; set; } = @"(?i)\b(downed|incapacitated)\b";

    /// <summary>Optional regex capturing the player name from a matched line (group 1).</summary>
    public string? PlayerNamePatternRegex { get; set; }

    /// <summary>Hotkey virtual key codes/names per action. See GlobalHotkeyService for mapping.</summary>
    public HotkeyConfig Hotkeys { get; set; } = new();

    public bool OverlayVisible { get; set; } = true;

    /// <summary>Сохранённая позиция оверлея (левый верхний угол). Null — позиция по умолчанию.</summary>
    public double? OverlayLeft { get; set; }

    public double? OverlayTop { get; set; }

    /// <summary>Прозрачность оверлея (от 0.15 до 1.0).</summary>
    public double OverlayOpacity { get; set; } = 0.85;

    public bool AutostartWithWindows { get; set; }

    public bool MainWindowOnTop { get; set; }

    /// <summary>Автоматически останавливать таймер при подтверждении первого падения (удобно для 1v1).</summary>
    public bool AutoStopOnFirstDown { get; set; } = true;

    /// <summary>Откалиброванная область индикатора состояния выжившего на HUD.</summary>
    public HudRegion? HudRegion { get; set; }

    /// <summary>Настройки частоты, порога уверенности и подтверждения кадров для детектора HUD.</summary>
    public HudDetectionSettings HudDetection { get; set; } = new();

    public CaptureBackend CaptureBackend { get; set; } = CaptureBackend.Dxgi;
}

public sealed class HotkeyConfig
{
    /// <summary>Virtual-key code for start/pause toggle. Default F8.</summary>
    public uint ToggleTimerVk { get; set; } = 0x77; // VK_F8

    /// <summary>Virtual-key code for reset. Default F9.</summary>
    public uint ResetTimerVk { get; set; } = 0x78; // VK_F9

    /// <summary>Virtual-key code for overlay toggle. Default F10.</summary>
    public uint ToggleOverlayVk { get; set; } = 0x79; // VK_F10
}

public enum CaptureBackend
{
    /// <summary>Win32 GDI BitBlt — просто и надёжно для Borderless Windowed и OBS.</summary>
    Gdi,

    /// <summary>DXGI Desktop Duplication — работает и в настоящем Fullscreen без жёлтой рамки.</summary>
    Dxgi,
}
