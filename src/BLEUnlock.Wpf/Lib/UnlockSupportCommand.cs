using System.IO;
using System.Security;
using System.Security.Principal;

namespace BLEUnlock.Wpf;

/// <summary>
/// How the elevated copy of the app ended, its exit code. That copy tells the user the details but writes no log: it may
/// run as another account, and nothing elevated should write into a folder that the user's programs control. The app that
/// started it logs this instead.
/// </summary>
public enum UnlockSupportExit
{
    Done = 0,
    Failed = 1,
    /// <summary>This copy of the app carries no plug-in, and none was found.</summary>
    NoPlugIn = 2,
    AccessDenied = 3,
    /// <summary>A file could not be read, written or deleted.</summary>
    FileProblem = 4,
    /// <summary>The user closed the password dialog without giving one.</summary>
    Cancelled = 5,
}

/// <summary>
/// The exe's switches for what needs an administrator (PLAN §6 decisions 13 and 18), run by an elevated copy of the app that
/// the tray menu starts. Nothing else on the command line counts:
/// <list type="bullet">
/// <item>no path: an elevated install of a DLL chosen there would let any program put its own code on the lock screen as
/// SYSTEM;</item>
/// <item>no user and no password: Windows says who is signed in, and the password is typed into this copy's own dialog,
/// where programs without administrator rights can't watch the keys.</item>
/// </list>
/// </summary>
public static class UnlockSupportCommand
{
    public const string InstallSwitch = "--install-unlock-support";
    public const string UninstallSwitch = "--uninstall-unlock-support";
    public const string SetPasswordSwitch = "--set-password";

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

    /// <summary>What an exit code of the elevated copy means, for the log.</summary>
    public static string Describe(int exitCode) => (UnlockSupportExit)exitCode switch
    {
        UnlockSupportExit.Done => "done",
        UnlockSupportExit.Failed => "failed",
        UnlockSupportExit.NoPlugIn => "failed, there was no plug-in to install",
        UnlockSupportExit.AccessDenied => "failed, Windows denied access",
        UnlockSupportExit.FileProblem => "failed, a file couldn't be read, written or deleted",
        UnlockSupportExit.Cancelled => "cancelled",
        _ => FormattableString.Invariant($"ended unexpectedly, exit code {exitCode}"),
    };

    /// <summary>Run the command in <paramref name="args"/>, if there is one.</summary>
    /// <param name="openPasswords">The signed-in user's stored password (<see cref="WindowsPasswordStore.ForSignedInUser"/>).</param>
    /// <param name="show">Tells the user how it went: the text, and whether it is an error.</param>
    /// <param name="askPassword">Shows the password dialog, which stores what the user types or removes the stored password;
    /// false if it was cancelled.</param>
    /// <param name="openBundled">The plug-in embedded in the exe (<see cref="BundledUnlockSupport.Open"/>).</param>
    /// <param name="developmentSource">Only in a development build, which carries no plug-in: the native DLL in
    /// the <c>native\</c> folder next to the app (<see cref="UnlockSupportInstaller.DefaultSource"/>).</param>
    /// <returns>The exit code (<see cref="UnlockSupportExit"/>), or null if the arguments are none of these commands.</returns>
    public static int? Run(string[] args, UnlockSupportInstaller installer, Func<WindowsPasswordStore> openPasswords, IStrings strings,
        Action<string, bool> show, Func<WindowsPasswordStore, bool> askPassword, Func<Stream?> openBundled, string? developmentSource)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(installer);
        ArgumentNullException.ThrowIfNull(openPasswords);
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(show);
        ArgumentNullException.ThrowIfNull(askPassword);
        ArgumentNullException.ThrowIfNull(openBundled);

        if (Array.IndexOf(args, InstallSwitch) >= 0)
            return Attempt(() => InstallAndAsk(installer, openPasswords, strings, askPassword, openBundled, developmentSource), strings[Text.UnlockSupportInstalled],
                message => strings.Format(Text.UnlockSupportInstallFailed, message), show);

        if (Array.IndexOf(args, UninstallSwitch) >= 0)
            return Attempt(() => RemoveAll(installer, openPasswords), strings[Text.UnlockSupportRemoved],
                message => strings.Format(Text.UnlockSupportRemoveFailed, message), show);

        if (Array.IndexOf(args, SetPasswordSwitch) >= 0)
            return Attempt(() =>
            {
                var passwords = openPasswords();
                if (!askPassword(passwords))
                    return UnlockSupportExit.Cancelled;
                if (!passwords.HasPassword)
                    show(strings[Text.PasswordRemoved], false); // with the dialog's Remove Password button
                return UnlockSupportExit.Done;
            }, done: "", message => strings.Format(Text.PasswordSaveFailed, message), show);

        return null;
    }

    /// <summary>Install the plug-in, then ask for the password unless there is one: setting up takes one administrator prompt.</summary>
    private static UnlockSupportExit InstallAndAsk(UnlockSupportInstaller installer, Func<WindowsPasswordStore> openPasswords,
        IStrings strings, Func<WindowsPasswordStore, bool> askPassword, Func<Stream?> openBundled, string? developmentSource)
    {
        Install(installer, strings, openBundled, developmentSource);
        var passwords = openPasswords();
        if (!passwords.HasPassword)
            _ = askPassword(passwords); // cancelled: Set Password… is there for later
        return UnlockSupportExit.Done;
    }

    /// <summary>Remove the plug-in and everyone's password, which nothing else can use.</summary>
    private static UnlockSupportExit RemoveAll(UnlockSupportInstaller installer, Func<WindowsPasswordStore> openPasswords)
    {
        installer.Uninstall();
        openPasswords().ClearAll();
        return UnlockSupportExit.Done;
    }

    private static void Install(UnlockSupportInstaller installer, IStrings strings, Func<Stream?> openBundled,
        string? developmentSource)
    {
        using var bundled = openBundled();
        if (bundled is not null)
            installer.Install(bundled);
        else if (developmentSource is null)
            throw new FileNotFoundException(strings[Text.UnlockSupportNotIncluded]);
        else if (!File.Exists(developmentSource))
            throw new FileNotFoundException(strings.Format(Text.UnlockSupportNotFound, developmentSource), developmentSource);
        else
            installer.Install(developmentSource);
    }

    private static UnlockSupportExit ExitFor(Exception error) => error switch
    {
        FileNotFoundException => UnlockSupportExit.NoPlugIn,
        UnauthorizedAccessException or SecurityException => UnlockSupportExit.AccessDenied,
        IOException => UnlockSupportExit.FileProblem,
        _ => UnlockSupportExit.Failed,
    };

    /// <param name="done">What to tell the user when it worked; empty for nothing.</param>
    private static int Attempt(Func<UnlockSupportExit> action, string done, Func<string, string> failed, Action<string, bool> show)
    {
        try
        {
            var exit = action();
            if (exit == UnlockSupportExit.Done && done.Length > 0)
                show(done, false);
            return (int)exit;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException
            or InvalidOperationException or ArgumentException or IdentityNotMappedException)
        {
            show(failed(ex.Message), true);
            return (int)ExitFor(ex);
        }
    }
}
