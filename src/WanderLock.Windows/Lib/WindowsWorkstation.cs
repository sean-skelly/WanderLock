using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WanderLock.Windows;

/// <summary>
/// Locks the workstation and controls the display through Win32, and tracks whether the session is
/// locked: as it is at the start, then from <see cref="SystemEvents.SessionSwitch"/>.
/// </summary>
public sealed partial class WindowsWorkstation : IWorkstation, IDisposable
{
    /// <summary>
    /// How long Windows gets to report a lock it accepted. After that it is asked whether the session is locked.
    /// </summary>
    public static readonly TimeSpan ConfirmWithin = TimeSpan.FromSeconds(5);

    private readonly ILog _log;
    private readonly Func<bool> _startLock;
    private readonly Func<bool> _asksIfLocked;
    private readonly Func<TimeSpan> _clock;
    private readonly Lock _gate = new(); // Windows reports session switches on another thread
    private volatile bool _isLocked;
    private LockProgress _progress; // of the last lock that Windows accepted
    private TimeSpan _startedAt;
    private bool _disposed;

    /// <summary>For the session the app runs in, which may be locked already.</summary>
    [ExcludeFromCodeCoverage(Justification = "Asks Windows; SaysLocked and the other constructor are tested")]
    public WindowsWorkstation(ILog log) : this(log, () => StartLock(log), () => IsSessionLocked(log), MonotonicClock.Now)
    {
    }

    /// <param name="log">Told when Windows refuses something.</param>
    /// <param name="startLock">Asks Windows to lock the session; false if it refuses.</param>
    /// <param name="asksIfLocked">Asks Windows whether the session is locked now; false if Windows doesn't know.</param>
    /// <param name="clock">Monotonic time source.</param>
    public WindowsWorkstation(ILog log, Func<bool> startLock, Func<bool> asksIfLocked, Func<TimeSpan> clock)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _startLock = startLock ?? throw new ArgumentNullException(nameof(startLock));
        _asksIfLocked = asksIfLocked ?? throw new ArgumentNullException(nameof(asksIfLocked));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _isLocked = asksIfLocked();
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public bool IsLocked => _isLocked;

    public bool Lock()
    {
        // Before the call, because Windows may report the lock before it returns.
        lock (_gate)
            (_progress, _startedAt) = (LockProgress.Started, _clock());
        var accepted = _startLock();
        lock (_gate)
        {
            // LockWorkStation is asynchronous; record the lock now so a second check can't lock again
            // before the SessionLock notification arrives. CheckLock finds out if it never does.
            if (_progress == LockProgress.Started)
                (_progress, _isLocked) = accepted ? (LockProgress.Started, true) : (LockProgress.None, _isLocked);
        }
        return accepted;
    }

    public LockProgress CheckLock()
    {
        lock (_gate)
        {
            if (_progress != LockProgress.Started || _clock() - _startedAt < ConfirmWithin)
                return _progress;
        }
        var isLocked = _asksIfLocked();
        lock (_gate)
        {
            if (_progress == LockProgress.Started) // otherwise Windows reported it in the meantime
                (_progress, _isLocked) = (isLocked ? LockProgress.Locked : LockProgress.Failed, isLocked);
            return _progress;
        }
    }

    [ExcludeFromCodeCoverage(Justification = "Calls Win32 LockWorkStation, which would lock the test machine")]
    private static bool StartLock(ILog log)
    {
        if (LockWorkStation())
            return true;
        log.Info($"LockWorkStation failed, Windows error {Marshal.GetLastPInvokeError()}");
        return false;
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
            _log.Info($"Waking the display failed, Windows error {Marshal.GetLastPInvokeError()}");
    }

    /// <summary>Whether the session flags Windows gives for a session (<c>WTSINFOEX</c>) mean that it is locked.</summary>
    public static bool SaysLocked(int sessionFlags) => sessionFlags == WTS_SESSIONSTATE_LOCK;

    [ExcludeFromCodeCoverage(Justification = "Asks Windows about the session the tests run in")]
    private static bool IsSessionLocked(ILog log)
    {
        if (!WTSQuerySessionInformationW(0, WTS_CURRENT_SESSION, WTSSessionInfoEx, out var buffer, out _))
        {
            log.Info($"Whether the PC is locked is unknown, Windows error {Marshal.GetLastPInvokeError()}");
            return false;
        }
        try
        {
            return SaysLocked(Marshal.PtrToStructure<WTSINFOEX>(buffer).SessionFlags);
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    /// <summary>
    /// Update the locked state from a session-switch notification.
    /// </summary>
    public void HandleSessionSwitch(SessionSwitchReason reason)
    {
        if (reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock))
            return;
        lock (_gate)
        {
            _isLocked = reason == SessionSwitchReason.SessionLock;
            if (_progress == LockProgress.Started) // an unlock too: it must have been locked
                _progress = LockProgress.Locked;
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
    private const nint MONITOR_OFF = 2;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;
    private const uint INPUT_MOUSE = 0;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const int WTS_CURRENT_SESSION = -1;
    private const int WTSSessionInfoEx = 25;
    private const int WTS_SESSIONSTATE_LOCK = 0;

    /// <summary>The start of WTSINFOEX; its union is aligned to 8 bytes.</summary>
    [StructLayout(LayoutKind.Explicit)]
    private struct WTSINFOEX
    {
        [FieldOffset(0)] public uint Level;
        [FieldOffset(8)] public uint SessionId;
        [FieldOffset(12)] public int SessionState;
        [FieldOffset(16)] public int SessionFlags;
    }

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

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint flags);

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformationW(nint server, int session, int infoClass, out nint buffer, out int bytes);

    [LibraryImport("wtsapi32.dll")]
    private static partial void WTSFreeMemory(nint memory);
}
