using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BLEUnlock.Windows;

/// <summary>
/// Locks the workstation and controls the display through Win32, and tracks whether the session is
/// locked from <see cref="SystemEvents.SessionSwitch"/>.
/// </summary>
public sealed partial class WindowsWorkstation : IWorkstation, IDisposable
{
    private const string UserDesktopKey = @"Control Panel\Desktop";
    private const string PolicyDesktopKey = @"Software\Policies\Microsoft\Windows\Control Panel\Desktop";

    private volatile bool _isLocked;
    private bool _disposed;

    public WindowsWorkstation()
    {
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public bool IsLocked => _isLocked;

    [ExcludeFromCodeCoverage(Justification = "Calls Win32 LockWorkStation, which would lock the test machine")]
    public bool Lock()
    {
        // LockWorkStation is asynchronous; record the lock now so a second check can't lock again
        // before the SessionLock notification arrives.
        if (LockWorkStation())
        {
            _isLocked = true;
            return true;
        }
        Debug.WriteLine($"[Workstation] LockWorkStation failed ({Marshal.GetLastPInvokeError()})");
        return false;
    }

    [ExcludeFromCodeCoverage(Justification = "Posts a Win32 message that starts the screensaver")]
    public bool StartScreensaver()
    {
        // The default window procedure starts the configured screensaver, and silently does nothing if none is set.
        return IsScreensaverSet()
            && PostMessageW(GetDesktopWindow(), WM_SYSCOMMAND, SC_SCREENSAVE, 0);
    }

    [ExcludeFromCodeCoverage(Justification = "Broadcasts the Win32 message that turns the display off")]
    public void TurnOffDisplay()
    {
        // Posted, not sent, so a hung top-level window can't block the engine.
        PostMessageW(HWND_BROADCAST, WM_SYSCOMMAND, SC_MONITORPOWER, MONITOR_OFF);
    }

    [ExcludeFromCodeCoverage(Justification = "Sends simulated mouse input through Win32")]
    public void WakeDisplay()
    {
        // Simulated input is the reliable way to turn a display back on: nudge the mouse one pixel and back.
        // Its result (the previous state, or 0 on failure) is ignored on purpose: it only helps, and the input
        // below wakes the display anyway; if both fail, the next tick tries again.
        _ = SetThreadExecutionState(ES_DISPLAY_REQUIRED);
        INPUT[] inputs =
        [
            new() { type = INPUT_MOUSE, mi = new MOUSEINPUT { dx = 1, dwFlags = MOUSEEVENTF_MOVE } },
            new() { type = INPUT_MOUSE, mi = new MOUSEINPUT { dx = -1, dwFlags = MOUSEEVENTF_MOVE } },
        ];
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) != inputs.Length)
            Debug.WriteLine($"[Workstation] SendInput failed ({Marshal.GetLastPInvokeError()})");
    }

    /// <summary>Whether a screensaver is set in Windows, by the user or by a policy: without one there is none to start.</summary>
    public static bool IsScreensaverSet() => HasScreensaver(PolicyDesktopKey, UserDesktopKey);

    /// <summary>
    /// Whether one of these keys under HKCU names a screensaver. With none chosen, as on a new Windows 11, the value is
    /// missing.
    /// </summary>
    /// <param name="keyPaths">The keys to look in (tests use their own).</param>
    public static bool HasScreensaver(params IEnumerable<string> keyPaths) =>
        keyPaths.Any(path =>
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            return key?.GetValue("SCRNSAVE.EXE") is string { Length: > 0 };
        });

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

    [ExcludeFromCodeCoverage(Justification = "Raised only by Windows; HandleSessionSwitch is tested")]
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

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LockWorkStation();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, [In] INPUT[] inputs, int size);

    [LibraryImport("user32.dll")]
    private static partial nint GetDesktopWindow();

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint flags);
}
