namespace DbDTimer.Core.Models;

/// <summary>Lifecycle states of the match timer.</summary>
public enum TimerState
{
    /// <summary>No match in progress.</summary>
    Idle,

    /// <summary>Timer is counting.</summary>
    Running,

    /// <summary>Timer is temporarily frozen.</summary>
    Paused,

    /// <summary>Match finished (stopped, awaiting save).</summary>
    Stopped,
}
