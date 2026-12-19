using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using DbDTimer.Core.Models;
using DbDTimer.Core.Services;
using DbDTimer.Infrastructure.Configuration;
using DbDTimer.Infrastructure.Logging;

namespace DbDTimer.Infrastructure.Detection;

/// <summary>A log line observed by <see cref="LogFileWatcher"/>, with match info for the debug panel.</summary>
public sealed record LogLineInfo(string Line, bool IsMatch, DateTime ReceivedAtUtc);

/// <summary>
/// Watches the DBD log file and raises <see cref="DownDetected"/> for lines
/// matching a configurable regex.
///
/// HOW TO ADAPT: the exact DBD log format is not officially documented. The
/// matching pattern is read from AppConfig.DownPatternRegex (stored in
/// %APPDATA%\DbDTimer\config.json) so it can be changed without recompiling.
/// All new lines are reported via LogLineReceived so they can be inspected in
/// the Debug panel.
///
/// LIMITATION: if the log does not identify which player the line refers to,
/// the watcher cannot filter by the local player (documented in README).
///
/// Robustness: FileSystemWatcher plus periodic polling (the file can be
/// rotated/truncated); missing/inaccessible files are logged, not fatal.
/// Events are raised on background threads; consumers marshal to the UI.
/// </summary>
public sealed class LogFileWatcher : IDownDetector
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private const int MaxDeduplicationEntries = 5000;

    private readonly AppConfig _config;
    private readonly AppLogger _logger;
    private readonly object _lock = new();

    private FileSystemWatcher? _watcher;
    private System.Threading.Timer? _pollTimer;
    private FileStream? _stream;
    private long _position;
    private readonly StringBuilder _leftover = new();
    private readonly HashSet<string> _seenLines = new();
    private Regex _downPattern;
    private Regex? _playerNamePattern;
    private bool _disposed;

    public event EventHandler<DownEvent>? DownDetected;

    /// <summary>Every new line read from the log (debug panel source).</summary>
    public event Action<LogLineInfo>? LogLineReceived;

    public LogFileWatcher(AppConfig config, AppLogger logger)
    {
        _config = config;
        _logger = logger;
        _downPattern = CompilePattern(config.DownPatternRegex);
        _playerNamePattern = config.PlayerNamePatternRegex is null
            ? null
            : CompilePattern(config.PlayerNamePatternRegex);
    }

    /// <summary>Default DBD log location; overridable for testing.</summary>
    public static string DefaultLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DeadByDaylight", "Saved", "Logs", "DeadByDaylight.log");

    public string LogFilePath { get; set; } = DefaultLogPath;

    public bool IsWatching { get; private set; }

    /// <summary>True, если в логе игры обнаружены бинарные/зашифрованные данные.</summary>
    public bool IsBinaryDetected { get; private set; }

    /// <summary>Вызывается при смене состояния детекции бинарного/зашифрованного лога.</summary>
    public event Action<bool>? BinaryDetectedChanged;

    public void StartWatching()
    {
        lock (_lock)
        {
            if (IsWatching || _disposed)
            {
                return;
            }

            try
            {
                var directory = Path.GetDirectoryName(LogFilePath);
                if (directory is not null && Directory.Exists(directory))
                {
                    _watcher = new FileSystemWatcher(directory, Path.GetFileName(LogFilePath));
                    _watcher.Changed += (_, _) => SafeProcessNewContent();
                    _watcher.Created += (_, _) => SafeProcessNewContent();
                    _watcher.Renamed += (_, _) => SafeProcessNewContent();
                    _watcher.EnableRaisingEvents = true;
                }
                else
                {
                    _logger.Warn($"Папка логов игры пока не найдена: {directory}. Используется только опрос по таймеру.");
                }

                _pollTimer = new System.Threading.Timer(
                    _ => SafeProcessNewContent(), null, PollInterval, PollInterval);
                IsWatching = true;
                _logger.Info($"Наблюдение за логом игры запущено: {LogFilePath}");
            }
            catch (Exception ex)
            {
                _logger.Error("Не удалось запустить наблюдение за логом игры", ex);
            }
        }
    }

    public void StopWatching()
    {
        lock (_lock)
        {
            IsWatching = false;
            _pollTimer?.Dispose();
            _pollTimer = null;
            _watcher?.Dispose();
            _watcher = null;
            CloseStream();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            StopWatching();
        }
    }

    private void SafeProcessNewContent()
    {
        try
        {
            ProcessNewContent();
        }
        catch (Exception ex)
        {
            _logger.Error("Ошибка обработки файла лога игры", ex);
            CloseStream();
        }
    }

    private void ProcessNewContent()
    {
        bool? binaryStateChanged = null;

        lock (_lock)
        {
            if (_disposed || !File.Exists(LogFilePath))
            {
                CloseStream();
                return;
            }

            long length;
            try
            {
                length = new FileInfo(LogFilePath).Length;
            }
            catch (IOException)
            {
                return; // файл занят; повторим на следующем тике
            }

            if (_stream is null || length < _position)
            {
                // Первое открытие или ротация/пересоздание файла: ставим позицию в конец,
                // чтобы не проигрывать старую историю как новые события.
                CloseStream();
                _stream = new FileStream(LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

                if (IsBinaryDetected)
                {
                    IsBinaryDetected = false;
                    binaryStateChanged = false;
                }

                // Проверяем первые 256 байт, чтобы сразу распознать зашифрованный/бинарный лог.
                if (length > 0)
                {
                    var headerSample = new byte[(int)Math.Min(length, 256)];
                    int headerRead = _stream.Read(headerSample, 0, headerSample.Length);
                    if (LooksLikeBinary(headerSample, headerRead))
                    {
                        IsBinaryDetected = true;
                        binaryStateChanged = true;
                    }
                }

                _position = _stream.Seek(0, SeekOrigin.End);
            }

            if (_stream is not null && length > _position)
            {
                if (IsBinaryDetected)
                {
                    _position = length;
                }
                else
                {
                    _stream.Seek(_position, SeekOrigin.Begin);
                    var buffer = new byte[length - _position];
                    int read = _stream.Read(buffer, 0, buffer.Length);
                    _position += read;

                    if (LooksLikeBinary(buffer, read))
                    {
                        IsBinaryDetected = true;
                        binaryStateChanged = true;
                    }
                    else
                    {
                        ProcessText(Encoding.UTF8.GetString(buffer, 0, read));
                    }
                }
            }
        }

        if (binaryStateChanged is bool isBinary)
        {
            if (isBinary)
            {
                _logger.Warn("Лог игры DeadByDaylight.log зашифрован или бинарный — чтение строк приостановлено.");
            }
            else
            {
                _logger.Info("Файл лога игры пересоздан — повторная проверка формата.");
            }

            BinaryDetectedChanged?.Invoke(isBinary);
        }
    }

    private static bool LooksLikeBinary(byte[] buffer, int count)
    {
        if (count == 0)
        {
            return false;
        }

        int controlBytes = 0;
        int highBytes = 0;
        for (int i = 0; i < count; i++)
        {
            byte b = buffer[i];
            if (b == 0x00)
            {
                return true;
            }

            if (b < 0x09 || b is 0x0B or 0x0C || (b >= 0x0E && b <= 0x1F))
            {
                controlBytes++;
            }
            else if (b >= 0x80)
            {
                highBytes++;
            }
        }

        if (controlBytes * 10 > count)
        {
            return true;
        }

        if (highBytes > 0)
        {
            var sample = Encoding.UTF8.GetString(buffer, 0, Math.Min(count, 512));
            int replacementCount = sample.Count(c => c == '\uFFFD');
            if (replacementCount >= 2 && replacementCount * 10 >= sample.Length)
            {
                return true;
            }
        }

        return false;
    }

    private void ProcessText(string text)
    {
        _leftover.Append(text);
        var full = _leftover.ToString();
        int lastNewline = full.LastIndexOf('\n');
        if (lastNewline < 0)
        {
            return; // incomplete line; wait for more data
        }

        _leftover.Clear();
        _leftover.Append(full[(lastNewline + 1)..]);

        foreach (var rawLine in full[..lastNewline].Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            if (!RememberLine(line))
            {
                continue; // duplicate from a rotated/rewatched file
            }

            HandleLine(line);
        }
    }

    /// <summary>Content-based deduplication; bounded to avoid unbounded growth.</summary>
    private bool RememberLine(string line)
    {
        if (!_seenLines.Add(line))
        {
            return false;
        }

        if (_seenLines.Count > MaxDeduplicationEntries)
        {
            _seenLines.Clear();
        }

        return true;
    }

    private void HandleLine(string line)
    {
        bool isMatch;
        try
        {
            var match = _downPattern.Match(line);
            isMatch = match.Success;

            if (isMatch)
            {
                string? playerName = null;
                if (_playerNamePattern is not null)
                {
                    var nameMatch = _playerNamePattern.Match(line);
                    if (nameMatch.Success && nameMatch.Groups.Count > 1)
                    {
                        playerName = nameMatch.Groups[1].Value;
                    }
                }

                DownDetected?.Invoke(this, new DownEvent
                {
                    DetectedAtUtc = DateTime.UtcNow,
                    Source = "log",
                    PlayerName = playerName,
                });
            }
        }
        catch (ArgumentException)
        {
            // Invalid user-supplied regex: log once per line batch instead of crashing.
            _logger.Warn($"Ошибка в регулярном выражении для поиска падения: {_config.DownPatternRegex}");
            isMatch = false;
        }

        LogLineReceived?.Invoke(new LogLineInfo(line, isMatch, DateTime.UtcNow));
    }

    private static Regex CompilePattern(string pattern) => new(pattern, RegexOptions.Compiled);

    private void CloseStream()
    {
        _stream?.Dispose();
        _stream = null;
        _position = 0;
        _leftover.Clear();
    }
}
