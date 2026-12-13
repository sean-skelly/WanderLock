using BLEUnlockWin.Model.Services;

namespace BLEUnlockWin.Model.Proximity;

/// <summary>An unlock request, or in a dry run the request the app would have made.</summary>
public sealed record UnlockRequestEventArgs(Guid? Device, int? Rssi, bool IsSimulated);

/// <summary>What unlocking reports, for the event script, notifications and the status window.</summary>
public interface IUnlockEvents
{
    /// <summary>The plug-in was asked to unlock, or in a dry run would have been.</summary>
    event EventHandler<UnlockRequestEventArgs>? UnlockRequested;

    /// <summary>The session unlocked right after a request (the macOS <c>unlocked</c> script event).</summary>
    event EventHandler<UnlockRequestEventArgs>? Unlocked;

    /// <summary>The session was unlocked by hand while unlocking is on (the macOS <c>intruded</c> script event).</summary>
    event EventHandler? Intruded;

    /// <summary>The app should unlock but no password is stored (once per lock).</summary>
    event EventHandler? PasswordMissing;

    /// <summary>A sign-in with the stored password failed; no more requests until the next lock (once per lock).</summary>
    event EventHandler? PasswordRejected;
}

/// <summary>
/// Decides when to unlock, as the macOS AppDelegate does (<c>updatePresence</c>, <c>tryUnlockScreen</c>,
/// <c>onDisplayWake</c>, <c>onUnlock</c>, <c>lockNow</c>), and asks the sign-in plug-in
/// (<see cref="IUnlockRequester"/>) with the stored password:
/// <list type="bullet">
/// <item>only while locked, with stable close evidence, unlocking enabled and the display on;</item>
/// <item>with the display off, Wake on Proximity wakes it first and the unlock follows once it is on;
/// Wake without Unlocking stops after the wake; nothing is woken for a lock that may not be undone yet;</item>
/// <item>after Lock Screen Now, not until the device has gone away and come back (macOS <c>manualLock</c>);</item>
/// <item>after a lock the app didn't make (Win+L, idle lock), as <see cref="Settings.OtherLockUnlock"/> says:
/// by default only after away-and-back, or also when someone wakes the screen, or after a grace delay
/// (PLAN §6 decisions 10 and 15);</item>
/// <item>a few retries while still locked, since the plug-in may not be ready yet; none after the plug-in
/// reports that the stored password failed (<see cref="PasswordRejected"/>);</item>
/// <item><see cref="Unlocked"/> when the session unlocks soon after a request, otherwise
/// <see cref="Intruded"/> (the macOS <c>intruded</c> script event).</item>
/// </list>
/// Single-threaded: call <see cref="Tick"/> about once a second on the automation thread.
/// </summary>
public sealed class ProximityUnlocker : IUnlockEvents, IDisposable
{
    /// <summary>Requests per lock while it stays locked (macOS retries on wake).</summary>
    public const int MaxAttempts = 3;

    /// <summary>Time between requests while still locked.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    /// <summary>Time between display wake requests (macOS <c>minimumWakeRequestInterval</c>).</summary>
    public static readonly TimeSpan MinimumWakeInterval = TimeSpan.FromSeconds(15);

    /// <summary>After a lock the app didn't make, how long to wait while the device stays close (decision 10).</summary>
    public static readonly TimeSpan OtherLockGrace = TimeSpan.FromSeconds(30);

    /// <summary>A session unlock this soon after a request counts as the app's (macOS <c>unlockedAt + 10</c>).</summary>
    public static readonly TimeSpan UnlockAttribution = TimeSpan.FromSeconds(10);

    /// <summary>A session lock this close to the app's own lock is that lock (either order).</summary>
    private static readonly TimeSpan AppLockWindow = TimeSpan.FromSeconds(5);

    private enum LockKind { None, Automatic, Manual, Other, Simulated }

    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly ManualLock _manualLock;
    private readonly IWorkstation _workstation;
    private readonly ISessionEvents _session;
    private readonly IDisplayEvents _display;
    private readonly IUnlockRequester _requester;
    private readonly IPasswordStore _passwords;
    private readonly Func<TimeSpan> _clock;

    private readonly Func<Settings> _settings;

    private LockKind _lock;
    private TimeSpan _lockedAt;
    private LockKind _appLockKind;
    private TimeSpan? _appLockAt;
    private bool _awaySinceLock;
    private int _attempts;
    private TimeSpan? _lastAttemptAt;
    private bool _warnedNoPassword;
    private bool _passwordRejected;
    private bool _userWokeSinceLock;
    private TimeSpan? _lastWakeAt;
    private UnlockRequestEventArgs? _lastRequest;
    private TimeSpan? _lastRequestAt;
    private Guid? _device;
    private int? _rssi;
    private bool _disposed;

    public ProximityUnlocker(ProximityMonitor monitor, ProximityAutomationEngine engine, ManualLock manualLock,
        IWorkstation workstation, ISessionEvents session, IDisplayEvents display, IUnlockRequester requester,
        IPasswordStore passwords, Func<TimeSpan> clock, Func<Settings> settings)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _manualLock = manualLock ?? throw new ArgumentNullException(nameof(manualLock));
        _workstation = workstation ?? throw new ArgumentNullException(nameof(workstation));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _display = display ?? throw new ArgumentNullException(nameof(display));
        _requester = requester ?? throw new ArgumentNullException(nameof(requester));
        _passwords = passwords ?? throw new ArgumentNullException(nameof(passwords));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        _monitor.PresenceUpdated += OnPresenceUpdated;
        _engine.AutomaticallyLocked += OnAutomaticallyLocked;
        _manualLock.Locked += OnManualLock;
        _session.Locked += OnSessionLocked;
        _session.Unlocked += OnSessionUnlocked;
        _display.DisplayOn += OnDisplayOn;
    }

    /// <summary>The plug-in was asked to unlock, or in a dry run would have been.</summary>
    public event EventHandler<UnlockRequestEventArgs>? UnlockRequested;

    /// <summary>The session unlocked right after a request (the macOS <c>unlocked</c> script event).</summary>
    public event EventHandler<UnlockRequestEventArgs>? Unlocked;

    /// <summary>The session was unlocked by hand while unlocking is on (the macOS <c>intruded</c> script event).</summary>
    public event EventHandler? Intruded;

    /// <summary>The app should unlock but no password is stored (once per lock; macOS "Password is not set.").</summary>
    public event EventHandler? PasswordMissing;

    /// <summary>A sign-in with the stored password failed; no more requests until the next lock (once per lock).</summary>
    public event EventHandler? PasswordRejected;

    /// <summary>Retry, the grace delay and the unlock after a display wake. Call about once a second.</summary>
    public void Tick() => TryUnlock();

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _monitor.PresenceUpdated -= OnPresenceUpdated;
        _engine.AutomaticallyLocked -= OnAutomaticallyLocked;
        _manualLock.Locked -= OnManualLock;
        _session.Locked -= OnSessionLocked;
        _session.Unlocked -= OnSessionUnlocked;
        _display.DisplayOn -= OnDisplayOn;
    }

    private void OnPresenceUpdated(object? sender, PresenceUpdate update)
    {
        if (update.ShouldLock)
        {
            // Gone away since the lock: the Lock Screen Now and Win+L rules are satisfied on return,
            // and the return earns a fresh set of attempts.
            _awaySinceLock = true;
            _attempts = 0;
            _lastAttemptAt = null;
            return;
        }

        if (update.ShouldUnlock)
        {
            _device = update.Device;
            _rssi = update.Rssi;
            TryUnlock();
        }
    }

    private void OnAutomaticallyLocked(object? sender, AutomaticLockEventArgs e)
    {
        if (e.Strategy != UnlockStrategy.LockWorkstation)
            return; // only the display went off; the engine wakes it on return
        if (e.IsSimulated)
            StartLock(LockKind.Simulated);
        else
            AppLocked(LockKind.Automatic);
    }

    private void OnManualLock(object? sender, EventArgs e) => AppLocked(LockKind.Manual);

    private void AppLocked(LockKind kind)
    {
        var now = _clock();
        // Windows may report the session lock before or after the app's own event.
        if (_lock == LockKind.Other && now - _lockedAt <= AppLockWindow)
        {
            _lock = kind;
            return;
        }
        _appLockKind = kind;
        _appLockAt = now;
    }

    private void OnSessionLocked(object? sender, EventArgs e)
    {
        var now = _clock();
        var kind = _appLockAt is { } at && now - at <= AppLockWindow ? _appLockKind : LockKind.Other;
        _appLockAt = null;
        StartLock(kind);
    }

    private void StartLock(LockKind kind)
    {
        _lock = kind;
        _lockedAt = _clock();
        _awaySinceLock = false;
        _attempts = 0;
        _lastAttemptAt = null;
        _warnedNoPassword = false;
        _passwordRejected = false;
        _userWokeSinceLock = false;
        _lastRequest = null;
        _lastRequestAt = null;
    }

    private void OnSessionUnlocked(object? sender, EventArgs e)
    {
        var now = _clock();
        if (_lastRequest is { } request && _lastRequestAt is { } at && now - at <= UnlockAttribution)
            Unlocked?.Invoke(this, request);
        else if (_settings().UnlockEnabled)
            Intruded?.Invoke(this, EventArgs.Empty);

        _lock = LockKind.None;
        _lastRequest = null;
        _lastRequestAt = null;
    }

    private void OnDisplayOn(object? sender, EventArgs e)
    {
        // A display that comes on soon after the app's own wake request is that wake; any other is someone at the PC.
        var ours = _lastWakeAt is { } woke && _clock() - woke <= MinimumWakeInterval;
        if (!ours && _lock != LockKind.None)
            _userWokeSinceLock = true;
        _lastWakeAt = null;
    }

    /// <summary>Whether this lock's own rule lets the device's presence undo it (decisions 10 and 15).</summary>
    private bool MayUndo(Settings settings, TimeSpan now) => _lock switch
    {
        LockKind.Manual => _awaySinceLock,
        LockKind.Other => _awaySinceLock || settings.OtherLockUnlock switch
        {
            OtherLockUnlock.ScreenWake => _userWokeSinceLock,
            OtherLockUnlock.AfterDelay => now - _lockedAt >= OtherLockGrace,
            _ => false,
        },
        _ => true,
    };

    private void TryUnlock()
    {
        var now = _clock();
        if (_lock == LockKind.None && _workstation.IsLocked && !_workstation.IsSimulated)
            StartLock(LockKind.Other); // locked before the app knew (e.g. started on a locked session)
        if (_lock == LockKind.None)
            return;
        if (!_monitor.Presence || !_monitor.HasStableUnlockEvidence())
            return;

        var settings = _settings();
        if (!MayUndo(settings, now))
            return; // nor wake: that would only keep the lock screen lit

        if (!_display.IsDisplayOn)
        {
            if (settings.WakeOnProximity && (_lastWakeAt is not { } woke || now - woke >= MinimumWakeInterval))
            {
                _lastWakeAt = now;
                _workstation.WakeDisplay();
            }
            return; // the unlock follows on a later tick, once the display is on
        }

        if (!settings.UnlockEnabled || settings.WakeWithoutUnlocking)
            return;

        if (_lock == LockKind.Simulated)
        {
            _lock = LockKind.None;
            UnlockRequested?.Invoke(this, new UnlockRequestEventArgs(_device, _rssi, IsSimulated: true));
            return;
        }

        if (!_workstation.IsLocked || _attempts >= MaxAttempts || _passwordRejected)
            return;
        if (_lastAttemptAt is { } last && now - last < RetryInterval)
            return;
        if (!_requester.IsAvailable)
            return;

        var password = _passwords.Read();
        if (password is null)
        {
            if (!_warnedNoPassword)
            {
                _warnedNoPassword = true;
                PasswordMissing?.Invoke(this, EventArgs.Empty);
            }
            return;
        }

        _attempts++;
        _lastAttemptAt = now;
        var result = _requester.RequestUnlock(password);
        if (result == UnlockRequestResult.PasswordRejected)
        {
            // The plug-in won't try a password that already failed (Windows locks accounts out after repeated failures).
            _passwordRejected = true;
            PasswordRejected?.Invoke(this, EventArgs.Empty);
            return;
        }
        _lastRequestAt = now;
        _lastRequest = new UnlockRequestEventArgs(_device, _rssi, IsSimulated: false);
        UnlockRequested?.Invoke(this, _lastRequest);
    }
}
