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

    /// <summary>Форматирует длительность как MM:SS (или HH:MM:SS при >= 1 часа), либо «—» при null.</summary>
    public static string FormatDurationOrDash(long? milliseconds)
    {
        if (milliseconds is not long ms)
        {
            return "—";
        }

        var span = ms < 0 ? TimeSpan.Zero : TimeSpan.FromMilliseconds(ms);
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{(int)span.TotalMinutes:00}:{span.Seconds:00}";
    }
}
