using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;
using DbDTimer.Infrastructure.Logging;
using DbDTimer.Infrastructure.Native;

namespace DbDTimer.Infrastructure.Input;

/// <summary>A registered global hotkey.</summary>
public sealed record HotkeyRegistration(int Id, uint VirtualKey, uint Modifiers, bool Registered);

/// <summary>
/// Global hotkeys via RegisterHotKey/WM_HOTKEY (no keyboard/mouse hooks, so
/// no input latency is added). All hotkeys are registered on one HWND and
/// unregistered on Dispose.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    // Hotkey ids, fixed so the debug panel can report them.
    public const int IdToggleTimer = 1;
    public const int IdResetTimer = 2;
    public const int IdToggleOverlay = 3;

    private readonly HwndSource _hookSource;
    private readonly AppLogger _logger;
    private readonly Dictionary<int, HotkeyRegistration> _registrations = new();
    private bool _disposed;

    /// <summary>Raised on the UI thread when a registered hotkey is pressed.</summary>
    public event Action<int>? HotkeyPressed;

    public GlobalHotkeyService(Window ownerWindow, AppLogger logger)
    {
        _logger = logger;
        var handle = new WindowInteropHelper(ownerWindow).EnsureHandle();
        _hookSource = HwndSource.FromHwnd(handle)
            ?? throw new InvalidOperationException("Could not create hook source for window.");
        _hookSource.AddHook(WndProc);
    }

    public IReadOnlyCollection<HotkeyRegistration> Registrations => _registrations.Values;

    /// <summary>Registers a hotkey. Returns false when the combination is already taken.</summary>
    public bool Register(int id, uint virtualKey, uint modifiers = NativeMethods.MOD_NOREPEAT)
    {
        if (_registrations.ContainsKey(id))
        {
            Unregister(id);
        }

        IntPtr handle = _hookSource.Handle;
        bool ok = NativeMethods.RegisterHotKey(handle, id, modifiers, virtualKey);
        _registrations[id] = new HotkeyRegistration(id, virtualKey, modifiers, ok);

        if (!ok)
        {
            _logger.Warn($"RegisterHotKey failed for id={id}, vk=0x{virtualKey:X} (combination may be taken).");
        }

        return ok;
    }

    public void Unregister(int id)
    {
        if (_registrations.Remove(id, out var registration) && registration.Registered)
        {
            NativeMethods.UnregisterHotKey(_hookSource.Handle, id);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var id in new List<int>(_registrations.Keys))
        {
            Unregister(id);
        }

        _hookSource.RemoveHook(WndProc);
        _disposed = true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            HotkeyPressed?.Invoke(id);
            handled = true;
        }

        return IntPtr.Zero;
    }
}
