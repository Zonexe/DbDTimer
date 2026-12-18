using System;
using System.Windows;
using System.Windows.Interop;
using DbDTimer.Infrastructure.Native;

namespace DbDTimer.Infrastructure.Overlay;

/// <summary>
/// Click-through overlay window. Combines WPF AllowsTransparency with Win32
/// extended styles:
///   WS_EX_LAYERED    - required for transparency + per-pixel alpha
///   WS_EX_TRANSPARENT - mouse clicks pass through to the game
///   WS_EX_TOOLWINDOW  - hidden from taskbar and Alt+Tab
///   WS_EX_NOACTIVATE  - never steals focus
/// plus HWND_TOPMOST via SetWindowPos.
/// NOTE: in exclusive fullscreen the game covers the overlay; use Borderless
/// Windowed mode (platform limitation, documented in README).
/// </summary>
public partial class OverlayWindow : Window
{
    public OverlayWindow()
    {
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        IntPtr handle = new WindowInteropHelper(this).Handle;
        int exStyle = unchecked((int)NativeMethods.GetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE).ToInt64());
        exStyle |= NativeMethods.WS_EX_LAYERED
                    | NativeMethods.WS_EX_TRANSPARENT
                    | NativeMethods.WS_EX_TOOLWINDOW
                    | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE, (IntPtr)exStyle);

        NativeMethods.SetWindowPos(
            handle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    /// <summary>Updates the overlay content. Call from the UI thread only.</summary>
    public void UpdateDisplay(string timerText, string firstDownText, string statusText)
    {
        TimerTextBlock.Text = timerText;
        FirstDownTextBlock.Text = firstDownText;
        StatusTextBlock.Text = statusText;
    }
}