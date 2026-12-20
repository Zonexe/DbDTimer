using DbDTimer.Core.Models;
using DbDTimer.Core.Services;
using DbDTimer.Infrastructure.Configuration;
using DbDTimer.Infrastructure.Logging;

namespace DbDTimer.Infrastructure.Capture;

/// <summary>
/// Позволяет переключать движок захвата (DXGI ↔ GDI) на лету и автоматически
/// откатывается на GDI, если DXGI временно недоступен.
/// </summary>
public sealed class SwitchableFrameSource : IFrameSource
{
    private readonly ScreenRegionFrameSource _gdiSource;
    private readonly DxgiDesktopDuplicationFrameSource _dxgiSource;
    private readonly AppLogger _logger;
    private CaptureBackend _backend;
    private bool _fallbackLogged;

    public SwitchableFrameSource(AppConfig config, AppLogger logger)
    {
        _logger = logger;
        _backend = config.CaptureBackend;
        _gdiSource = new ScreenRegionFrameSource();
        _dxgiSource = new DxgiDesktopDuplicationFrameSource(logger);
    }

    public CaptureBackend Backend => _backend;

    public string Name => _backend == CaptureBackend.Dxgi ? _dxgiSource.Name : _gdiSource.Name;

    public bool IsAvailable { get; private set; }

    public string? StatusWarning { get; private set; }

    public void SetBackend(CaptureBackend backend)
    {
        if (_backend == backend)
        {
            return;
        }

        _backend = backend;
        _fallbackLogged = false;
        _logger.Info($"Режим захвата HUD переключён: {backend}");
    }

    public HudFrame? CaptureFrame(HudRegion region)
    {
        if (_backend == CaptureBackend.Gdi)
        {
            var gdiFrame = _gdiSource.CaptureFrame(region);
            IsAvailable = _gdiSource.IsAvailable;
            StatusWarning = _gdiSource.StatusWarning;
            return gdiFrame;
        }

        var dxgiFrame = _dxgiSource.CaptureFrame(region);
        if (dxgiFrame is not null)
        {
            _fallbackLogged = false;
            IsAvailable = _dxgiSource.IsAvailable;
            StatusWarning = _dxgiSource.StatusWarning;
            return dxgiFrame;
        }

        // Если DXGI не смог инициализироваться — мягко падаем на GDI, чтобы таймер не остался слепым.
        var fallbackFrame = _gdiSource.CaptureFrame(region);
        if (fallbackFrame is not null)
        {
            if (!_fallbackLogged)
            {
                _fallbackLogged = true;
                _logger.Warn($"DXGI не вернул кадр ({_dxgiSource.StatusWarning}) — временно используется GDI.");
            }

            IsAvailable = true;
            StatusWarning = $"GDI (резерв, DXGI: {_dxgiSource.StatusWarning})";
            return fallbackFrame;
        }

        IsAvailable = false;
        StatusWarning = _dxgiSource.StatusWarning ?? _gdiSource.StatusWarning;
        return null;
    }

    public void Dispose()
    {
        _dxgiSource.Dispose();
        _gdiSource.Dispose();
    }
}
