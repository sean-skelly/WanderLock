using System.Diagnostics;
using System.Runtime.InteropServices;
using BLEUnlockWin.Model.Proximity;
using Microsoft.Win32;

namespace BLEUnlockWin.Platform;

/// <summary>
/// Monotonic time for the proximity engine (unaffected by clock changes).
/// </summary>
public static class MonotonicClock
{
    public static TimeSpan Now() => Stopwatch.GetElapsedTime(0);
}

/// <summary>
/// Keyboard/mouse idle time from <c>GetLastInputInfo</c>.
/// </summary>
public sealed class WindowsIdleTimeSource : IIdleTimeSource
{
    public TimeSpan GetIdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info))
            return TimeSpan.Zero; // unknown: treat as active, the safe choice for "prevent locking while in use"

        // Both values are 32-bit tick counts; unsigned subtraction handles wrap-around.
        var idleMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(idleMs);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
}

/// <summary>
/// System sleep and wake from <see cref="SystemEvents.PowerModeChanged"/>. SystemEvents raises on its own
/// thread, so events are posted to the given context (the UI thread in the app) to keep the engine single-threaded.
/// </summary>
public sealed class WindowsPowerEvents : ISystemPowerEvents, IDisposable
{
    private readonly SynchronizationContext? _context;
    private bool _disposed;

    /// <param name="context">Where to raise the events; null raises them on the calling thread.</param>
    public WindowsPowerEvents(SynchronizationContext? context)
    {
        _context = context;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public event EventHandler? Suspending;
    public event EventHandler? Resumed;

    /// <summary>Raise <see cref="Suspending"/> or <see cref="Resumed"/> for a power-mode change.</summary>
    public void HandlePowerModeChanged(PowerModes mode)
    {
        var handler = mode switch
        {
            PowerModes.Suspend => Suspending,
            PowerModes.Resume => Resumed,
            _ => null,
        };
        if (handler is null)
            return;

        if (_context is null)
            handler(this, EventArgs.Empty);
        else
            _context.Post(_ => handler(this, EventArgs.Empty), null);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) => HandlePowerModeChanged(e.Mode);
}

/// <summary>
/// Session unlock notifications from <see cref="SystemEvents.SessionSwitch"/>, posted to the given context
/// (the UI thread in the app) like <see cref="WindowsPowerEvents"/>.
/// </summary>
public sealed class WindowsSessionEvents : ISessionEvents, IDisposable
{
    private readonly SynchronizationContext? _context;
    private bool _disposed;

    /// <param name="context">Where to raise the events; null raises them on the calling thread.</param>
    public WindowsSessionEvents(SynchronizationContext? context)
    {
        _context = context;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public event EventHandler? Locked;

    public event EventHandler? Unlocked;

    /// <summary>Raise <see cref="Locked"/> or <see cref="Unlocked"/> for a session lock or unlock.</summary>
    public void HandleSessionSwitch(SessionSwitchReason reason)
    {
        if (reason == SessionSwitchReason.SessionLock)
            Raise(() => Locked);
        else if (reason == SessionSwitchReason.SessionUnlock)
            Raise(() => Unlocked);
    }

    private void Raise(Func<EventHandler?> handler)
    {
        if (handler() is null)
            return;
        if (_context is null)
            handler()?.Invoke(this, EventArgs.Empty);
        else
            _context.Post(_ => handler()?.Invoke(this, EventArgs.Empty), null);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) => HandleSessionSwitch(e.Reason);
}

/// <summary>
/// Locks the workstation and controls the display through Win32, and tracks whether the session is
/// locked from <see cref="SystemEvents.SessionSwitch"/>.
/// </summary>
public sealed class WindowsWorkstation : IWorkstation, IDisposable
{
    private volatile bool _isLocked;
    private bool _disposed;

    public WindowsWorkstation()
    {
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public bool IsLocked => _isLocked;

    public void Lock()
    {
        // LockWorkStation is asynchronous; record the lock now so a second check can't lock again
        // before the SessionLock notification arrives.
        if (LockWorkStation())
            _isLocked = true;
        else
            Debug.WriteLine($"[Workstation] LockWorkStation failed ({Marshal.GetLastPInvokeError()})");
    }

    public void StartScreensaver()
    {
        // The default window procedure starts the configured screensaver; nothing happens if none is set.
        PostMessageW(GetDesktopWindow(), WM_SYSCOMMAND, SC_SCREENSAVE, 0);
    }

    public void TurnOffDisplay()
    {
        // Posted, not sent, so a hung top-level window can't block the engine.
        PostMessageW(HWND_BROADCAST, WM_SYSCOMMAND, SC_MONITORPOWER, MONITOR_OFF);
    }

    public void WakeDisplay()
    {
        // Simulated input is the reliable way to turn a display back on: nudge the mouse one pixel and back.
        SetThreadExecutionState(ES_DISPLAY_REQUIRED);
        INPUT[] inputs =
        [
            new() { type = INPUT_MOUSE, mi = new MOUSEINPUT { dx = 1, dwFlags = MOUSEEVENTF_MOVE } },
            new() { type = INPUT_MOUSE, mi = new MOUSEINPUT { dx = -1, dwFlags = MOUSEEVENTF_MOVE } },
        ];
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) != inputs.Length)
            Debug.WriteLine($"[Workstation] SendInput failed ({Marshal.GetLastPInvokeError()})");
    }

    /// <summary>
    /// Update the locked state from a session-switch notification.
    /// </summary>
    public void HandleSessionSwitch(SessionSwitchReason reason)
    {
        switch (reason)
        {
            case SessionSwitchReason.SessionLock:
                _isLocked = true;
                break;
            case SessionSwitchReason.SessionUnlock:
                _isLocked = false;
                break;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        // SystemEvents is static: unsubscribe or this instance is kept alive forever.
        SystemEvents.SessionSwitch -= OnSessionSwitch;
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) => HandleSessionSwitch(e.Reason);

    // ----- Win32 interop -----

    private static readonly nint HWND_BROADCAST = 0xFFFF;
    private const uint WM_SYSCOMMAND = 0x0112;
    private const nint SC_MONITORPOWER = 0xF170;
    private const nint SC_SCREENSAVE = 0xF140;
    private const nint MONITOR_OFF = 2;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;
    private const uint INPUT_MOUSE = 0;
    private const uint MOUSEEVENTF_MOVE = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    /// <summary>INPUT with its union reduced to MOUSEINPUT, the largest member, so the size is correct.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public MOUSEINPUT mi;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern nint GetDesktopWindow();

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
