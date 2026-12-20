namespace DbDTimer.Core.Models;

/// <summary>
/// Одна попытка (забег) внутри матча 1v1.
/// Агрегаты (среднее, лучшее, сумма) здесь не хранятся — всё считается на лету.
/// </summary>
public sealed class Attempt
{
    public int Id { get; set; }

    public int MatchId { get; set; }

    public int AttemptNumber { get; set; }

    public DateTime StartedAt { get; set; }

    public DateTime? EndedAt { get; set; }

    /// <summary>Длительность погони в миллисекундах. Null — если попытка не завершена.</summary>
    public long? DurationMs { get; set; }

    public AttemptStatus Status { get; set; } = AttemptStatus.Completed;

    /// <summary>Источник завершения (например: "hud", "manual").</summary>
    public string Source { get; set; } = "manual";

    public string? Notes { get; set; }
}
