namespace DbDTimer.Core.Models;

/// <summary>Сырой кадр области HUD в формате BGRA32 (строки сверху вниз). Без зависимостей от UI/Win32.</summary>
public sealed class HudFrame
{
    public HudFrame(int width, int height, int stride, byte[] bgraPixels)
    {
        Width = width;
        Height = height;
        Stride = stride;
        BgraPixels = bgraPixels;
    }

    public int Width { get; }

    public int Height { get; }

    public int Stride { get; }

    public byte[] BgraPixels { get; }
}
