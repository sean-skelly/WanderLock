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

    private readonly ProximityMonitor _monitor;
    private readonly IWorkstation _workstation;
    private readonly IDisplayEvents _display;
    private readonly IUnlockRequester _requester;
    private readonly IPasswordStore _passwords;
    private readonly Func<TimeSpan> _clock;

    private readonly Func<Settings> _settings;
    private readonly IAutomationReaction _reactions;

    private SessionLock? _lock; // null while unlocked
    private (LockKind Kind, TimeSpan At)? _appLock; // the app's own lock, until Windows reports it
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
        IPasswordStore passwords, Func<TimeSpan> clock, Func<Settings> settings, IAutomationReaction? reactions = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(manualLock);
        _workstation = workstation ?? throw new ArgumentNullException(nameof(workstation));
        ArgumentNullException.ThrowIfNull(session);
        _display = display ?? throw new ArgumentNullException(nameof(display));
        _requester = requester ?? throw new ArgumentNullException(nameof(requester));
        _passwords = passwords ?? throw new ArgumentNullException(nameof(passwords));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _reactions = reactions ?? AutomationReactions.None;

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
            _device = update.Device;
            _rssi = update.Rssi;
            TryUnlock();
        }
    }

    private void OnAutomaticallyLocked(AutomaticLock locked)
    {
        if (!locked.LockedSession)
            return; // only the display went off; the engine wakes it on return
        if (locked.IsSimulated)
            _lock = new SessionLock(LockKind.Simulated, _clock());
        else
            AppLocked(LockKind.Automatic);
    }

    private void OnManualLock()
    {
        AppLocked(LockKind.Manual);
        _reactions.ManuallyLocked();
    }

    private void AppLocked(LockKind kind)
    {
        var now = _clock();
        // Windows may report the session lock before or after the app's own event.
        if (_lock is { Kind: LockKind.Other } reported && now - reported.LockedAt <= AppLockWindow)
        {
            reported.Kind = kind;
            return;
        }
        _appLock = (kind, now);
    }

    private void OnSessionLocked()
    {
        var now = _clock();
        var kind = _appLock is { } own && now - own.At <= AppLockWindow ? own.Kind : LockKind.Other;
        _appLock = null;
        _lock = new SessionLock(kind, now);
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
        if (!_monitor.Presence || !_monitor.HasStableUnlockEvidence())
            return;
        // Lock takes precedence when both rules hold (any away with any close: one device away, another close), as in
        // the engine and macOS updatePresence; the device that left must come back first.
        if (_monitor.ShouldLock)
            return;

        var settings = _settings();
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

        if (!_workstation.IsLocked || !current.MayAttempt(now) || !_requester.IsAvailable)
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
