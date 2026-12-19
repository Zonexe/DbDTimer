using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>Источник кадров области HUD (окно игры, проектор/превью OBS и т.п.).</summary>
public interface IFrameSource : IDisposable
{
    string Name { get; }

    bool IsAvailable { get; }

    /// <summary>Описание проблемы с источником (потеря кадра, смена разрешения, не задана область) или null.</summary>
    string? StatusWarning { get; }

    HudFrame? CaptureFrame(HudRegion region);
}
