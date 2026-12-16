namespace BLEUnlock.Wpf;

/// <summary>
/// The app's command-line switches (other than the install switches, <see cref="Platform.UnlockSupportCommand"/>).
/// </summary>
/// <param name="SimulateBluetooth"><c>--simulate</c>: the three simulated devices instead of real Bluetooth.</param>
/// <param name="LiveLocking">
/// <c>--live</c>: lock and unlock for real instead of the dry run, for this run only. Meant for a test machine
/// (the VM for the sign-in plug-in). Together with <c>--simulate</c> only in a development build: Simulated
/// Phone is always close, so a release would unlock the PC whenever it is locked.
/// </param>
public sealed record StartupOptions(bool SimulateBluetooth, bool LiveLocking)
{
    public const string SimulateSwitch = "--simulate";
    public const string LiveSwitch = "--live";

    public static StartupOptions Parse(string[] args) => Parse(args, BuildInfo.IsDevelopmentBuild);

    public static StartupOptions Parse(string[] args, bool isDevelopmentBuild)
    {
        ArgumentNullException.ThrowIfNull(args);
        var simulate = args.Contains(SimulateSwitch);
        var live = args.Contains(LiveSwitch) && (isDevelopmentBuild || !simulate);
        return new StartupOptions(simulate, live);
    }
}
