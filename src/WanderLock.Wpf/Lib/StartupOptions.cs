namespace WanderLock.Wpf;

/// <summary>
/// The app's command-line switches (other than the install switches, <see cref="Platform.UnlockSupportCommand"/>).
/// </summary>
/// <param name="SimulateBluetooth"><c>--simulate</c>: the three simulated devices instead of real Bluetooth.</param>
/// <param name="DryRun">
/// <c>--dry-run</c>: report automatic locks and unlocks instead of making them. <c>--simulate</c> is a dry run too:
/// Simulated Tag is below the lock threshold and Simulated Phone is always close, so they would lock the PC, or unlock
/// it whenever it is locked. In a development build <c>--simulate --live</c> acts for real, to test the sign-in
/// plug-in without a phone (the VM).
/// </param>
public sealed record StartupOptions(bool SimulateBluetooth, bool DryRun)
{
    public const string SimulateSwitch = "--simulate";
    public const string DryRunSwitch = "--dry-run";
    public const string LiveSwitch = "--live";

    public static StartupOptions Parse(string[] args) => Parse(args, BuildInfo.IsDevelopmentBuild);

    public static StartupOptions Parse(string[] args, bool isDevelopmentBuild)
    {
        ArgumentNullException.ThrowIfNull(args);
        var simulate = args.Contains(SimulateSwitch);
        var liveSimulation = args.Contains(LiveSwitch) && isDevelopmentBuild;
        return new StartupOptions(simulate, DryRun: args.Contains(DryRunSwitch) || (simulate && !liveSimulation));
    }
}
