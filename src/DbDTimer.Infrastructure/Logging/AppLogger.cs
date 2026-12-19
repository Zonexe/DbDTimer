using System.IO;

namespace DbDTimer.Infrastructure.Logging;

public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error,
}

/// <summary>Minimal file logger writing to %APPDATA%\DbDTimer\logs\app.log.</summary>
public sealed class AppLogger
{
    private readonly object _lock = new();

    public static string LogDirectory =>
        Path.Combine(Configuration.AppConfigStore.ConfigDirectory, "logs");

    public void Debug(string message) => Write(LogLevel.Debug, message);

    public void Info(string message) => Write(LogLevel.Info, message);

    public void Warn(string message) => Write(LogLevel.Warn, message);

    public void Error(string message, Exception? exception = null) =>
        Write(LogLevel.Error, exception is null ? message : $"{message}: {exception}");

    private void Write(LogLevel level, string message)
    {
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(LogDirectory);
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(Path.Combine(LogDirectory, "app.log"), line);
            }
        }
        catch (IOException)
        {
            // Logging must never take the app down.
        }
    }
}
