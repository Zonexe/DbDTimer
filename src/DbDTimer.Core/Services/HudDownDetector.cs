using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>
/// Источник событий падения на базе анализа HUD: захватывает кадр через <see cref="IFrameSource"/>,
/// классифицирует его через <see cref="ITemplateMatcher"/> и подтверждает состояние Dying через
/// <see cref="HudStateTracker"/>. Не зависит от WPF и Win32.
/// </summary>
public sealed class HudDownDetector : IDownDetector, IDisposable
{
    private readonly IFrameSource _frameSource;
    private readonly ITemplateMatcher _matcher;
    private readonly HudDetectionSettings _settings;
    private readonly HudStateTracker _tracker;
    private readonly object _lock = new();

    private Timer? _timer;
    private HudRegion? _region;
    private IReadOnlyList<HudTemplate> _templates = Array.Empty<HudTemplate>();
    private int _inTick;
    private bool _disposed;

    public event EventHandler<DownEvent>? DownDetected;

    /// <summary>Вызывается после каждого цикла анализа (для индикаторов состояния, уверенности и превью).</summary>
    public event Action<HudDetectionResult, HudFrame?, string?>? FrameAnalyzed;

    public HudDownDetector(
        IFrameSource frameSource,
        ITemplateMatcher matcher,
        HudDetectionSettings settings)
    {
        _frameSource = frameSource;
        _matcher = matcher;
        _settings = settings;
        _tracker = new HudStateTracker(settings);
    }

    public bool IsWatching { get; private set; }

    public void UpdateConfiguration(HudRegion? region, IReadOnlyList<HudTemplate> templates)
    {
        lock (_lock)
        {
            _region = region;
            _templates = templates.ToList();
        }
    }

    public void ResetTracker()
    {
        lock (_lock)
        {
            _tracker.Reset();
        }
    }

    public void StartWatching()
    {
        lock (_lock)
        {
            if (IsWatching || _disposed)
            {
                return;
            }

            int fps = Math.Clamp(_settings.TargetFps, 5, 30);
            int periodMs = 1000 / fps;
            _timer = new Timer(_ => OnTimerTick(), null, 0, periodMs);
            IsWatching = true;
        }
    }

    public void StopWatching()
    {
        lock (_lock)
        {
            IsWatching = false;
            _timer?.Dispose();
            _timer = null;
        }
    }

    /// <summary>Выполняет один шаг захвата и анализа. Удобен и для таймера, и для детерминированных unit-тестов.</summary>
    public HudDetectionResult AnalyzeOnce()
    {
        HudRegion? region;
        IReadOnlyList<HudTemplate> templates;

        lock (_lock)
        {
            region = _region;
            templates = _templates;
        }

        if (region is not { IsValid: true })
        {
            var unknown = UnknownResult();
            ResetTrackerAndReport(unknown, null, "Область HUD не откалибрована.");
            return unknown;
        }

        var frame = _frameSource.CaptureFrame(region);
        if (frame is null)
        {
            var unknown = UnknownResult();
            ResetTrackerAndReport(unknown, null, _frameSource.StatusWarning ?? "Потерян источник изображения HUD.");
            return unknown;
        }

        if (templates.Count == 0)
        {
            var unknown = UnknownResult();
            ResetTrackerAndReport(unknown, frame, "Шаблоны состояний не загружены (папка templates пуста).");
            return unknown;
        }

        var rawResult = _matcher.Match(frame, templates);
        bool confirmedDown;
        HudDetectionResult reported;

        lock (_lock)
        {
            confirmedDown = _tracker.Process(rawResult);
            reported = new HudDetectionResult(_tracker.CurrentState, _tracker.LastConfidence, rawResult.TimestampUtc);
        }

        if (confirmedDown)
        {
            DownDetected?.Invoke(this, new DownEvent
            {
                DetectedAtUtc = rawResult.TimestampUtc,
                Source = "hud",
            });
        }

        FrameAnalyzed?.Invoke(reported, frame, null);
        return reported;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            IsWatching = false;
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void OnTimerTick()
    {
        if (Interlocked.Exchange(ref _inTick, 1) == 1)
        {
            return;
        }

        try
        {
            AnalyzeOnce();
        }
        finally
        {
            Interlocked.Exchange(ref _inTick, 0);
        }
    }

    private void ResetTrackerAndReport(HudDetectionResult unknown, HudFrame? frame, string? warning)
    {
        lock (_lock)
        {
            _tracker.Process(unknown);
        }

        FrameAnalyzed?.Invoke(unknown, frame, warning);
    }

    private static HudDetectionResult UnknownResult() =>
        new(SurvivorHudState.Unknown, 0, DateTime.UtcNow);
}
