namespace DbDTimer.Core.Models;

/// <summary>Матч 1v1: пара игроков (выживший/убийца) и выбранный персонаж-убийца.</summary>
public sealed class DuelMatch
{
    public int Id { get; set; }

    public int SurvivorPlayerId { get; set; }

    public int KillerPlayerId { get; set; }

    public int KillerId { get; set; }

    public DateTime StartedAt { get; set; }

    public DateTime? EndedAt { get; set; }

    public MatchStatus Status { get; set; } = MatchStatus.Active;

    public string? Notes { get; set; }
}
