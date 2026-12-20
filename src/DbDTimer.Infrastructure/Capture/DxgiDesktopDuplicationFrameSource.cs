using System.Runtime.InteropServices;
using DbDTimer.Core.Models;
using DbDTimer.Core.Services;
using DbDTimer.Infrastructure.Logging;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DbDTimer.Infrastructure.Capture;

/// <summary>
/// Захват экрана через DXGI Desktop Duplication (Vortice.Direct3D11).
/// Работает в настоящем Fullscreen на Windows 10 (19045) без жёлтой рамки
/// и не вмешивается в процесс игры (безопасно для EAC).
/// </summary>
public sealed class DxgiDesktopDuplicationFrameSource : IFrameSource
{
    private static readonly FeatureLevel[] FeatureLevels =
    {
        FeatureLevel.Level_11_1,
        FeatureLevel.Level_11_0,
        FeatureLevel.Level_10_1,
        FeatureLevel.Level_10_0,
    };

    private readonly AppLogger _logger;
    private readonly object _lock = new();

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDXGIOutputDuplication? _duplication;
    private ID3D11Texture2D? _stagingTexture;
    private int _outputLeft;
    private int _outputTop;
    private int _outputRight;
    private int _outputBottom;
    private int _stagingWidth;
    private int _stagingHeight;
    private Format _stagingFormat;
    private HudRegion? _lastRegion;
    private HudFrame? _lastFrame;
    private bool _disposed;

    public DxgiDesktopDuplicationFrameSource(AppLogger logger)
    {
        _logger = logger;
    }

    public string Name => "DXGI Desktop Duplication (Fullscreen)";

    public bool IsAvailable { get; private set; }

    public string? StatusWarning { get; private set; }

    public HudFrame? CaptureFrame(HudRegion region)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                IsAvailable = false;
                StatusWarning = "Источник DXGI остановлен.";
                return null;
            }

            if (!region.IsValid)
            {
                IsAvailable = false;
                StatusWarning = "Область HUD не откалибрована.";
                return null;
            }

            if (_lastRegion != region)
            {
                _lastRegion = region;
                _lastFrame = null;

                // Если область переехала на другой монитор — пересоздаём дупликацию.
                if (_duplication is not null && !OutputContainsCenter(region))
                {
                    ReleaseDuplication();
                }
            }

            if (!EnsureDuplication(region))
            {
                IsAvailable = false;
                return null;
            }

            IDXGIResource? desktopResource = null;
            bool frameAcquired = false;

            try
            {
                var acquireResult = _duplication!.AcquireNextFrame(0, out _, out desktopResource);
                if (acquireResult == Vortice.DXGI.ResultCode.WaitTimeout)
                {
                    // Новый кадр ещё не отрисовался — возвращаем последний валидный.
                    IsAvailable = _lastFrame is not null;
                    StatusWarning = _lastFrame is null ? "Ожидание первого кадра DXGI..." : null;
                    return _lastFrame;
                }

                if (acquireResult == Vortice.DXGI.ResultCode.AccessLost ||
                    acquireResult == Vortice.DXGI.ResultCode.InvalidCall ||
                    acquireResult == Vortice.DXGI.ResultCode.DeviceRemoved)
                {
                    ReleaseDuplication();
                    IsAvailable = false;
                    StatusWarning = "Сессия DXGI потеряна — выполняется переподключение.";
                    return _lastFrame;
                }

                acquireResult.CheckError();
                frameAcquired = true;

                if (desktopResource is null)
                {
                    return _lastFrame;
                }

                using var desktopTexture = desktopResource.QueryInterface<ID3D11Texture2D>();
                var desc = desktopTexture.Description;

                if (desc.Format is not (Format.B8G8R8A8_UNorm or Format.B8G8R8X8_UNorm))
                {
                    IsAvailable = false;
                    StatusWarning = $"Неподдерживаемый формат экрана DXGI: {desc.Format} (ожидается BGRA/BGRX).";
                    return null;
                }

                EnsureStagingTexture(desc);
                _context!.CopyResource(_stagingTexture!, desktopTexture);

                var mapped = _context.Map(_stagingTexture!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
                try
                {
                    var cropped = CropMappedBuffer(
                        mapped.DataPointer,
                        (int)mapped.RowPitch,
                        (int)desc.Width,
                        (int)desc.Height,
                        region);

                    if (cropped is null)
                    {
                        IsAvailable = false;
                        StatusWarning = "Область HUD выходит за пределы выбранного монитора — повторите калибровку.";
                        return null;
                    }

                    _lastFrame = cropped;
                    IsAvailable = true;
                    StatusWarning = null;
                    return cropped;
                }
                finally
                {
                    _context.Unmap(_stagingTexture!, 0);
                }
            }
            catch (SharpGenException ex)
            {
                _logger.Warn($"Ошибка DXGI при захвате кадра: {ex.Message}");
                ReleaseDuplication();
                IsAvailable = false;
                StatusWarning = $"Ошибка DXGI: {ex.Message}";
                return null;
            }
            finally
            {
                desktopResource?.Dispose();
                if (frameAcquired && _duplication is not null)
                {
                    try
                    {
                        _duplication.ReleaseFrame();
                    }
                    catch (SharpGenException)
                    {
                        ReleaseDuplication();
                    }
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            ReleaseDuplication();
            _disposed = true;
        }
    }

    private bool EnsureDuplication(HudRegion region)
    {
        if (_duplication is not null && _device is not null && _context is not null)
        {
            return true;
        }

        ReleaseDuplication();

        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();

            int centerX = region.X + (region.Width / 2);
            int centerY = region.Y + (region.Height / 2);

            IDXGIAdapter1? chosenAdapter = null;
            IDXGIOutput? chosenOutput = null;

            for (uint adapterIndex = 0; factory.EnumAdapters1(adapterIndex, out var adapter).Success; adapterIndex++)
            {
                bool keepAdapter = false;
                for (uint outputIndex = 0; adapter.EnumOutputs(outputIndex, out var output).Success; outputIndex++)
                {
                    var rect = output.Description.DesktopCoordinates;
                    bool containsCenter =
                        centerX >= rect.Left &&
                        centerX < rect.Right &&
                        centerY >= rect.Top &&
                        centerY < rect.Bottom;

                    if (chosenOutput is null || containsCenter)
                    {
                        chosenOutput?.Dispose();
                        chosenOutput = output;

                        if (chosenAdapter is not null && chosenAdapter != adapter)
                        {
                            chosenAdapter.Dispose();
                        }

                        chosenAdapter = adapter;
                        keepAdapter = true;

                        if (containsCenter)
                        {
                            break;
                        }
                    }
                    else
                    {
                        output.Dispose();
                    }
                }

                if (!keepAdapter)
                {
                    adapter.Dispose();
                }

                if (chosenOutput is not null)
                {
                    var chosenRect = chosenOutput.Description.DesktopCoordinates;
                    if (centerX >= chosenRect.Left && centerX < chosenRect.Right &&
                        centerY >= chosenRect.Top && centerY < chosenRect.Bottom)
                    {
                        break;
                    }
                }
            }

            if (chosenAdapter is null || chosenOutput is null)
            {
                chosenOutput?.Dispose();
                chosenAdapter?.Dispose();
                StatusWarning = "Не найден подходящий монитор для DXGI Desktop Duplication.";
                return false;
            }

            try
            {
                var bounds = chosenOutput.Description.DesktopCoordinates;
                _outputLeft = bounds.Left;
                _outputTop = bounds.Top;
                _outputRight = bounds.Right;
                _outputBottom = bounds.Bottom;

                D3D11.D3D11CreateDevice(
                    chosenAdapter,
                    DriverType.Unknown,
                    DeviceCreationFlags.None,
                    FeatureLevels,
                    out _device,
                    out _context).CheckError();

                using var output1 = chosenOutput.QueryInterface<IDXGIOutput1>();
                _duplication = output1.DuplicateOutput(_device);

                _logger.Info($"DXGI Desktop Duplication подключён к монитору ({bounds.Left},{bounds.Top} → {bounds.Right},{bounds.Bottom})");
                return true;
            }
            finally
            {
                chosenOutput.Dispose();
                chosenAdapter.Dispose();
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Не удалось инициализировать DXGI Desktop Duplication: {ex.Message}");
            StatusWarning = $"DXGI недоступен: {ex.Message}";
            ReleaseDuplication();
            return false;
        }
    }

    private void EnsureStagingTexture(Texture2DDescription desktopDesc)
    {
        if (_stagingTexture is not null &&
            _stagingWidth == (int)desktopDesc.Width &&
            _stagingHeight == (int)desktopDesc.Height &&
            _stagingFormat == desktopDesc.Format)
        {
            return;
        }

        _stagingTexture?.Dispose();

        var stagingDesc = new Texture2DDescription
        {
            Width = desktopDesc.Width,
            Height = desktopDesc.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = desktopDesc.Format,
            SampleDescription = SampleDescription.Default,
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read,
        };

        _stagingTexture = _device!.CreateTexture2D(stagingDesc);
        _stagingWidth = (int)desktopDesc.Width;
        _stagingHeight = (int)desktopDesc.Height;
        _stagingFormat = desktopDesc.Format;
    }

    private HudFrame? CropMappedBuffer(
        IntPtr dataPointer,
        int rowPitch,
        int textureWidth,
        int textureHeight,
        HudRegion region)
    {
        int localX = region.X - _outputLeft;
        int localY = region.Y - _outputTop;

        if (localX < 0 || localY < 0 || localX + region.Width > textureWidth || localY + region.Height > textureHeight)
        {
            return null;
        }

        int stride = region.Width * 4;
        var pixels = new byte[stride * region.Height];

        for (int y = 0; y < region.Height; y++)
        {
            IntPtr srcRow = IntPtr.Add(dataPointer, ((localY + y) * rowPitch) + (localX * 4));
            Marshal.Copy(srcRow, pixels, y * stride, stride);
        }

        return new HudFrame(region.Width, region.Height, stride, pixels);
    }

    private bool OutputContainsCenter(HudRegion region)
    {
        int centerX = region.X + (region.Width / 2);
        int centerY = region.Y + (region.Height / 2);
        return centerX >= _outputLeft &&
               centerX < _outputRight &&
               centerY >= _outputTop &&
               centerY < _outputBottom;
    }

    private void ReleaseDuplication()
    {
        _stagingTexture?.Dispose();
        _stagingTexture = null;
        _stagingWidth = 0;
        _stagingHeight = 0;

        _duplication?.Dispose();
        _duplication = null;

        _context?.Dispose();
        _context = null;

        _device?.Dispose();
        _device = null;
    }
}
