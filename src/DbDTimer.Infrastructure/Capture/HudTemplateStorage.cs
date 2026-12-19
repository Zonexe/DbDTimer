using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DbDTimer.Core.Models;
using DbDTimer.Infrastructure.Configuration;
using DbDTimer.Infrastructure.Logging;

namespace DbDTimer.Infrastructure.Capture;

/// <summary>
/// Загружает и сохраняет эталонные PNG-шаблоны состояний HUD в %APPDATA%\DbDTimer\templates\.
/// Имена файлов начинаются с состояния (например: healthy.png, injured_1.png, dying_1.png, carried.png, hooked.png).
/// </summary>
public sealed class HudTemplateStorage
{
    private static readonly (string Prefix, SurvivorHudState State)[] StatePrefixes =
    {
        ("healthy", SurvivorHudState.Healthy),
        ("injured", SurvivorHudState.Injured),
        ("dying", SurvivorHudState.Dying),
        ("downed", SurvivorHudState.Dying),
        ("carried", SurvivorHudState.Carried),
        ("hooked", SurvivorHudState.Hooked),
    };

    private readonly AppLogger _logger;

    public HudTemplateStorage(AppLogger logger)
    {
        _logger = logger;
    }

    public static string TemplatesDirectory =>
        Path.Combine(AppConfigStore.ConfigDirectory, "templates");

    public void EnsureDirectory() => Directory.CreateDirectory(TemplatesDirectory);

    public IReadOnlyList<HudTemplate> LoadAll()
    {
        EnsureDirectory();
        var templates = new List<HudTemplate>();

        foreach (var filePath in Directory.EnumerateFiles(TemplatesDirectory, "*.png"))
        {
            var fileName = Path.GetFileNameWithoutExtension(filePath);
            var state = TryParseState(fileName);
            if (state is null)
            {
                _logger.Warn($"Шаблон пропущен (неизвестный префикс состояния): {Path.GetFileName(filePath)}");
                continue;
            }

            try
            {
                var frame = LoadPngAsBgra(filePath);
                templates.Add(new HudTemplate(Path.GetFileName(filePath), state.Value, frame));
            }
            catch (Exception ex)
            {
                _logger.Warn($"Не удалось загрузить шаблон {Path.GetFileName(filePath)}: {ex.Message}");
            }
        }

        _logger.Info($"Загружено шаблонов HUD: {templates.Count} (папка: {TemplatesDirectory})");
        return templates;
    }

    public string SaveTemplate(SurvivorHudState state, HudFrame frame)
    {
        EnsureDirectory();
        string fileName = $"{state.ToString().ToLowerInvariant()}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png";
        string filePath = Path.Combine(TemplatesDirectory, fileName);

        // PixelFormats.Bgr32 гарантирует полностью непрозрачный PNG, даже если BitBlt вернул alpha = 0.
        var bitmap = BitmapSource.Create(
            frame.Width,
            frame.Height,
            96,
            96,
            PixelFormats.Bgr32,
            null,
            frame.BgraPixels,
            frame.Stride);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write);
        encoder.Save(stream);

        _logger.Info($"Сохранён шаблон HUD ({state}): {fileName}");
        return filePath;
    }

    private static HudFrame LoadPngAsBgra(string filePath)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(filePath, UriKind.Absolute);
        image.EndInit();
        image.Freeze();

        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth;
        int height = bgra.PixelHeight;
        int stride = width * 4;
        var pixels = new byte[stride * height];
        bgra.CopyPixels(pixels, stride, 0);

        return new HudFrame(width, height, stride, pixels);
    }

    private static SurvivorHudState? TryParseState(string fileName)
    {
        string lower = fileName.ToLowerInvariant();
        foreach (var (prefix, state) in StatePrefixes)
        {
            if (lower == prefix ||
                lower.StartsWith(prefix + "_", StringComparison.Ordinal) ||
                lower.StartsWith(prefix + "-", StringComparison.Ordinal) ||
                lower.StartsWith(prefix + " ", StringComparison.Ordinal))
            {
                return state;
            }
        }

        return null;
    }
}
