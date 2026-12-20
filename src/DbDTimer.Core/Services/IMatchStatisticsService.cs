using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>Вычисляет статистику матчей 1v1 и игроков по ролям на лету из завершённых попыток.</summary>
public interface IMatchStatisticsService
{
    MatchSummary ComputeMatchSummary(int matchId, IReadOnlyList<Attempt> attempts);

    PlayerRoleStatistics ComputePlayerStatistics(
        int playerId,
        PlayerRole role,
        IReadOnlyList<DuelMatch> matches,
        IReadOnlyList<Attempt> attempts,
        int? opponentPlayerId = null,
        int? killerId = null);
}

/// <summary>Сводка по одному матчу. Nullable-метрики означают отсутствие завершённых попыток.</summary>
public sealed class MatchSummary
{
    public int MatchId { get; init; }

    public int CompletedAttemptCount { get; init; }

    public int IncompleteAttemptCount { get; init; }

    public int CancelledAttemptCount { get; init; }

    public long TotalDurationMs { get; init; }

    public double? AverageDurationMs { get; init; }

    public long? MinDurationMs { get; init; }

    public long? MaxDurationMs { get; init; }
}

/// <summary>Точка динамики времени погони игрока в хронологическом порядке.</summary>
public sealed record PlayerTrendPoint(
    DateTime MatchStartedAt,
    int MatchId,
    int AttemptNumber,
    long DurationMs);

/// <summary>Статистика игрока в одной конкретной роли (Survivor или Killer).</summary>
public sealed class PlayerRoleStatistics
{
    public int PlayerId { get; init; }

    public PlayerRole Role { get; init; }

    public int MatchCount { get; init; }

    public int CompletedAttemptCount { get; init; }

    public int IncompleteAttemptCount { get; init; }

    public long TotalDurationMs { get; init; }

    public double? AverageDurationMs { get; init; }

    /// <summary>Для выжившего — максимальное время (выжил дольше); для убийцы — минимальное (поймал быстрее).</summary>
    public long? BestDurationMs { get; init; }

    /// <summary>Для выжившего — минимальное время; для убийцы — максимальное.</summary>
    public long? WorstDurationMs { get; init; }

    public IReadOnlyList<PlayerTrendPoint> Trend { get; init; } = Array.Empty<PlayerTrendPoint>();
}
