namespace WanderLock.Proximity;

/// <summary>An unlock request, or in a dry run the request the app would have made.</summary>
public sealed record UnlockRequest(Guid? Device, int? Rssi, bool IsSimulated);

/// <summary>
/// Decides when to unlock, as the macOS AppDelegate does (<c>updatePresence</c>, <c>tryUnlockScreen</c>,
/// <c>onDisplayWake</c>, <c>onUnlock</c>), and asks the sign-in plug-in
/// (<see cref="IUnlockRequester"/>) with the stored password:
/// <list type="bullet">
/// <item>only while locked, with stable close evidence, unlocking enabled and the display on, and not while the lock
/// rule holds (any away: one device away while another is close);</item>
/// <item>only with devices that may unlock: a device followed by name only locks unless
/// <see cref="Settings.UnlockWithDevicesFollowedByName"/> is on (DECISIONS.md 16), and neither wakes nor is named;</item>
/// <item>with the display off, Wake the Display (<see cref="Settings.WakeDisplayWhenBack"/>) wakes it first and the unlock follows
/// once it is on; with unlocking off it stops there; nothing is woken for a lock that may not be undone yet;</item>
/// <item>after a lock the app didn't make (Win+L, idle lock), as <see cref="Settings.OtherLockUnlock"/> says:
/// by default only after away-and-back, or also when someone wakes the screen, or never (DECISIONS.md 15). A user who
/// had already left when the PC locked (<see cref="ProximityMonitor.UserHasLeft"/>) only has to come back. A device that
/// counts as away after a sleep or a Bluetooth problem, without having been close since, hasn't gone away;</item>
/// <item>a few retries while still locked, since the plug-in may not be ready yet; none after the plug-in
/// reports that the stored password failed (<see cref="IAutomationReaction.PasswordRejected"/>);</item>
/// <item><see cref="IAutomationReaction.Unlocked"/> when the session unlocks soon after a request, otherwise
/// <see cref="IAutomationReaction.UnlockedManually"/> (the <c>unlocked-manually</c> script event).</item>
/// </list>
/// It is the last step of the decision path (monitor, engine, unlocker) and also hears session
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

    /// <summary>A session unlock this soon after a request counts as the app's (macOS <c>unlockedAt + 10</c>).</summary>
    public static readonly TimeSpan UnlockAttribution = TimeSpan.FromSeconds(10);

    /// <summary>A session lock this close to the app's own lock is that lock (either order).</summary>
    private static readonly TimeSpan AppLockWindow = TimeSpan.FromSeconds(5);

    /// <summary>A longer time between two ticks means that the app hung or the PC slept.</summary>
    private static readonly TimeSpan LongestTickGap = TimeSpan.FromSeconds(3);

    /// <summary>How long after such a gap a lock may still be one from during the gap, heard late.</summary>
    private static readonly TimeSpan CatchUpTime = TimeSpan.FromSeconds(5);

    private readonly ProximityMonitor _monitor;
    private readonly IWorkstation _workstation;
    private readonly IDisplayEvents _display;
    private readonly IIdleTimeSource _idle;
    private readonly IUnlockRequester _requester;
    private readonly IUnlockSupport _support;
    private readonly IPasswordStore _passwords;
    private readonly Func<TimeSpan> _clock;

    private readonly Func<Settings> _settings;
    private readonly IAutomationReaction _reactions;

    private SessionLock? _lock; // null while unlocked
    private TimeSpan? _appLockedAt; // the app's own lock, until Windows reports it
    private TimeSpan? _lastWakeAt;
    private TimeSpan? _lastTickAt;
    private TimeSpan _tickingSince; // without a gap
    private Guid? _device;
    private int? _rssi;
    private readonly IDisposable _engineListening;
    private readonly IDisposable _sessionListening;
    private readonly IDisposable _displayListening;
    private bool _disposed;

    public ProximityUnlocker(ProximityMonitor monitor, ProximityAutomationEngine engine,
        IWorkstation workstation, ISessionEvents session, IDisplayEvents display, IIdleTimeSource idle, IUnlockRequester requester,
        IUnlockSupport support, IPasswordStore passwords, Func<TimeSpan> clock, Func<Settings> settings,
        IAutomationReaction reactions)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        ArgumentNullException.ThrowIfNull(engine);
        _workstation = workstation ?? throw new ArgumentNullException(nameof(workstation));
        ArgumentNullException.ThrowIfNull(session);
        _display = display ?? throw new ArgumentNullException(nameof(display));
        _idle = idle ?? throw new ArgumentNullException(nameof(idle));
        _requester = requester ?? throw new ArgumentNullException(nameof(requester));
        _support = support ?? throw new ArgumentNullException(nameof(support));
        _passwords = passwords ?? throw new ArgumentNullException(nameof(passwords));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _reactions = reactions ?? throw new ArgumentNullException(nameof(reactions));

        _engineListening = engine.Listen(OnPresenceUpdated, OnAutomaticallyLocked); // the decision path: monitor, engine, unlocker
        _sessionListening = session.Listen(OnSessionLocked, OnSessionUnlocked);
        _displayListening = _display.Listen(OnDisplayOn);
    }

    /// <summary>Retry, and unlock after a display wake. Call about once a second.</summary>
    public void Tick()
    {
        var now = _clock();
        if (!TickedJustBefore(now))
            _tickingSince = now;
        _lastTickAt = now;
        TryUnlock();
    }

    private bool TickedJustBefore(TimeSpan now) => _lastTickAt is { } last && now - last <= LongestTickGap;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _engineListening.Dispose();
        _sessionListening.Dispose();
        _displayListening.Dispose();
    }

    private void OnPresenceUpdated(PresenceUpdate update)
    {
        if (update.IsAway)
        {
            if (_monitor.SawDeparture)
                _lock?.DeviceWentAway();
            return;
        }

        if (update.IsBack)
        {
            _device = update.Device;
            _rssi = update.Rssi;
            TryUnlock();
        }
    }

    private void OnAutomaticallyLocked(AwayAction locked)
    {
        if (locked.Outcome == AwayOutcome.DisplayOff)
            return; // only the display went off; the engine wakes it on return
        if (locked.IsSimulated)
            _lock = new SessionLock(LockKind.Simulated, _clock());
        else
            AppLocked();
    }

    private void AppLocked()
    {
        var now = _clock();
        // Windows may report the session lock before or after the app's own event.
        if (_lock is { Kind: LockKind.Other } reported && now - reported.LockedAt <= AppLockWindow)
        {
            reported.Kind = LockKind.Automatic;
            return;
        }
        _appLockedAt = now;
    }

    private void OnSessionLocked()
    {
        var now = _clock();
        var kind = _appLockedAt is { } at && now - at <= AppLockWindow ? LockKind.Automatic : LockKind.Other;
        _appLockedAt = null;
        var isNews = _lock is null;
        _lock = new SessionLock(kind, now);
        var hadLeft = kind == LockKind.Other && isNews && HadLeftBefore(now);
        if (hadLeft)
            _lock.DeviceWentAway();
        _reactions.SessionLocked(byApp: kind == LockKind.Automatic, hadLeft);
    }

    /// <summary>
    /// Whether the user had already left when Windows locked the PC now. Win+L never counts, because pressing it is
    /// using the PC; so a lock that may be heard late, when that was longer ago, doesn't count either.
    /// </summary>
    private bool HadLeftBefore(TimeSpan now) =>
        TickedJustBefore(now) && now - _tickingSince >= CatchUpTime && _monitor.UserHasLeft(_idle.GetIdleTime());

    private void OnSessionUnlocked()
    {
        var request = _lock?.RequestBehindUnlockAt(_clock());
        _lock = null;

        if (request is not null)
            _reactions.Unlocked(request);
        else if (_settings().MayUnlock)
            _reactions.UnlockedManually();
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

    /// <summary>
    /// A device is close, but the PC stays locked. With unlocking off that is the reason, whatever else is in the way.
    /// </summary>
    private void HeldBack(SessionLock current, UnlockObstacle why)
    {
        if (!_settings().MayUnlock)
            why = _settings().IsFromNewerVersion ? UnlockObstacle.NewerSettings : UnlockObstacle.TurnedOff;
        if (current.ShouldReport(why))
            _reactions.UnlockHeldBack(why);
    }

    private void TryUnlock()
    {
        var now = _clock();
        // Locked before the app knew (e.g. started on a locked session). Not while Windows has yet to report the app's
        // own lock: it may come to nothing, and the next try must not be taken for someone else's.
        var awaitsOwnLock = _appLockedAt is { } at && now - at <= AppLockWindow;
        if (_lock is null && !awaitsOwnLock && _workstation.IsLocked && !_workstation.IsSimulated)
            _lock = new SessionLock(LockKind.Other, now);
        if (_lock is not { } current)
            return;
        var settings = _settings();
        // A device followed by name may only lock, unless the user allows it (DECISIONS.md 16).
        if (!_monitor.MayUnlock(settings.MayUnlockWith))
        {
            if (_monitor.HasStableUnlockEvidence())
                HeldBack(current, UnlockObstacle.DeviceOnlyLocks);
            else if (_monitor.StrongestUnlockingDevice(settings.MayUnlockWith) is not null) // close, but not enough
                HeldBack(current, UnlockObstacle.AnotherDeviceNotClose);
            return;
        }
        // Lock takes precedence when both rules hold (any away with any close: one device away, another close), as in
        // the engine and macOS updatePresence; the device that left must come back first.
        if (_monitor.IsAway)
        {
            HeldBack(current, UnlockObstacle.AnotherDeviceAway);
            return;
        }
        if (_device is not { } named || !settings.MayUnlockWith(named)) // the request names a device that may unlock
            (_device, _rssi) = _monitor.StrongestUnlockingDevice(settings.MayUnlockWith) is { } strongest
                ? (strongest.Device, strongest.Rssi)
                : ((Guid?)null, (int?)null);

        if (!current.MayBeUndone(settings.OtherLockUnlock))
        {
            HeldBack(current, UnlockObstacle.NotLockedByTheApp);
            return; // nor wake: that would only keep the lock screen lit
        }

        if (!_display.IsDisplayOn)
        {
            if (!settings.WakeDisplayWhenBack)
            {
                HeldBack(current, UnlockObstacle.DisplayOff);
            }
            else if (_lastWakeAt is not { } woke || now - woke >= MinimumWakeInterval)
            {
                var isRetry = _lastWakeAt is not null; // the last one didn't turn it on
                _lastWakeAt = now;
                _workstation.WakeDisplay();
                if (!isRetry)
                    _reactions.LockedDisplayWoken(_workstation.IsSimulated);
            }
            return; // the unlock follows on a later tick, once the display is on
        }

        if (!settings.MayUnlock)
        {
            HeldBack(current, UnlockObstacle.TurnedOff);
            return;
        }

        if (current.Kind == LockKind.Simulated)
        {
            _lock = null;
            _reactions.UnlockRequested(new UnlockRequest(_device, _rssi, IsSimulated: true));
            return;
        }

        if (!_workstation.IsLocked)
            return;
        if (!_support.IsInstalled)
        {
            HeldBack(current, UnlockObstacle.NotInstalled);
            return;
        }
        if (_support.RequiresUpdate)
        {
            HeldBack(current, UnlockObstacle.NeedsUpdate);
            return;
        }
        if (!current.MayAttempt(now))
        {
            if (current.HasGivenUp(now))
                HeldBack(current, UnlockObstacle.GaveUp);
            return;
        }

        if (!_passwords.HasPassword)
        {
            WarnAboutMissingPassword(current);
            return;
        }

        current.AttemptMade(now);
        var answer = _requester.RequestUnlock();
        var result = answer.Result;
        if (result == UnlockRequestResult.NoPassword) // there is one, but the plug-in can't read it
        {
            WarnAboutMissingPassword(current);
            return;
        }
        if (result == UnlockRequestResult.PasswordRejected)
        {
            current.PasswordWasRejected();
            _reactions.PasswordRejected(answer);
            return;
        }
        if (result != UnlockRequestResult.Sent)
        {
            // The plug-in didn't take it, so an unlock now is someone else's; a later tick may try again.
            if (current.ShouldReportNotSent(result))
                _reactions.UnlockNotSent(answer);
            return;
        }
        var request = new UnlockRequest(_device, _rssi, IsSimulated: false);
        current.Requested(request, now);
        _reactions.UnlockRequested(request);
    }

    /// <summary>Say so once per lock.</summary>
    private void WarnAboutMissingPassword(SessionLock current)
    {
        if (current.ShouldWarnAboutMissingPassword())
            _reactions.PasswordMissing();
    }
}
