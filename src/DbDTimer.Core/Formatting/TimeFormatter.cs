namespace DbDTimer.Core.Formatting;

/// <summary>Shared time formatting (mm:ss.ff) used by main UI and overlay.</summary>
public static class TimeFormatter
{
    /// <summary>Formats as mm:ss.ff (centiseconds).</summary>
    public static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        return $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}.{elapsed.Milliseconds / 10:00}";
    }

    /// <summary>Formats milliseconds as mm:ss.ff, or an em dash when null.</summary>
    public static string FormatMillisecondsOrNull(long? milliseconds) =>
        milliseconds is long ms ? FormatElapsed(TimeSpan.FromMilliseconds(ms)) : "—";
}
