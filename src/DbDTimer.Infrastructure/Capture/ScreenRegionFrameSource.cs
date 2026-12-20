using System.Runtime.InteropServices;
using DbDTimer.Core.Models;
using DbDTimer.Core.Services;
using DbDTimer.Infrastructure.Native;

namespace DbDTimer.Infrastructure.Capture;

/// <summary>
/// Захватывает заданную прямоугольную область экрана через Win32 GDI (BitBlt + GetDIBits).
/// Работает и для окна Dead by Daylight (Borderless Windowed), и для оконного проектора/превью OBS.
/// </summary>
public sealed class ScreenRegionFrameSource : IFrameSource
{
    private readonly object _lock = new();
    private IntPtr _memoryDc;
    private IntPtr _bitmap;
    private IntPtr _oldBitmap;
    private int _cachedWidth;
    private int _cachedHeight;
    private bool _disposed;

    public string Name => "Область экрана (игра / OBS)";

    public bool IsAvailable { get; private set; }

    public string? StatusWarning { get; private set; }

    /// <summary>Возвращает текущие границы виртуального экрана (с учётом нескольких мониторов).</summary>
    public static (int Left, int Top, int Width, int Height) GetVirtualScreenBounds() =>
        (NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN),
         NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN),
         NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
         NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN));

    /// <summary>Возвращает текущий физический размер виртуального экрана.</summary>
    public static (int Width, int Height) GetVirtualScreenSize()
    {
        var (_, _, width, height) = GetVirtualScreenBounds();
        return (width, height);
    }

    public HudFrame? CaptureFrame(HudRegion region)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                IsAvailable = false;
                StatusWarning = "Источник захвата остановлен.";
                return null;
            }

            if (!region.IsValid)
            {
                IsAvailable = false;
                StatusWarning = "Область HUD не откалибрована.";
                return null;
            }

            var (screenLeft, screenTop, screenWidth, screenHeight) = GetVirtualScreenBounds();
            bool outOfBounds =
                region.X < screenLeft ||
                region.Y < screenTop ||
                region.X + region.Width > screenLeft + screenWidth ||
                region.Y + region.Height > screenTop + screenHeight;

            if (outOfBounds)
            {
                IsAvailable = false;
                StatusWarning = $"Область HUD ({region.X},{region.Y} {region.Width}×{region.Height}) вышла за границы экрана ({screenWidth}×{screenHeight}) — повторите калибровку.";
                return null;
            }

            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
            {
                IsAvailable = false;
                StatusWarning = "Не удалось получить контекст экрана (GetDC).";
                return null;
            }

            try
            {
                if (!EnsureBuffers(screenDc, region.Width, region.Height))
                {
                    IsAvailable = false;
                    StatusWarning = "Не удалось подготовить буфер захвата экрана.";
                    return null;
                }

                bool copied = NativeMethods.BitBlt(
                    _memoryDc,
                    0,
                    0,
                    region.Width,
                    region.Height,
                    screenDc,
                    region.X,
                    region.Y,
                    NativeMethods.SRCCOPY);

                if (!copied)
                {
                    IsAvailable = false;
                    StatusWarning = "Не удалось захватить область экрана (BitBlt).";
                    return null;
                }

                int stride = region.Width * 4;
                var pixels = new byte[stride * region.Height];
                var bitmapInfo = new NativeMethods.BITMAPINFO
                {
                    bmiHeader = new NativeMethods.BITMAPINFOHEADER
                    {
                        biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                        biWidth = region.Width,
                        biHeight = -region.Height, // отрицательная высота = строки сверху вниз
                        biPlanes = 1,
                        biBitCount = 32,
                        biCompression = 0, // BI_RGB
                    },
                };

                int scanLines = NativeMethods.GetDIBits(
                    _memoryDc,
                    _bitmap,
                    0,
                    (uint)region.Height,
                    pixels,
                    ref bitmapInfo,
                    NativeMethods.DIB_RGB_COLORS);

                if (scanLines == 0)
                {
                    IsAvailable = false;
                    StatusWarning = "Не удалось прочитать пиксели области экрана (GetDIBits).";
                    return null;
                }

                IsAvailable = true;
                StatusWarning = null;
                return new HudFrame(region.Width, region.Height, stride, pixels);
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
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

            ReleaseBuffers();
            _disposed = true;
        }
    }

    private bool EnsureBuffers(IntPtr screenDc, int width, int height)
    {
        if (_memoryDc != IntPtr.Zero && _bitmap != IntPtr.Zero && _cachedWidth == width && _cachedHeight == height)
        {
            return true;
        }

        ReleaseBuffers();

        _memoryDc = NativeMethods.CreateCompatibleDC(screenDc);
        if (_memoryDc == IntPtr.Zero)
        {
            return false;
        }

        _bitmap = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
        if (_bitmap == IntPtr.Zero)
        {
            ReleaseBuffers();
            return false;
        }

        _oldBitmap = NativeMethods.SelectObject(_memoryDc, _bitmap);
        _cachedWidth = width;
        _cachedHeight = height;
        return true;
    }

    private void ReleaseBuffers()
    {
        if (_memoryDc != IntPtr.Zero)
        {
            if (_oldBitmap != IntPtr.Zero)
            {
                NativeMethods.SelectObject(_memoryDc, _oldBitmap);
                _oldBitmap = IntPtr.Zero;
            }

            if (_bitmap != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(_bitmap);
                _bitmap = IntPtr.Zero;
            }

            NativeMethods.DeleteDC(_memoryDc);
            _memoryDc = IntPtr.Zero;
        }

        _cachedWidth = 0;
        _cachedHeight = 0;
    }
}
