using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>Чистые расчёты статистики матчей 1v1 и игроков по ролям. Без I/O и состояния.</summary>
public sealed class MatchStatisticsService : IMatchStatisticsService
{
    public MatchSummary ComputeMatchSummary(int matchId, IReadOnlyList<Attempt> attempts)
    {
        var matchAttempts = attempts.Where(a => a.MatchId == matchId).ToList();

        var completedDurations = matchAttempts
            .Where(a => a.Status == AttemptStatus.Completed && a.DurationMs.HasValue)
            .Select(a => a.DurationMs!.Value)
            .ToList();

        return new MatchSummary
        {
            MatchId = matchId,
            CompletedAttemptCount = completedDurations.Count,
            IncompleteAttemptCount = matchAttempts.Count(a => a.Status == AttemptStatus.Incomplete),
            CancelledAttemptCount = matchAttempts.Count(a => a.Status == AttemptStatus.Cancelled),
            TotalDurationMs = completedDurations.Sum(),
            AverageDurationMs = completedDurations.Count > 0 ? completedDurations.Average() : null,
            MinDurationMs = completedDurations.Count > 0 ? completedDurations.Min() : null,
            MaxDurationMs = completedDurations.Count > 0 ? completedDurations.Max() : null,
        };
    }

    public PlayerRoleStatistics ComputePlayerStatistics(
        int playerId,
        PlayerRole role,
        IReadOnlyList<DuelMatch> matches,
        IReadOnlyList<Attempt> attempts,
        int? opponentPlayerId = null,
        int? killerId = null)
    {
        var filteredMatches = matches
            .Where(m => role == PlayerRole.Survivor
                ? m.SurvivorPlayerId == playerId
                : m.KillerPlayerId == playerId)
            .Where(m => opponentPlayerId is null ||
                (role == PlayerRole.Survivor
                    ? m.KillerPlayerId == opponentPlayerId.Value
                    : m.SurvivorPlayerId == opponentPlayerId.Value))
            .Where(m => killerId is null || m.KillerId == killerId.Value)
            .ToDictionary(m => m.Id);

        if (filteredMatches.Count == 0)
        {
            return new PlayerRoleStatistics
            {
                PlayerId = playerId,
                Role = role,
            };
        }

        var relevantAttempts = attempts
            .Where(a => filteredMatches.ContainsKey(a.MatchId))
            .ToList();

        var completedAttempts = relevantAttempts
            .Where(a => a.Status == AttemptStatus.Completed && a.DurationMs.HasValue)
            .OrderBy(a => filteredMatches[a.MatchId].StartedAt)
            .ThenBy(a => a.AttemptNumber)
            .ToList();

        var durations = completedAttempts.Select(a => a.DurationMs!.Value).ToList();
        long? minMs = durations.Count > 0 ? durations.Min() : null;
        long? maxMs = durations.Count > 0 ? durations.Max() : null;

        // Для выжившего лучшее время — максимальное (дольше выжил), для убийцы — минимальное (быстрее поймал).
        long? bestMs = role == PlayerRole.Survivor ? maxMs : minMs;
        long? worstMs = role == PlayerRole.Survivor ? minMs : maxMs;

        var trend = completedAttempts
            .Select(a => new PlayerTrendPoint(
                filteredMatches[a.MatchId].StartedAt,
                a.MatchId,
                a.AttemptNumber,
                a.DurationMs!.Value))
            .ToList();

        return new PlayerRoleStatistics
        {
            PlayerId = playerId,
            Role = role,
            MatchCount = filteredMatches.Count,
            CompletedAttemptCount = completedAttempts.Count,
            IncompleteAttemptCount = relevantAttempts.Count(a => a.Status == AttemptStatus.Incomplete),
            TotalDurationMs = durations.Sum(),
            AverageDurationMs = durations.Count > 0 ? durations.Average() : null,
            BestDurationMs = bestMs,
            WorstDurationMs = worstMs,
            Trend = trend,
        };
    }
}
