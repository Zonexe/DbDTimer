namespace DbDTimer.Core.Models;

/// <summary>Persisted record of a single match.</summary>
public sealed class MatchRecord
{
    public int Id { get; set; }

    public DateTime StartedAt { get; set; }

    public DateTime? FirstDownAt { get; set; }

    /// <summary>Milliseconds from match start to the first survivor down. Null when no down was recorded.</summary>
    public long? TimeToFirstDownMs { get; set; }

    public string? MapName { get; set; }

    public string? KillerName { get; set; }

    public string? Notes { get; set; }
}
