using System.IO;
using System.Security;
using System.Security.Principal;

namespace WanderLock.Wpf;

/// <summary>
/// How the elevated copy of the app ended, a part of its exit code (<see cref="UnlockSupportResult"/>). That copy tells the user the details but writes no log: it may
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
/// The exe's switches for what needs an administrator (DECISIONS.md 13 and 18), run by an elevated copy of the app that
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
    /// when the app runs as <c>dotnet WanderLock.dll</c>, the same command with the switch.
    /// </summary>
    /// <param name="processPath">The running process's file (<see cref="Environment.ProcessPath"/>).</param>
    /// <param name="appDirectory">The folder the app's DLL is in (<see cref="AppContext.BaseDirectory"/>).</param>
    public static string ElevatedArguments(string processPath, string appDirectory, string command)
    {
        var viaDotnet = Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        return viaDotnet ? $"exec \"{Path.Combine(appDirectory, "WanderLock.dll")}\" {command}" : command;
    }


    /// <summary>Run the command in <paramref name="args"/>, if there is one.</summary>
    /// <param name="openPasswords">The signed-in user's stored password (<see cref="WindowsPasswordStore.ForSignedInUser"/>).</param>
    /// <param name="show">Tells the user how it went: the text, and whether it is an error.</param>
    /// <param name="askPassword">Shows the password dialog, which stores what the user types or removes the stored password.</param>
    /// <param name="openBundled">The plug-in embedded in the exe (<see cref="BundledUnlockSupport.Open"/>).</param>
    /// <param name="developmentSource">Only in a development build, which carries no plug-in: the native DLL in
    /// the <c>native\</c> folder next to the app (<see cref="UnlockSupportInstaller.DefaultSource"/>).</param>
    /// <returns>The exit code (<see cref="UnlockSupportResult"/>), or null if the arguments are none of these commands.</returns>
    public static int? Run(string[] args, UnlockSupportInstaller installer, Func<WindowsPasswordStore> openPasswords, IStrings strings,
        Action<string, bool> show, Func<WindowsPasswordStore, PasswordAnswer> askPassword, Func<Stream?> openBundled, string? developmentSource)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(installer);
        ArgumentNullException.ThrowIfNull(openPasswords);
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(show);
        ArgumentNullException.ThrowIfNull(askPassword);
        ArgumentNullException.ThrowIfNull(openBundled);

        if (Array.IndexOf(args, InstallSwitch) >= 0)
            return Attempt(reached => InstallAndAsk(reached, installer, openPasswords, strings, askPassword, openBundled, developmentSource), strings[Text.UnlockSupportInstalled],
                message => strings.Format(Text.UnlockSupportInstallFailed, message), show);

        if (Array.IndexOf(args, UninstallSwitch) >= 0)
            return Attempt(reached => RemoveAll(reached, installer, openPasswords), strings[Text.UnlockSupportRemoved],
                message => strings.Format(Text.UnlockSupportRemoveFailed, message), show);

        if (Array.IndexOf(args, SetPasswordSwitch) >= 0)
            return Attempt(reached =>
            {
                reached(SetupStep.OpeningPassword);
                var passwords = openPasswords();
                reached(SetupStep.ChangingPassword);
                var answer = askPassword(passwords);
                if (answer.Failure is { } failure) // the dialog has shown it
                    return new UnlockSupportResult(ExitFor(failure), SetupStep.ChangingPassword, failure.HResult);
                if (!answer.IsDone)
                    return new UnlockSupportResult(UnlockSupportExit.Cancelled);
                if (!passwords.HasPassword)
                    show(strings[Text.PasswordRemoved], false); // with the dialog's Remove Password button
                return new UnlockSupportResult(UnlockSupportExit.Done);
            }, done: "", message => strings.Format(Text.PasswordSaveFailed, message), show);

        return null;
    }

    /// <summary>Install the plug-in, then ask for the password unless there is one: setting up takes one administrator prompt.</summary>
    private static UnlockSupportResult InstallAndAsk(Action<SetupStep> reached, UnlockSupportInstaller installer, Func<WindowsPasswordStore> openPasswords,
        IStrings strings, Func<WindowsPasswordStore, PasswordAnswer> askPassword, Func<Stream?> openBundled, string? developmentSource)
    {
        Install(reached, installer, strings, openBundled, developmentSource);
        reached(SetupStep.OpeningPassword);
        var passwords = openPasswords();
        reached(SetupStep.ChangingPassword);
        // Without a password it is installed all the same: Set Password… is there for later.
        return !passwords.HasPassword && askPassword(passwords).Failure is { } failure
            ? new UnlockSupportResult(UnlockSupportExit.Done, SetupStep.ChangingPassword, failure.HResult)
            : new UnlockSupportResult(UnlockSupportExit.Done);
    }

    /// <summary>Remove the plug-in and everyone's password, which nothing else can use.</summary>
    private static UnlockSupportResult RemoveAll(Action<SetupStep> reached, UnlockSupportInstaller installer, Func<WindowsPasswordStore> openPasswords)
    {
        installer.Uninstall(reached);
        reached(SetupStep.DeletingPasswords);
        openPasswords().ClearAll();
        return new UnlockSupportResult(UnlockSupportExit.Done);
    }

    private static void Install(Action<SetupStep> reached, UnlockSupportInstaller installer, IStrings strings, Func<Stream?> openBundled,
        string? developmentSource)
    {
        reached(SetupStep.ReadingPlugIn);
        using var bundled = openBundled();
        if (bundled is not null)
            installer.Install(bundled, reached);
        else if (developmentSource is null)
            throw new FileNotFoundException(strings[Text.UnlockSupportNotIncluded]);
        else if (!File.Exists(developmentSource))
            throw new FileNotFoundException(strings.Format(Text.UnlockSupportNotFound, developmentSource), developmentSource);
        else
            installer.Install(developmentSource, reached);
    }

    private static UnlockSupportExit ExitFor(Exception error) => error switch
    {
        FileNotFoundException => UnlockSupportExit.NoPlugIn,
        UnauthorizedAccessException or SecurityException => UnlockSupportExit.AccessDenied,
        IOException => UnlockSupportExit.FileProblem,
        _ => UnlockSupportExit.Failed,
    };

    /// <param name="action">Does the work, and says which step comes next, so that a failure can name it.</param>
    /// <param name="done">What to tell the user when it worked; empty for nothing.</param>
    private static int Attempt(Func<Action<SetupStep>, UnlockSupportResult> action, string done, Func<string, string> failed, Action<string, bool> show)
    {
        var step = SetupStep.None;
        try
        {
            var result = action(next => step = next);
            if (result.Exit == UnlockSupportExit.Done && done.Length > 0)
                show(done, false);
            return result.ToExitCode();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException
            or InvalidOperationException or ArgumentException or IdentityNotMappedException)
        {
            show(failed(ex.Message), true);
            return new UnlockSupportResult(ExitFor(ex), step, ex.HResult).ToExitCode();
        }
    }
}
