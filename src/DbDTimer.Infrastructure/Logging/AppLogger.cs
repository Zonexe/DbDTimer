using System.IO;

namespace DbDTimer.Infrastructure.Logging;

public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error,
}

/// <summary>Одна запись лога приложения для файла и вкладки «Отладка».</summary>
public sealed record AppLogEntry(DateTime Timestamp, LogLevel Level, string Message);

/// <summary>Минимальный файловый логгер (%APPDATA%\DbDTimer\logs\app.log) с подпиской для UI.</summary>
public sealed class AppLogger
{
    private const int MaxRecentEntries = 200;

    private readonly object _lock = new();
    private readonly Queue<AppLogEntry> _recentEntries = new();

    /// <summary>Вызывается после добавления новой записи (вне блокировки).</summary>
    public event Action<AppLogEntry>? LogWritten;

    public static string LogDirectory =>
        Path.Combine(Configuration.AppConfigStore.ConfigDirectory, "logs");

    public IReadOnlyList<AppLogEntry> GetRecentEntries()
    {
        lock (_lock)
        {
            return _recentEntries.ToArray();
        }
    }

    public void Debug(string message) => Write(LogLevel.Debug, message);

    public void Info(string message) => Write(LogLevel.Info, message);

    public void Warn(string message) => Write(LogLevel.Warn, message);

    public void Error(string message, Exception? exception = null) =>
        Write(LogLevel.Error, exception is null ? message : $"{message}: {exception}");

    private void Write(LogLevel level, string message)
    {
        var entry = new AppLogEntry(DateTime.Now, level, message);

        lock (_lock)
        {
            _recentEntries.Enqueue(entry);
            while (_recentEntries.Count > MaxRecentEntries)
            {
                _recentEntries.Dequeue();
            }

            try
            {
                Directory.CreateDirectory(LogDirectory);
                var line = $"{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{entry.Level}] {entry.Message}{Environment.NewLine}";
                File.AppendAllText(Path.Combine(LogDirectory, "app.log"), line);
            }
            catch (IOException)
            {
                // Ошибка записи на диск не должна ронять приложение.
            }
        }

        LogWritten?.Invoke(entry);
    }
}
