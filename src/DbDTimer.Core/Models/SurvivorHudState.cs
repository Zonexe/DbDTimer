namespace DbDTimer.Core.Models;

/// <summary>Распознанное состояние выжившего на индикаторе HUD.</summary>
public enum SurvivorHudState
{
    /// <summary>Состояние не определено (низкая уверенность, перекрытие или потеря кадра).</summary>
    Unknown,

    /// <summary>Выживший здоров.</summary>
    Healthy,

    /// <summary>Выживший ранен (не должен останавливать таймер).</summary>
    Injured,

    /// <summary>Выживший лежит на земле (целевое состояние для фиксации падения).</summary>
    Dying,

    /// <summary>Выжившего несёт маньяк.</summary>
    Carried,

    /// <summary>Выживший находится на крюке.</summary>
    Hooked,
}
