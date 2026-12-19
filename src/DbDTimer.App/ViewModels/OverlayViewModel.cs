using System.ComponentModel;
using DbDTimer.Core.Formatting;

namespace DbDTimer.App.ViewModels;

/// <summary>Bindable content of the click-through overlay.</summary>
public sealed class OverlayViewModel : ViewModelBase
{
    private string _timerText = "00:00.00";
    private string _firstDownText = "Первое падение: —";
    private string _statusText = "Ожидание";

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

    /// <summary>Refreshes overlay text from timer state. Cheap; called on a UI timer.</summary>
    public void UpdateFrom(
        TimeSpan elapsed,
        TimeSpan? timeToFirstDown,
        string statusText)
    {
        TimerText = TimeFormatter.FormatElapsed(elapsed);
        FirstDownText = timeToFirstDown is TimeSpan t
            ? $"Первое падение: {TimeFormatter.FormatElapsed(t)}"
            : "Первое падение: —";
        StatusText = statusText;
    }
}
