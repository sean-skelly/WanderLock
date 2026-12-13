using System.IO;
using System.Security;
using BLEUnlockWin.Localization;

namespace BLEUnlockWin.Platform;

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
            return Attempt(() => Install(installer, strings, openBundled, developmentSource), strings.T("unlock_support_installed"),
                message => strings.T("unlock_support_install_failed", message), show);

        if (Array.IndexOf(args, UninstallSwitch) >= 0)
            return Attempt(installer.Uninstall, strings.T("unlock_support_removed"),
                message => strings.T("unlock_support_remove_failed", message), show);

        return null;
    }

    private static void Install(UnlockSupportInstaller installer, IStrings strings, Func<Stream?> openBundled,
        string? developmentSource)
    {
        using var bundled = openBundled();
        if (bundled != null)
            installer.Install(bundled);
        else if (developmentSource is null)
            throw new InvalidOperationException(strings.T("unlock_support_not_included"));
        else if (!File.Exists(developmentSource))
            throw new FileNotFoundException(strings.T("unlock_support_not_found", developmentSource), developmentSource);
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
