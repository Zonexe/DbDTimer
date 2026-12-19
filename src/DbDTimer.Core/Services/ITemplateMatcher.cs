using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>Сравнивает кадр области HUD с набором эталонных шаблонов.</summary>
public interface ITemplateMatcher
{
    HudDetectionResult Match(HudFrame frame, IReadOnlyList<HudTemplate> templates);
}
