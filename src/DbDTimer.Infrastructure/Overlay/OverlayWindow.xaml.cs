using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using DbDTimer.Infrastructure.Native;

namespace DbDTimer.Infrastructure.Overlay;

/// <summary>
/// Click-through оверлей с временной разблокировкой для перетаскивания мышью.
///   WS_EX_LAYERED     — прозрачность и попиксельная альфа
///   WS_EX_TRANSPARENT — клики проходят насквозь в игру (снимается только в режиме перетаскивания)
///   WS_EX_TOOLWINDOW  — скрыт из панели задач и Alt+Tab
///   WS_EX_NOACTIVATE  — не перехватывает фокус (снимается только в режиме перетаскивания)
/// В эксклюзивном fullscreen игра перекрывает оверлей; для отображения поверх нужен Borderless Windowed.
/// </summary>
public partial class OverlayWindow : Window
{
    private bool _isClickThrough = true;

    public OverlayWindow()
    {
        InitializeComponent();
    }

    /// <summary>Вызывается после завершения перетаскивания оверлея пользователем (Left, Top).</summary>
    public event Action<double, double>? PositionChanged;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        SetClickThrough(_isClickThrough);
    }

    /// <summary>Включает или временно отключает пропуск кликов для перетаскивания оверлея мышью.</summary>
    public void SetClickThrough(bool enabled)
    {
        _isClickThrough = enabled;

        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        int exStyle = unchecked((int)NativeMethods.GetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE).ToInt64());
        exStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW;

        if (enabled)
        {
            exStyle |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE;
        }
        else
        {
            exStyle &= ~(NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE);
        }

        NativeMethods.SetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE, (IntPtr)exStyle);
        NativeMethods.SetWindowPos(
            handle,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE |
            NativeMethods.SWP_NOSIZE |
            NativeMethods.SWP_NOACTIVATE |
            NativeMethods.SWP_FRAMECHANGED);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_isClickThrough || e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        DragMove();
        PositionChanged?.Invoke(Left, Top);
    }

    /// <summary>Контейнер содержимого оверлея, внедряемый из App.</summary>
    public System.Windows.Controls.ContentControl Host => HostContent;
}
