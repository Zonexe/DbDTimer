using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>
/// Подтверждает переход в состояние <see cref="SurvivorHudState.Dying"/> по серии
/// последовательных кадров. Защищает от одиночных ложных срабатываний, перекрытий HUD
/// и повторных событий после того, как падение уже зафиксировано в текущем матче.
/// </summary>
public sealed class HudStateTracker
{
    private readonly HudDetectionSettings _settings;
    private int _consecutiveDyingFrames;
    private bool _downConfirmed;

    public HudStateTracker(HudDetectionSettings settings)
    {
        _settings = settings;
    }

    public SurvivorHudState CurrentState { get; private set; } = SurvivorHudState.Unknown;

    public double LastConfidence { get; private set; }

    public int ConsecutiveDyingFrames => _consecutiveDyingFrames;

    public bool IsDownConfirmed => _downConfirmed;

    /// <summary>
    /// Обрабатывает результат анализа одного кадра.
    /// Возвращает <c>true</c> ровно один раз — в момент подтверждения состояния Dying.
    /// </summary>
    public bool Process(HudDetectionResult result)
    {
        double threshold = Math.Clamp(_settings.ConfidenceThreshold, 0.0, 1.0);
        int requiredFrames = Math.Max(1, _settings.RequiredConsecutiveFrames);

        LastConfidence = result.Confidence;

        // Низкая уверенность или потеря/перекрытие HUD: статус Unknown, сброс счётчика, никаких ложных стопов.
        if (result.State == SurvivorHudState.Unknown || result.Confidence < threshold)
        {
            CurrentState = SurvivorHudState.Unknown;
            _consecutiveDyingFrames = 0;
            return false;
        }

        CurrentState = result.State;

        if (result.State != SurvivorHudState.Dying)
        {
            _consecutiveDyingFrames = 0;
            return false;
        }

        if (_downConfirmed)
        {
            return false;
        }

        _consecutiveDyingFrames++;
        if (_consecutiveDyingFrames >= requiredFrames)
        {
            _downConfirmed = true;
            return true;
        }

        return false;
    }

    /// <summary>Сбрасывает состояние трекера для нового матча.</summary>
    public void Reset()
    {
        _consecutiveDyingFrames = 0;
        _downConfirmed = false;
        CurrentState = SurvivorHudState.Unknown;
        LastConfidence = 0;
    }
}
