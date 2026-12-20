namespace DbDTimer.Core.Services;

/// <summary>Событие внешнего триггера старта попытки (например, ручной хоткей или будущий детектор приседаний).</summary>
public sealed class StartTriggerEvent
{
    public DateTime TriggeredAtUtc { get; init; }

    public string Source { get; init; } = "manual";
}

/// <summary>Абстракция внешнего источника старта забега.</summary>
public interface IStartTrigger
{
    event EventHandler<StartTriggerEvent>? StartTriggered;

    void StartWatching();

    void StopWatching();
}
