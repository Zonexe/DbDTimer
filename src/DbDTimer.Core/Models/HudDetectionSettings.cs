namespace DbDTimer.Core.Models;

/// <summary>Настройки анализа HUD и подтверждения состояния Dying.</summary>
public sealed class HudDetectionSettings
{
    /// <summary>Минимальная уверенность (0..1), ниже которой кадр считается Unknown.</summary>
    public double ConfidenceThreshold { get; set; } = 0.75;

    /// <summary>Число последовательных кадров Dying, необходимое для подтверждения падения.</summary>
    public int RequiredConsecutiveFrames { get; set; } = 3;

    /// <summary>Целевая частота анализа кадров в секунду (15–30 FPS).</summary>
    public int TargetFps { get; set; } = 20;
}
