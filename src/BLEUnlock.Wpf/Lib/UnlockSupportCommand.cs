using System.IO;
using System.Security;

namespace BLEUnlock.Wpf;

/// <summary>
/// The exe's install switches (PLAN §6 decision 13), run by an elevated copy of the app that the tray menu
/// starts: <c>--install-unlock-support</c> and <c>--uninstall-unlock-support</c>. No path is accepted: an
/// elevated install of a DLL chosen on the command line would let any program put its own code on the lock
/// screen as SYSTEM.
/// </summary>
public static class UnlockSupportCommand
{
    public const string InstallSwitch = "--install-unlock-support";
    public const string UninstallSwitch = "--uninstall-unlock-support";

    /// <summary>
    /// The arguments for the elevated copy of this app that runs <paramref name="command"/>: just the switch, or,
    /// when the app runs as <c>dotnet BLEUnlockWin.dll</c>, the same command with the switch.
    /// </summary>
    /// <param name="processPath">The running process's file (<see cref="Environment.ProcessPath"/>).</param>
    /// <param name="appDirectory">The folder the app's DLL is in (<see cref="AppContext.BaseDirectory"/>).</param>
    public static string ElevatedArguments(string processPath, string appDirectory, string command)
    {
        var viaDotnet = Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        return viaDotnet ? $"exec \"{Path.Combine(appDirectory, "BLEUnlockWin.dll")}\" {command}" : command;
    }

    /// <summary>Run the command in <paramref name="args"/>, if there is one.</summary>
    /// <param name="show">Tells the user how it went: the text, and whether it is an error.</param>
    /// <param name="openBundled">The plug-in embedded in the exe (<see cref="BundledUnlockSupport.Open"/>).</param>
    /// <param name="developmentSource">Only in a development build, which carries no plug-in: the native DLL in
    /// the <c>native\</c> folder next to the app (<see cref="UnlockSupportInstaller.DefaultSource"/>).</param>
    /// <returns>The exit code, or null if the arguments are not an install command.</returns>
    public static int? Run(string[] args, UnlockSupportInstaller installer, IStrings strings, Action<string, bool> show,
        Func<Stream?> openBundled, string? developmentSource)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(installer);
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(show);
        ArgumentNullException.ThrowIfNull(openBundled);

        if (Array.IndexOf(args, InstallSwitch) >= 0)
            return Attempt(() => Install(installer, strings, openBundled, developmentSource), strings[Text.UnlockSupportInstalled],
                message => strings.Format(Text.UnlockSupportInstallFailed, message), show);

        if (Array.IndexOf(args, UninstallSwitch) >= 0)
            return Attempt(installer.Uninstall, strings[Text.UnlockSupportRemoved],
                message => strings.Format(Text.UnlockSupportRemoveFailed, message), show);

        return null;
    }

    private static void Install(UnlockSupportInstaller installer, IStrings strings, Func<Stream?> openBundled,
        string? developmentSource)
    {
        using var bundled = openBundled();
        if (bundled is not null)
            installer.Install(bundled);
        else if (developmentSource is null)
            throw new InvalidOperationException(strings[Text.UnlockSupportNotIncluded]);
        else if (!File.Exists(developmentSource))
            throw new FileNotFoundException(strings.Format(Text.UnlockSupportNotFound, developmentSource), developmentSource);
        else
            installer.Install(developmentSource);
    }

    private static int Attempt(Action action, string done, Func<string, string> failed, Action<string, bool> show)
    {
        try
        {
            action();
            show(done, false);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException
            or InvalidOperationException or ArgumentException)
        {
            show(failed(ex.Message), true);
            return 1;
        }
    }
}
