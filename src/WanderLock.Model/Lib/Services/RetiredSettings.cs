namespace WanderLock.Services;

/// <summary>
/// Options that settings files saved by earlier versions may still hold, and what replaced them: some are gone, others only
/// have another name since 2026-12-28 (null when the file doesn't hold the old one). Read from the same file
/// as <see cref="Settings"/>; a file saved by this version has none of them, so nothing changes.
/// </summary>
/// <remarks>
/// <c>AutoCheckUpdates</c> is left out on purpose. The first betas saved it as on, although update checks were
/// switched off and nobody could choose it. Automatic checks are off until the user turns them on, so they have a new
/// name, <see cref="Settings.CheckForUpdatesAutomatically"/>, and what was saved under the old one doesn't count.
/// </remarks>
internal sealed class RetiredSettings
{
    /// <summary>The value of the old "Turn Off the Display Only"; any other value locked.</summary>
    private const int BlankScreen = 1;

    /// <summary>The longest choice under Prevent Locking While PC Is in Use (ms); 2 and 5 minutes were choices too.</summary>
    private const int LongestInUseFor = 60_000;

    /// <summary>When Away: lock the PC, or only turn the display off.</summary>
    public int UnlockStrategy { get; set; }

    /// <summary>Turn Off Screen on Lock.</summary>
    public bool TurnOffScreenOnLock { get; set; }

    /// <summary>Use Screensaver to Lock: gone, such a PC is now locked.</summary>
    public bool UseScreensaverToLock { get; set; }

    /// <summary>Wake without Unlocking: now Unlock the PC, unticked.</summary>
    public bool WakeWithoutUnlocking { get; set; }

    // The old names of options that are still there, in the order of RenameTo
    public int? UnlockRssiThreshold { get; set; }
    public int? LockRssiThreshold { get; set; }
    public int? DelayToLock { get; set; }
    public bool? PreventLockWhileActive { get; set; }
    public BackDeviceRule? UnlockDeviceLogic { get; set; }
    public AwayDeviceRule? LockDeviceLogic { get; set; }
    public bool? LockEnabled { get; set; }
    public bool? UnlockEnabled { get; set; }
    public bool? WakeOnProximity { get; set; }
    public HashSet<Guid>? MonitoringUuids { get; set; }

    /// <summary>Set the options that replaced these, so that the app goes on doing the same.</summary>
    public void ApplyTo(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        RenameTo(settings); // first: what follows depends on some of them

        if (settings.LockWhenAway && UnlockStrategy == BlankScreen)
        {
            settings.LockWhenAway = false;
            settings.TurnOffDisplayWhenAway = true;
            settings.WakeDisplayWhenBack |= settings.UnlockWhenBack; // the return turned the display on again
        }
        else if (settings.LockWhenAway && TurnOffScreenOnLock && !UseScreensaverToLock) // the screensaver ruled it out
        {
            settings.TurnOffDisplayWhenAway = true;
        }

        if (WakeWithoutUnlocking)
            settings.UnlockWhenBack = false;

        settings.InUseFor = Math.Min(settings.InUseFor, LongestInUseFor);
    }

    private void RenameTo(Settings settings)
    {
        settings.BackRssiThreshold = UnlockRssiThreshold ?? settings.BackRssiThreshold;
        settings.AwayRssiThreshold = LockRssiThreshold ?? settings.AwayRssiThreshold;
        settings.AwayAfter = DelayToLock ?? settings.AwayAfter;
        settings.PreventLockWhileInUse = PreventLockWhileActive ?? settings.PreventLockWhileInUse;
        settings.BackDeviceRule = UnlockDeviceLogic ?? settings.BackDeviceRule;
        settings.AwayDeviceRule = LockDeviceLogic ?? settings.AwayDeviceRule;
        settings.LockWhenAway = LockEnabled ?? settings.LockWhenAway;
        settings.UnlockWhenBack = UnlockEnabled ?? settings.UnlockWhenBack;
        settings.WakeDisplayWhenBack = WakeOnProximity ?? settings.WakeDisplayWhenBack;
        settings.MonitoredDevices = MonitoringUuids ?? settings.MonitoredDevices;
    }
}
