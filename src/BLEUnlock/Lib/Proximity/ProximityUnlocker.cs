namespace BLEUnlock.Proximity;

/// <summary>An unlock request, or in a dry run the request the app would have made.</summary>
public sealed record UnlockRequest(Guid? Device, int? Rssi, bool IsSimulated);

/// <summary>
/// Decides when to unlock, as the macOS AppDelegate does (<c>updatePresence</c>, <c>tryUnlockScreen</c>,
/// <c>onDisplayWake</c>, <c>onUnlock</c>, <c>lockNow</c>), and asks the sign-in plug-in
/// (<see cref="IUnlockRequester"/>) with the stored password:
/// <list type="bullet">
/// <item>only while locked, with stable close evidence, unlocking enabled and the display on, and not while the lock
/// rule holds (any away: one device away while another is close);</item>
/// <item>only with devices that may unlock: a device followed by name only locks unless
/// <see cref="Settings.UnlockWithDevicesFollowedByName"/> is on (PLAN §6 decision 16), and neither wakes nor is named;</item>
/// <item>with the display off, Wake on Proximity wakes it first and the unlock follows once it is on;
/// Wake without Unlocking stops after the wake; nothing is woken for a lock that may not be undone yet;</item>
/// <item>after Lock Screen Now, not until the device has gone away and come back (macOS <c>manualLock</c>);</item>
/// <item>after a lock the app didn't make (Win+L, idle lock), as <see cref="Settings.OtherLockUnlock"/> says:
/// by default only after away-and-back, or also when someone wakes the screen, or after a grace delay
/// (PLAN §6 decisions 10 and 15);</item>
/// <item>a few retries while still locked, since the plug-in may not be ready yet; none after the plug-in
/// reports that the stored password failed (<see cref="IAutomationReaction.PasswordRejected"/>);</item>
/// <item><see cref="IAutomationReaction.Unlocked"/> when the session unlocks soon after a request, otherwise
/// <see cref="IAutomationReaction.Intruded"/> (the macOS <c>intruded</c> script event).</item>
/// </list>
/// It is the last step of the decision path (monitor, engine, unlocker) and also hears Lock Screen Now and session
/// locks and unlocks; it tells the parts that react (<see cref="IAutomationReaction"/>) once it has acted. What it
/// knows about the current lock is in <see cref="SessionLock"/>, a new one for each lock.
/// Single-threaded: call <see cref="Tick"/> about once a second on the automation thread.
/// </summary>
public sealed class ProximityUnlocker : IDisposable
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

    /// <param name="UntilReturn">
    /// The app started the screensaver: Windows may lock the session with it much later, so however long that takes it is
    /// this lock, until the device is back.
    /// </param>
    private readonly record struct AppLock(LockKind Kind, TimeSpan At, bool UntilReturn);

    private readonly ProximityMonitor _monitor;
    private readonly IWorkstation _workstation;
    private readonly IDisplayEvents _display;
    private readonly IUnlockRequester _requester;
    private readonly IUnlockSupport _support;
    private readonly IPasswordStore _passwords;
    private readonly Func<TimeSpan> _clock;

    private readonly Func<Settings> _settings;
    private readonly IAutomationReaction _reactions;

    private SessionLock? _lock; // null while unlocked
    private AppLock? _appLock; // the app's own lock, until Windows reports it
    private TimeSpan? _lastWakeAt;
    private Guid? _device;
    private int? _rssi;
    private readonly IDisposable _engineListening;
    private readonly IDisposable _manualLockListening;
    private readonly IDisposable _sessionListening;
    private readonly IDisposable _displayListening;
    private bool _disposed;

    public ProximityUnlocker(ProximityMonitor monitor, ProximityAutomationEngine engine, ManualLock manualLock,
        IWorkstation workstation, ISessionEvents session, IDisplayEvents display, IUnlockRequester requester,
        IUnlockSupport support, IPasswordStore passwords, Func<TimeSpan> clock, Func<Settings> settings,
        IAutomationReaction reactions)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(manualLock);
        _workstation = workstation ?? throw new ArgumentNullException(nameof(workstation));
        ArgumentNullException.ThrowIfNull(session);
        _display = display ?? throw new ArgumentNullException(nameof(display));
        _requester = requester ?? throw new ArgumentNullException(nameof(requester));
        _support = support ?? throw new ArgumentNullException(nameof(support));
        _passwords = passwords ?? throw new ArgumentNullException(nameof(passwords));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _reactions = reactions ?? throw new ArgumentNullException(nameof(reactions));

        _engineListening = engine.Listen(OnPresenceUpdated, OnAutomaticallyLocked); // the decision path: monitor, engine, unlocker
        _manualLockListening = manualLock.Listen(OnManualLock);
        _sessionListening = session.Listen(OnSessionLocked, OnSessionUnlocked);
        _displayListening = _display.Listen(OnDisplayOn);
    }

    /// <summary>Retry, the grace delay and the unlock after a display wake. Call about once a second.</summary>
    public void Tick() => TryUnlock();

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _engineListening.Dispose();
        _manualLockListening.Dispose();
        _sessionListening.Dispose();
        _displayListening.Dispose();
    }

    private void OnPresenceUpdated(PresenceUpdate update)
    {
        if (update.ShouldLock)
        {
            _lock?.DeviceWentAway();
            return;
        }

        if (update.ShouldUnlock)
        {
            // A screensaver that hasn't locked the session by now probably won't: a later lock is someone else's.
            if (_appLock is { UntilReturn: true } started)
                _appLock = started with { At = _clock(), UntilReturn = false };
            _device = update.Device;
            _rssi = update.Rssi;
            TryUnlock();
        }
    }

    private void OnAutomaticallyLocked(AutomaticLock locked)
    {
        if (locked.Outcome == LockOutcome.DisplayOff)
            return; // only the display went off; the engine wakes it on return
        if (locked.IsSimulated)
            _lock = new SessionLock(LockKind.Simulated, _clock());
        else
            AppLocked(LockKind.Automatic, locked.Outcome);
    }

    private void OnManualLock(LockOutcome outcome)
    {
        AppLocked(LockKind.Manual, outcome);
        _reactions.ManuallyLocked(outcome);
    }

    private void AppLocked(LockKind kind, LockOutcome outcome)
    {
        var now = _clock();
        // Windows may report the session lock before or after the app's own event.
        if (_lock is { Kind: LockKind.Other } reported && now - reported.LockedAt <= AppLockWindow)
        {
            reported.Kind = kind;
            return;
        }
        _appLock = new AppLock(kind, now, UntilReturn: outcome == LockOutcome.ScreensaverStarted);
    }

    private void OnSessionLocked()
    {
        var now = _clock();
        var kind = _appLock is { } own && (own.UntilReturn || now - own.At <= AppLockWindow) ? own.Kind : LockKind.Other;
        _appLock = null;
        _lock = new SessionLock(kind, now);
        _reactions.SessionLocked(kind);
    }

    private void OnSessionUnlocked()
    {
        var request = _lock?.RequestBehindUnlockAt(_clock());
        _lock = null;

        if (request is not null)
            _reactions.Unlocked(request);
        else if (_settings().UnlockEnabled)
            _reactions.Intruded();
        _reactions.SessionUnlocked();
    }

    private void OnDisplayOn()
    {
        // A display that comes on soon after the app's own wake request is that wake; any other is someone at the PC.
        var ours = _lastWakeAt is { } woke && _clock() - woke <= MinimumWakeInterval;
        if (!ours)
            _lock?.UserWokeTheScreen();
        _lastWakeAt = null;
    }

    private void TryUnlock()
    {
        var now = _clock();
        if (_lock is null && _workstation.IsLocked && !_workstation.IsSimulated)
            _lock = new SessionLock(LockKind.Other, now); // locked before the app knew (e.g. started on a locked session)
        if (_lock is not { } current)
            return;
        var settings = _settings();
        // A device followed by name may only lock, unless the user allows it (PLAN §6 decision 16).
        if (!_monitor.MayUnlock(settings.MayUnlockWith))
            return;
        // Lock takes precedence when both rules hold (any away with any close: one device away, another close), as in
        // the engine and macOS updatePresence; the device that left must come back first.
        if (_monitor.ShouldLock)
            return;
        if (_device is not { } named || !settings.MayUnlockWith(named)) // the request names a device that may unlock
            (_device, _rssi) = _monitor.StrongestUnlockingDevice(settings.MayUnlockWith) is { } strongest
                ? (strongest.Device, strongest.Rssi)
                : ((Guid?)null, (int?)null);

        if (!current.MayBeUndone(settings.OtherLockUnlock, now))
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

        if (current.Kind == LockKind.Simulated)
        {
            _lock = null;
            _reactions.UnlockRequested(new UnlockRequest(_device, _rssi, IsSimulated: true));
            return;
        }

        if (!_workstation.IsLocked || !current.MayAttempt(now) || !_support.IsInstalled)
            return;

        var password = _passwords.Read();
        if (password is null)
        {
            if (current.ShouldWarnAboutMissingPassword())
                _reactions.PasswordMissing();
            return;
        }

        current.AttemptMade(now);
        var result = _requester.RequestUnlock(password);
        if (result == UnlockRequestResult.PasswordRejected)
        {
            current.PasswordWasRejected();
            _reactions.PasswordRejected();
            return;
        }
        if (result == UnlockRequestResult.NotSent)
            return; // the plug-in didn't take it, so an unlock now is someone else's; a later tick may try again
        var request = new UnlockRequest(_device, _rssi, IsSimulated: false);
        current.Requested(request, now);
        _reactions.UnlockRequested(request);
    }
}
