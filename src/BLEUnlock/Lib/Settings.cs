using System.Text.Json.Serialization;

namespace BLEUnlock;

/// <summary>
/// Which monitored devices must be close before the PC counts as attended (macOS "Unlock" device logic).
/// </summary>
public enum UnlockDeviceLogic
{
    /// <summary>Any one monitored device close is enough.</summary>
    AnyClose = 0,
    /// <summary>Every monitored device must be close.</summary>
    AllClose = 1,
}

/// <summary>
/// Which monitored devices must be away before the PC locks (macOS "Lock" device logic).
/// </summary>
public enum LockDeviceLogic
{
    /// <summary>Lock only when every monitored device is away or lost.</summary>
    AllAway = 0,
    /// <summary>Lock when any one monitored device is away or lost.</summary>
    AnyAway = 1,
}

/// <summary>
/// What happens when the user walks away (PLAN §4 Risk 1). Windows cannot type a password
/// on the secure desktop, so "unlock" means undoing whichever action was taken.
/// </summary>
public enum UnlockStrategy
{
    /// <summary>Option A (default): lock the workstation; the user signs in as usual on return.</summary>
    LockWorkstation = 0,
    /// <summary>Option B: turn the display off without locking, and back on when the user returns. Weaker security.</summary>
    BlankScreen = 1,
}

public static class UnlockStrategyExtensions
{
    /// <summary>
    /// Whether the strategy locks the session, rather than only turning the display off. Only the
    /// engine asks, before it acts: what came of it is <see cref="LockOutcome"/>. A value this
    /// version doesn't know (a hand-edited settings file) is a lock, as the engine performs it.
    /// </summary>
    public static bool LocksSession(this UnlockStrategy strategy) => strategy != UnlockStrategy.BlankScreen;
}

/// <summary>
/// When a lock the app didn't make (Win+L, Windows' idle lock) is undone while the device is close
/// (PLAN §6 decisions 10 and 15). A phone left on the desk must not undo it by default.
/// </summary>
public enum OtherLockUnlock
{
    /// <summary>Default: only once the device has gone away and come back.</summary>
    AwayAndBack = 0,
    /// <summary>Also when someone wakes the screen with the device close (as the macOS app does); the app's own
    /// Wake on Proximity doesn't count.</summary>
    ScreenWake = 1,
    /// <summary>Also after a grace delay (<c>ProximityUnlocker.OtherLockGrace</c>) with the device still close.</summary>
    AfterDelay = 2,
}

/// <summary>
/// Application settings model for persistence. Defaults follow the macOS app.
/// Durations are stored in milliseconds.
/// </summary>
public class Settings
{
    /// <summary>
    /// RSSI (dBm) at or above which a device counts as close
    /// </summary>
    public int UnlockRssiThreshold { get; set; } = -60;

    /// <summary>
    /// RSSI (dBm) below which a device counts as away; must not be stronger than the unlock threshold
    /// </summary>
    public int LockRssiThreshold { get; set; } = -80;

    /// <summary>
    /// Delay to Lock: how long a device must measure weaker than the lock threshold before it counts as away (ms)
    /// </summary>
    public int DelayToLock { get; set; } = 5000;

    /// <summary>
    /// No-Signal Timeout: how long without a valid reading before a device counts as lost (ms)
    /// </summary>
    public int SignalTimeout { get; set; } = 60000;

    /// <summary>
    /// Whether a lost signal may lock the PC. Off is the macOS "Do Not Lock" option, for phones that stop advertising while asleep.
    /// </summary>
    public bool LockOnSignalLoss { get; set; } = true;

    /// <summary>
    /// Prevent locking while the PC is in use: require keyboard/mouse idle before an automatic lock
    /// </summary>
    public bool PreventLockWhileActive { get; set; } = false;

    /// <summary>
    /// Which monitored devices must be close to count as present
    /// </summary>
    public UnlockDeviceLogic UnlockDeviceLogic { get; set; } = UnlockDeviceLogic.AnyClose;

    /// <summary>
    /// Which monitored devices must be away to lock
    /// </summary>
    public LockDeviceLogic LockDeviceLogic { get; set; } = LockDeviceLogic.AllAway;

    /// <summary>
    /// Lock the workstation (default) or only blank the screen when the user walks away
    /// </summary>
    public UnlockStrategy UnlockStrategy { get; set; } = UnlockStrategy.LockWorkstation;

    /// <summary>
    /// Whether the PC may be locked automatically (off is the macOS Lock Settings "Disabled" option)
    /// </summary>
    public bool LockEnabled { get; set; } = true;

    /// <summary>
    /// Whether returning undoes an automatic action, i.e. wakes a blanked display (off is the macOS Unlock Settings "Disabled" option)
    /// </summary>
    public bool UnlockEnabled { get; set; } = true;

    /// <summary>
    /// Wake the display when the device comes close while it is off (macOS "Wake on Proximity", off by default).
    /// </summary>
    public bool WakeOnProximity { get; set; } = false;

    /// <summary>
    /// Wake the display but leave the lock screen for the user (macOS Wake Settings › "Wake without Unlocking");
    /// pairs with Windows Hello face sign-in, which starts when the display wakes.
    /// </summary>
    public bool WakeWithoutUnlocking { get; set; } = false;

    /// <summary>When a Win+L or idle lock is undone while the device is close; away-and-back by default.</summary>
    public OtherLockUnlock OtherLockUnlock { get; set; } = OtherLockUnlock.AwayAndBack;

    /// <summary>
    /// Whether a device followed by its name may unlock the PC; off, it only locks it (PLAN §6 decision 16: anyone can
    /// give a device the same name)
    /// </summary>
    public bool UnlockWithDevicesFollowedByName { get; set; } = false;

    /// <summary>
    /// Devices weaker than this (dBm) are left out of the device list unless monitored; null lists every device
    /// (macOS "Set Minimum RSSI", default -70)
    /// </summary>
    public int? MinimumRssi { get; set; } = -70;

    /// <summary>
    /// Turn the display off right after locking (macOS "Turn Off Screen on Lock")
    /// </summary>
    public bool TurnOffScreenOnLock { get; set; } = false;

    /// <summary>
    /// Start the screensaver instead of locking (macOS "Use Screensaver to Lock"); only secure when Windows
    /// shows the sign-in screen on resume
    /// </summary>
    public bool UseScreensaverToLock { get; set; } = false;

    /// <summary>
    /// Pause playing media when the PC is locked and resume it afterwards (macOS "Pause Now Playing while Locked")
    /// </summary>
    public bool PauseMediaWhileLocked { get; set; } = false;

    /// <summary>
    /// Show a notification after each automatic lock, removed when the device returns (the macOS app always does)
    /// </summary>
    public bool NotifyOnLock { get; set; } = true;

    /// <summary>
    /// Whether to automatically check for updates
    /// </summary>
    public bool AutoCheckUpdates { get; set; } = true;

    /// <summary>
    /// When GitHub last answered an update check (macOS "lastUpdateCheck"); automatic checks wait a day after it
    /// </summary>
    public DateTimeOffset? LastUpdateCheck { get; set; }

    /// <summary>
    /// A newer release found by a check, remembered until it is installed (macOS "pendingUpdate…" keys)
    /// </summary>
    public PendingUpdate? PendingUpdate { get; set; }

    /// <summary>
    /// Set of monitored UUIDs for the device
    /// </summary>
    public HashSet<Guid> MonitoringUuids { get; set; } = [];

    /// <summary>
    /// Paired devices whose rotating addresses are resolved (PLAN §4 Risk 4); their keys are stored encrypted
    /// </summary>
    public List<PairedDevice> PairedDevices { get; set; } = [];

    /// <summary>
    /// Devices followed by the name they give, as their address rotates (PLAN §4 Risk 4 step 4)
    /// </summary>
    public List<FollowedDevice> FollowedDevices { get; set; } = [];

    /// <summary>Follow a device by the name it gives (replacing one with the same name).</summary>
    public void Follow(string name, ushort? companyId, string model = "")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Unfollow(name);
        FollowedDevices.Add(new FollowedDevice(name, companyId, model));
    }

    /// <summary>
    /// Whether <paramref name="device"/> may unlock the PC: any device, except one followed by name while
    /// <see cref="UnlockWithDevicesFollowedByName"/> is off
    /// </summary>
    public bool MayUnlockWith(Guid device) =>
        UnlockWithDevicesFollowedByName || !FollowedDevices.Any(followed => followed.Id == device);

    /// <summary>Stop following a device by name.</summary>
    public void Unfollow(string name) => FollowedDevices.RemoveAll(f => f.Name == name);

    /// <summary><see cref="DelayToLock"/> as a <see cref="TimeSpan"/></summary>
    [JsonIgnore]
    public TimeSpan DelayToLockDuration => TimeSpan.FromMilliseconds(DelayToLock);

    /// <summary><see cref="SignalTimeout"/> as a <see cref="TimeSpan"/></summary>
    [JsonIgnore]
    public TimeSpan SignalTimeoutDuration => TimeSpan.FromMilliseconds(SignalTimeout);

    /// <summary>
    /// An independent copy, including its own monitored-device set
    /// </summary>
    public Settings Clone()
    {
        var copy = (Settings)MemberwiseClone();
        copy.MonitoringUuids = [.. MonitoringUuids];
        copy.PairedDevices = [.. PairedDevices.Select(p => p with { })];
        copy.FollowedDevices = [.. FollowedDevices];
        return copy;
    }

    /// <summary>
    /// Validate settings are within acceptable ranges
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Names the first setting that isn't.</exception>
    public void Validate()
    {
        foreach (var (name, problem, _) in InvalidValues())
            throw new ArgumentOutOfRangeException(name, problem);
    }

    /// <summary>
    /// Give each setting that <see cref="Validate"/> refuses (a hand-edited file) its default, and leave the others as
    /// they are: resetting them too could turn unlocking back on for a user who turned it off
    /// </summary>
    public void ResetInvalidValues()
    {
        var defaults = new Settings();
        foreach (var (_, _, reset) in InvalidValues())
            reset(defaults);
    }

    /// <summary>
    /// The settings outside their range, one after the other: each check sees the values already reset by the ones before
    /// </summary>
    private IEnumerable<(string Name, string Problem, Action<Settings> Reset)> InvalidValues()
    {
        if (UnlockRssiThreshold >= 0)
            yield return (nameof(UnlockRssiThreshold), "RSSI threshold must be negative",
                defaults => UnlockRssiThreshold = defaults.UnlockRssiThreshold);

        // Either threshold may be the wrong one, and one default need not fit the other value: reset the pair.
        if (LockRssiThreshold > UnlockRssiThreshold)
            yield return (nameof(LockRssiThreshold), "Lock RSSI threshold must be worse than unlock threshold",
                defaults => (UnlockRssiThreshold, LockRssiThreshold) = (defaults.UnlockRssiThreshold, defaults.LockRssiThreshold));

        if (DelayToLock < 0)
            yield return (nameof(DelayToLock), "Delay to lock must not be negative",
                defaults => DelayToLock = defaults.DelayToLock);

        if (SignalTimeout <= 0)
            yield return (nameof(SignalTimeout), "Signal timeout must be positive",
                defaults => SignalTimeout = defaults.SignalTimeout);

        if (MinimumRssi >= 0)
            yield return (nameof(MinimumRssi), "Minimum RSSI must be negative",
                defaults => MinimumRssi = defaults.MinimumRssi);
    }
}

/// <summary>
/// A paired device as saved in the settings file.
/// </summary>
/// <param name="IdentityAddress">The device's fixed address, "AA:BB:CC:DD:EE:FF".</param>
/// <param name="ProtectedIrk">Its Identity Resolving Key, encrypted for the current user (Base64).</param>
public sealed record PairedDevice(string IdentityAddress, string Name, string ProtectedIrk);

/// <summary>
/// A device followed by its name, as saved in the settings file.
/// </summary>
/// <param name="Name">The name it gives over a connection (exact).</param>
/// <param name="CompanyId">The Bluetooth company ID it advertises with, or null.</param>
/// <param name="Model">Its model number as read when it was added ("iPhone19,3"), or empty.</param>
public sealed record FollowedDevice(string Name, ushort? CompanyId, string Model = "")
{
    public string Model { get; init; } = Model ?? ""; // null in files saved by earlier versions

    /// <summary>Its device ID, from its name.</summary>
    [JsonIgnore]
    public Guid Id => DeviceIdentity.IdForName(Name);
}

/// <summary>
/// A newer release, as saved in the settings file.
/// </summary>
/// <param name="Version">The release tag, e.g. "v1.3.0".</param>
/// <param name="DownloadUrl">Its installer, if the release has one.</param>
/// <param name="ReleaseUrl">Its release page.</param>
public sealed record PendingUpdate(string Version, string? DownloadUrl, string ReleaseUrl);
