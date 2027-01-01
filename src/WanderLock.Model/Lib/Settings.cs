using System.Text.Json.Serialization;

namespace WanderLock;

/// <summary>
/// Which monitored devices must be close before the PC counts as attended (macOS "Unlock" device logic).
/// </summary>
public enum BackDeviceRule
{
    /// <summary>Any one monitored device close is enough.</summary>
    AnyClose = 0,
    /// <summary>Every monitored device must be close.</summary>
    AllClose = 1,
}

/// <summary>
/// Which monitored devices must be away before the PC locks (macOS "Lock" device logic).
/// </summary>
public enum AwayDeviceRule
{
    /// <summary>Lock only when every monitored device is away or lost.</summary>
    AllAway = 0,
    /// <summary>Lock when any one monitored device is away or lost.</summary>
    AnyAway = 1,
}

/// <summary>
/// When a lock the app didn't make (Win+L, Windows' idle lock) is undone while the device is close
/// (DECISIONS.md 15). A phone left on the desk must not undo it by default.
/// </summary>
public enum OtherLockUnlock
{
    /// <summary>Default: only once the device has gone away and come back.</summary>
    AwayAndBack = 0,
    /// <summary>Also when someone wakes the screen with the device close (as the macOS app does); the app's own
    /// Wake the Display doesn't count.</summary>
    ScreenWake = 1,
    // 2 was "after a delay" in earlier versions (RetiredSettings).
    /// <summary>Never: the app leaves a lock it didn't make alone.</summary>
    Never = 3,
}

/// <summary>
/// How much the app writes to its log files, each choice more than the one before.
/// </summary>
public enum LogDetail
{
    /// <summary>Nothing.</summary>
    Off = 0,
    /// <summary>Default: starts, locks and returns with their causes, changed settings, problems.</summary>
    Normal = 1,
    /// <summary>Also the signal every ten seconds, for tracking a problem down.</summary>
    Detailed = 2,
}

/// <summary>
/// Application settings model for persistence. Defaults follow the macOS app.
/// Durations are stored in milliseconds.
/// </summary>
public class Settings
{
    /// <summary>
    /// Back Above: RSSI (dBm) at or above which a device counts as close, and as back after it was away
    /// </summary>
    public int BackRssiThreshold { get; set; } = -60;

    /// <summary>
    /// Away Below: RSSI (dBm) below which a device counts as away; must not be stronger than <see cref="BackRssiThreshold"/>
    /// </summary>
    public int AwayRssiThreshold { get; set; } = -80;

    /// <summary>
    /// Away After: how long a device must measure weaker than <see cref="AwayRssiThreshold"/> before it counts as away (ms).
    /// Longer than the Mac's 5 seconds, so that a short dip in the signal doesn't lock the PC (DECISIONS.md 24)
    /// </summary>
    public int AwayAfter { get; set; } = 15_000;

    /// <summary>
    /// No-Signal Timeout: how long without a valid reading before a device counts as lost (ms)
    /// </summary>
    public int SignalTimeout { get; set; } = 60000;

    /// <summary>
    /// Whether a lost signal may lock the PC. Off is the macOS "Do Not Lock" option, for phones that stop advertising while asleep.
    /// </summary>
    public bool LockOnSignalLoss { get; set; } = true;

    /// <summary>
    /// Prevent locking while the PC is in use: require keyboard/mouse idle before an automatic lock (off by default on the
    /// Mac). On, as a weak signal must not lock the PC under the hands of whoever is typing
    /// </summary>
    public bool PreventLockWhileInUse { get; set; } = true;

    /// <summary>
    /// With <see cref="PreventLockWhileInUse"/>: how long after the last keyboard or mouse input the PC still counts as in
    /// use (ms). The Mac uses Away After for this, which locks out someone who is only reading.
    /// Not longer than <see cref="AwayAfter"/> by default, so that it doesn't delay the lock after the user left (DECISIONS.md 24)
    /// </summary>
    public int InUseFor { get; set; } = 15_000;

    /// <summary>
    /// Which monitored devices must be close to count as present
    /// </summary>
    public BackDeviceRule BackDeviceRule { get; set; } = BackDeviceRule.AnyClose;

    /// <summary>
    /// Which monitored devices must be away to lock
    /// </summary>
    public AwayDeviceRule AwayDeviceRule { get; set; } = AwayDeviceRule.AllAway;

    /// <summary>
    /// When Away: lock the PC
    /// </summary>
    public bool LockWhenAway { get; set; } = true;

    /// <summary>
    /// When Away: turn the display off, after locking or, with <see cref="LockWhenAway"/> off, instead of it (which leaves
    /// the PC open)
    /// </summary>
    public bool TurnOffDisplayWhenAway { get; set; } = false;

    /// <summary>Whether walking away does anything at all.</summary>
    [JsonIgnore]
    public bool ActsWhenAway => LockWhenAway || TurnOffDisplayWhenAway;

    /// <summary>
    /// When Back: unlock the PC (off, it stays on the lock screen, which with <see cref="WakeDisplayWhenBack"/> suits Windows
    /// Hello face sign-in)
    /// </summary>
    public bool UnlockWhenBack { get; set; } = true;

    /// <summary>
    /// When Back: wake the display if it is off (macOS "Wake on Proximity"). On, unlike there: with unlocking on too, the PC
    /// unlocks as the user walks up; without it, unlocking waits until someone turns the display on
    /// </summary>
    public bool WakeDisplayWhenBack { get; set; } = true;

    /// <summary>When a Win+L or idle lock is undone while the device is close; away-and-back by default.</summary>
    public OtherLockUnlock OtherLockUnlock { get; set; } = OtherLockUnlock.AwayAndBack;

    /// <summary>
    /// Whether a device followed by its name may unlock the PC; off, it only locks it (DECISIONS.md 16: anyone can
    /// give a device the same name)
    /// </summary>
    public bool UnlockWithDevicesFollowedByName { get; set; } = false;

    /// <summary>
    /// Devices weaker than this (dBm) are left out of the device list unless monitored; null lists every device
    /// (macOS "Set Minimum RSSI", default -70)
    /// </summary>
    public int? MinimumRssi { get; set; } = -70;

    /// <summary>
    /// Pause playing media when the PC is locked and resume it afterwards (macOS "Pause Now Playing while Locked")
    /// </summary>
    public bool PauseMediaWhileLocked { get; set; } = false;

    /// <summary>
    /// Show a notification after each automatic lock, removed when the device returns (the macOS app always does)
    /// </summary>
    public bool NotifyOnLock { get; set; } = true;

    /// <summary>
    /// Whether to look for updates without being asked; only the user turns it on. The first betas saved another setting
    /// for this, as on (<see cref="RetiredSettings"/>)
    /// </summary>
    public bool CheckForUpdatesAutomatically { get; set; } = false;

    /// <summary>
    /// How much is written to the log files, which are kept small and for two weeks (<see cref="FileLog"/>)
    /// </summary>
    public LogDetail LogDetail { get; set; } = LogDetail.Normal;

    /// <summary>
    /// When GitHub last answered an update check (macOS "lastUpdateCheck"); automatic checks wait a day after it
    /// </summary>
    public DateTimeOffset? LastUpdateCheck { get; set; }

    /// <summary>
    /// A newer release found by a check, remembered until it is installed (macOS "pendingUpdate…" keys)
    /// </summary>
    public PendingUpdate? PendingUpdate { get; set; }

    /// <summary>
    /// The version of the sign-in plug-in that the user has been told about, so that each one is announced once;
    /// empty for none
    /// </summary>
    public string AnnouncedUnlockSupport { get; set; } = "";

    /// <summary>
    /// Set of monitored UUIDs for the device
    /// </summary>
    public HashSet<Guid> MonitoredDevices { get; set; } = [];

    /// <summary>
    /// Devices followed by the name they give, as their address rotates (DECISIONS.md 20)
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

    /// <summary><see cref="AwayAfter"/> as a <see cref="TimeSpan"/></summary>
    [JsonIgnore]
    public TimeSpan AwayAfterDuration => TimeSpan.FromMilliseconds(AwayAfter);

    /// <summary><see cref="SignalTimeout"/> as a <see cref="TimeSpan"/></summary>
    [JsonIgnore]
    public TimeSpan SignalTimeoutDuration => TimeSpan.FromMilliseconds(SignalTimeout);

    /// <summary><see cref="InUseFor"/> as a <see cref="TimeSpan"/></summary>
    [JsonIgnore]
    public TimeSpan InUseForDuration => TimeSpan.FromMilliseconds(InUseFor);

    /// <summary>
    /// Whether a newer version saved these in a format that this one doesn't know. They may restrict something this version
    /// can't see, so it doesn't unlock, and doesn't save them.
    /// </summary>
    [JsonIgnore]
    public bool IsFromNewerVersion { get; private set; }

    /// <summary>
    /// Whether the app may unlock the PC at all: <see cref="UnlockWhenBack"/>, unless the settings are from a newer version
    /// </summary>
    [JsonIgnore]
    public bool MayUnlock => UnlockWhenBack && !IsFromNewerVersion;

    /// <summary>Say that a newer version saved these, as <see cref="IsFromNewerVersion"/>.</summary>
    public void MarkAsFromNewerVersion() => IsFromNewerVersion = true;

    /// <summary>
    /// An independent copy, including its own monitored-device set
    /// </summary>
    public Settings Clone()
    {
        var copy = (Settings)MemberwiseClone();
        copy.MonitoredDevices = [.. MonitoredDevices];
        copy.FollowedDevices = [.. FollowedDevices];
        return copy;
    }

    /// <summary>
    /// A copy to keep and work from, once these settings are known to be valid
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">As <see cref="Validate"/>.</exception>
    public Settings ValidCopy()
    {
        Validate();
        return Clone();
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
    /// What applies in place of a setting that can't be understood: the defaults, except that the settings about unlocking
    /// have the choice that unlocks least. Back Above has its default too. A stronger level would unlock less, but the app
    /// might then never see the device as back, and so never lock again.
    /// </summary>
    public static Settings Fallback() => new()
    {
        UnlockWhenBack = false,
        WakeDisplayWhenBack = false, // unlocking then waits until someone turns the display on
        OtherLockUnlock = OtherLockUnlock.Never,
        UnlockWithDevicesFollowedByName = false,
        BackDeviceRule = BackDeviceRule.AllClose,
    };

    /// <summary>
    /// Give each setting that <see cref="Validate"/> refuses (a hand-edited file) its <see cref="Fallback"/>, and leave the
    /// others as they are: resetting them too could turn unlocking back on for a user who turned it off
    /// </summary>
    /// <returns>Their names.</returns>
    public IReadOnlyList<string> ResetInvalidValues()
    {
        var fallback = Fallback();
        List<string> names = [];
        foreach (var (name, _, reset) in InvalidValues())
        {
            reset(fallback);
            names.Add(name);
        }
        return names;
    }

    /// <summary>
    /// The settings outside their range, one after the other: each check sees the values already reset by the ones before
    /// </summary>
    private IEnumerable<(string Name, string Problem, Action<Settings> Reset)> InvalidValues()
    {
        if (BackRssiThreshold >= 0)
            yield return (nameof(BackRssiThreshold), "RSSI threshold must be negative",
                defaults => BackRssiThreshold = defaults.BackRssiThreshold);

        // Either threshold may be the wrong one, and one default need not fit the other value: reset the pair.
        if (AwayRssiThreshold > BackRssiThreshold)
            yield return (nameof(AwayRssiThreshold), "Away Below must not be stronger than Back Above",
                defaults => (BackRssiThreshold, AwayRssiThreshold) = (defaults.BackRssiThreshold, defaults.AwayRssiThreshold));

        if (AwayAfter < 0)
            yield return (nameof(AwayAfter), "Away After must not be negative",
                defaults => AwayAfter = defaults.AwayAfter);

        if (SignalTimeout <= 0)
            yield return (nameof(SignalTimeout), "Signal timeout must be positive",
                defaults => SignalTimeout = defaults.SignalTimeout);

        if (InUseFor <= 0)
            yield return (nameof(InUseFor), "The time the PC counts as in use must be positive",
                defaults => InUseFor = defaults.InUseFor);

        if (MinimumRssi >= 0)
            yield return (nameof(MinimumRssi), "Minimum RSSI must be negative",
                defaults => MinimumRssi = defaults.MinimumRssi);

        if (!Enum.IsDefined(BackDeviceRule))
            yield return (nameof(BackDeviceRule), "Unknown rule for which devices must be close",
                defaults => BackDeviceRule = defaults.BackDeviceRule);
        if (!Enum.IsDefined(AwayDeviceRule))
            yield return (nameof(AwayDeviceRule), "Unknown rule for which devices must be away",
                defaults => AwayDeviceRule = defaults.AwayDeviceRule);
        if (!Enum.IsDefined(OtherLockUnlock))
            yield return (nameof(OtherLockUnlock), "Unknown choice for locks the app did not make",
                defaults => OtherLockUnlock = defaults.OtherLockUnlock);
        if (!Enum.IsDefined(LogDetail))
            yield return (nameof(LogDetail), "Unknown log detail",
                defaults => LogDetail = defaults.LogDetail);
    }
}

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
/// <param name="ImportantBefore">The versions it is important for, as <see cref="ImportantUpdateLine.Read"/> gives them; empty
/// if none. Not simply yes or no: another version of the app may be running when it is read.</param>
public sealed record PendingUpdate(string Version, string? DownloadUrl, string ReleaseUrl, string ImportantBefore = "")
{
    public string ImportantBefore { get; init; } = ImportantBefore ?? ""; // null in a hand-edited file
}
