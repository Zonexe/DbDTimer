using System.ComponentModel;
using DbDTimer.Core.Formatting;

namespace DbDTimer.App.ViewModels;

/// <summary>Bindable content of the click-through overlay.</summary>
public sealed class OverlayViewModel : ViewModelBase
{
    private string _timerText = "00:00.00";
    private string _firstDownText = "Первое падение: —";
    private string _statusText = "Ожидание";
    private double _opacity = 0.85;
    private bool _isDragMode;
    private string _attemptText = "";

    public string TimerText
    {
        get => _timerText;
        set => SetField(ref _timerText, value);
    }

    public string FirstDownText
    {
        get => _firstDownText;
        set => SetField(ref _firstDownText, value);
    }

    public string StatusText
    {
        get => _statusText;
        set => SetField(ref _statusText, value);
    }

    public double Opacity
    {
        get => _opacity;
        set => SetField(ref _opacity, Math.Clamp(value, 0.15, 1.0));
    }

    public bool IsDragMode
    {
        get => _isDragMode;
        set => SetField(ref _isDragMode, value);
    }

    public string AttemptText
    {
        get => _attemptText;
        set
        {
            if (SetField(ref _attemptText, value))
            {
                OnPropertyChanged(nameof(HasAttemptText));
            }
        }
    }

    public bool HasAttemptText => !string.IsNullOrWhiteSpace(_attemptText);

    /// <summary>Refreshes overlay text from timer state. Cheap; called on a UI timer.</summary>
    public void UpdateFrom(
        TimeSpan elapsed,
        TimeSpan? timeToFirstDown,
        string statusText,
        string attemptText = "")
    {
        TimerText = TimeFormatter.FormatElapsed(elapsed);
        FirstDownText = timeToFirstDown is TimeSpan t
            ? $"Первое падение: {TimeFormatter.FormatElapsed(t)}"
            : "Первое падение: —";
        StatusText = statusText;
        AttemptText = attemptText;
    }
}
