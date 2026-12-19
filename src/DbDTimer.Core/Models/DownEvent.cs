namespace DbDTimer.Core.Models;

/// <summary>A detected survivor-down event.</summary>
public sealed class DownEvent
{
    public DateTime DetectedAtUtc { get; init; }

    /// <summary>Origin of the signal, e.g. "log" or "manual". Used for logging/diagnostics.</summary>
    public string Source { get; init; } = "unknown";

    /// <summary>Optional player identification, when the source provides it.</summary>
    public string? PlayerName { get; init; }
}
