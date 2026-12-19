namespace DbDTimer.Core.Models;

/// <summary>Результат анализа одного кадра области HUD.</summary>
public sealed record HudDetectionResult(
    SurvivorHudState State,
    double Confidence,
    DateTime TimestampUtc);
