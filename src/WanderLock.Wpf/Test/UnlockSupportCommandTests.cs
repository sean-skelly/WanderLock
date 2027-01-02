using System.Security.Principal;
using Microsoft.Win32;

namespace WanderLock.Wpf.Test;

/// <summary>
/// The exe's own switches for what needs an administrator (DECISIONS.md 13 and 18): the tray menu runs an elevated copy
/// of the app that installs or removes unlock support, or shows the password dialog, says how it went, and exits. No path is
/// accepted: only the plug-in the exe carries (or, in a development build, the one in the <c>native\</c> folder) can be
/// installed.
/// </summary>
public sealed class UnlockSupportCommandTests : IDisposable
{
    private readonly string _root = $@"Software\WanderLock.Tests\{Guid.NewGuid():N}";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "WanderLockTests", Guid.NewGuid().ToString("N"));
    private readonly UnlockSupportInstaller _installer;
    private readonly List<(string Text, bool IsError)> _shown = [];
    private readonly WindowsPasswordStore _passwords;
    private Func<WindowsPasswordStore, PasswordAnswer> _askPassword = _ => new PasswordAnswer(IsDone: false); // cancelled
    private Func<Stream?> _bundled = () => null;
    private string? _developmentSource;

    public UnlockSupportCommandTests()
    {
        Directory.CreateDirectory(_dir);
        _installer = new UnlockSupportInstaller(Registry.CurrentUser, _root, Path.Combine(_dir, "installed"), untilRestart: false);
        _passwords = Store("S-1-5-21-1-2-3-1001");
    }

    private WindowsPasswordStore Store(string user) =>
        new(Path.Combine(_dir, "data"), new SecurityIdentifier(user), owner: null);

    /// <summary>The user types a password and presses OK.</summary>
    private static PasswordAnswer TypeOne(WindowsPasswordStore store)
    {
        store.Save("secret");
        return new PasswordAnswer(IsDone: true);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private int? Run(params string[] args) =>
        UnlockSupportCommand.Run(args, _installer, () => _passwords, TestStrings.English, (text, isError) => _shown.Add((text, isError)),
            _askPassword, _bundled, _developmentSource);

    private const int FileNotFound = unchecked((int)0x80070002);
    private const int DiskFull = unchecked((int)0x80070070);
    private const int InvalidOperation = unchecked((int)0x80131509);

    /// <summary>What the app reads from the exit code.</summary>
    private static UnlockSupportResult Result(int? exitCode) =>
        UnlockSupportResult.FromExitCode(Assert.NotNull(exitCode)) ?? throw new InvalidOperationException($"unexpected exit code {exitCode}");

    private byte[] Installed() => File.ReadAllBytes(Path.Combine(_dir, "installed", "WanderLock.CredentialProvider.dll"));

    private string NativeDll(byte marker = 1)
    {
        var path = Path.Combine(_dir, $"native-{marker}.dll");
        File.WriteAllBytes(path, [0x4D, 0x5A, marker]);
        return path;
    }

    [Fact]
    public void OtherArguments_AreNotACommand()
    {
        Assert.Null(Run());
        Assert.Null(Run("--simulate"));
        Assert.Empty(_shown);
    }

    [Fact]
    public void Install_UsesThePlugInBundledInTheExe()
    {
        _bundled = () => new MemoryStream([0x4D, 0x5A, 5]);

        Assert.Equal(0, Run(UnlockSupportCommand.InstallSwitch));

        Assert.True(_installer.IsInstalled);
        Assert.Equal([0x4D, 0x5A, 5], Installed());
        Assert.Equal(("Unlock support was installed. It is used the next time this PC is locked.", false), Assert.Single(_shown));
    }

    [Fact]
    public void Install_IgnoresAPath_SoNoOtherDllCanBeInstalled()
    {
        // An elevated install of any DLL as a SYSTEM plug-in would be a gift to malware: no path is accepted.
        _bundled = () => new MemoryStream([0x4D, 0x5A, 5]);

        Assert.Equal(0, Run(UnlockSupportCommand.InstallSwitch, NativeDll(6)));

        Assert.Equal([0x4D, 0x5A, 5], Installed());
    }

    [Fact]
    public void Install_FromTheDevelopmentFolder_WhenTheBuildCarriesNoPlugIn()
    {
        _developmentSource = NativeDll(7);

        Assert.Equal(0, Run(UnlockSupportCommand.InstallSwitch));

        Assert.Equal([0x4D, 0x5A, 7], Installed());
    }

    [Fact]
    public void Install_PrefersTheBundledPlugIn_OverTheDevelopmentFolder()
    {
        _bundled = () => new MemoryStream([0x4D, 0x5A, 5]);
        _developmentSource = NativeDll(7);

        Assert.Equal(0, Run(UnlockSupportCommand.InstallSwitch));

        Assert.Equal([0x4D, 0x5A, 5], Installed());
    }

    [Fact]
    public void TheTestBuild_HasNoBundledPlugIn()
    {
        // Only a publish for win-x64 embeds the native DLL (WanderLock.Wpf.csproj); a normal build has none.
        Assert.Null(BundledUnlockSupport.Open());
    }

    [Fact]
    public void Install_ReportsAFailure()
    {
        // A release build (no development folder) that somehow carries no plug-in.
        Assert.Equal(new UnlockSupportResult(UnlockSupportExit.NoPlugIn, SetupStep.ReadingPlugIn, FileNotFound), Result(Run(UnlockSupportCommand.InstallSwitch)));

        var (text, isError) = Assert.Single(_shown);
        Assert.True(isError);
        Assert.Equal("Unlock support could not be installed: This build doesn't include the sign-in plug-in.", text);
        Assert.False(_installer.IsInstalled);
    }

    [Fact]
    public void Install_SaysWhereThePlugInWasLookedFor_WhenTheDevelopmentFolderHasNone()
    {
        _developmentSource = Path.Combine(_dir, "native", "WanderLock.CredentialProvider.dll");

        Assert.Equal(new UnlockSupportResult(UnlockSupportExit.NoPlugIn, SetupStep.ReadingPlugIn, FileNotFound), Result(Run(UnlockSupportCommand.InstallSwitch)));

        Assert.Equal(($"Unlock support could not be installed: The sign-in plug-in wasn't found at {_developmentSource}.", true),
            Assert.Single(_shown));
    }

    [Fact]
    public void Install_AsksForThePassword_InTheSameElevatedCopy()
    {
        // So that setting up needs one administrator prompt.
        _developmentSource = NativeDll();
        var installedFirst = false;
        _askPassword = store =>
        {
            installedFirst = _installer.IsInstalled;
            return TypeOne(store);
        };

        Assert.Equal(0, Run(UnlockSupportCommand.InstallSwitch));

        Assert.True(installedFirst);
        Assert.True(_passwords.HasPassword);
        Assert.False(Assert.Single(_shown).IsError);
    }

    [Fact]
    public void Install_KeepsAPasswordThatIsThere_WithoutAsking()
    {
        _passwords.Save("secret"); // Update Unlock Support…
        _developmentSource = NativeDll();
        _askPassword = _ => throw new InvalidOperationException("asked");

        Assert.Equal(0, Run(UnlockSupportCommand.InstallSwitch));

        Assert.True(_passwords.HasPassword);
    }

    [Fact]
    public void Install_StaysInstalled_WhenThePasswordIsNotGiven()
    {
        _developmentSource = NativeDll();

        Assert.Equal(0, Run(UnlockSupportCommand.InstallSwitch)); // the dialog is cancelled

        Assert.True(_installer.IsInstalled);
        Assert.False(_passwords.HasPassword);
    }

    [Fact]
    public void AFailedInstall_DoesNotAskForThePassword()
    {
        _askPassword = _ => throw new InvalidOperationException("asked");

        Assert.Equal(new UnlockSupportResult(UnlockSupportExit.NoPlugIn, SetupStep.ReadingPlugIn, FileNotFound), Result(Run(UnlockSupportCommand.InstallSwitch)));
    }

    [Fact]
    public void SetPassword_StoresIt_AndSaysNothingMore()
    {
        _askPassword = TypeOne;

        Assert.Equal(0, Run(UnlockSupportCommand.SetPasswordSwitch));

        Assert.True(_passwords.HasPassword);
        Assert.Empty(_shown);
    }

    [Fact]
    public void SetPassword_Cancelled_HasItsOwnExitCode()
    {
        Assert.Equal((int)UnlockSupportExit.Cancelled, Run(UnlockSupportCommand.SetPasswordSwitch));

        Assert.False(_passwords.HasPassword);
        Assert.Empty(_shown);
    }

    [Fact]
    public void SetPassword_ReportsThatNobodyIsSignedIn()
    {
        var exit = UnlockSupportCommand.Run([UnlockSupportCommand.SetPasswordSwitch], _installer,
            () => throw new InvalidOperationException("nobody"), TestStrings.English, (text, isError) => _shown.Add((text, isError)),
            _askPassword, _bundled, _developmentSource);

        Assert.Equal(new UnlockSupportResult(UnlockSupportExit.Failed, SetupStep.OpeningPassword, InvalidOperation), Result(exit));
        Assert.Equal(("The password could not be saved: nobody", true), Assert.Single(_shown));
    }

    [Fact]
    public void APasswordOnTheCommandLine_IsIgnored()
    {
        // Other programs can read a command line.
        Assert.Equal((int)UnlockSupportExit.Cancelled, Run(UnlockSupportCommand.SetPasswordSwitch, "secret"));

        Assert.False(_passwords.HasPassword);
    }

    [Fact]
    public void RemovingThePasswordInTheDialog_RemovesOnlyThisUsers_AndSaysSo()
    {
        _askPassword = store =>
        {
            store.Clear(); // the Remove Password button
            return new PasswordAnswer(IsDone: true);
        };
        var other = Store("S-1-5-21-1-2-3-1002");
        _passwords.Save("secret");
        other.Save("theirs");

        Assert.Equal(0, Run(UnlockSupportCommand.SetPasswordSwitch));

        Assert.False(_passwords.HasPassword);
        Assert.True(other.HasPassword);
        Assert.Equal(("The stored password was removed.", false), Assert.Single(_shown));
    }

    [Fact]
    public void Uninstall_RemovesEveryonesPassword()
    {
        // Nothing can use them any more.
        var other = Store("S-1-5-21-1-2-3-1002");
        _passwords.Save("secret");
        other.Save("theirs");

        Assert.Equal(0, Run(UnlockSupportCommand.UninstallSwitch));

        Assert.False(_passwords.HasPassword);
        Assert.False(other.HasPassword);
    }

    [Fact]
    public void Uninstall_RemovesIt()
    {
        _developmentSource = NativeDll();
        Run(UnlockSupportCommand.InstallSwitch);
        _shown.Clear();

        Assert.Equal(0, Run(UnlockSupportCommand.UninstallSwitch));

        Assert.False(_installer.IsInstalled);
        Assert.Equal(("Unlock support was removed.", false), Assert.Single(_shown));
    }

    [Fact]
    public void AFileThatCannotBeReplaced_HasItsOwnExitCode()
    {
        File.WriteAllText(Path.Combine(_dir, "installed"), "a file where the folder belongs");
        _developmentSource = NativeDll();

        var result = Result(Run(UnlockSupportCommand.InstallSwitch));

        Assert.Equal((UnlockSupportExit.FileProblem, SetupStep.CopyingPlugIn), (result.Exit, result.Step));
        Assert.NotEqual(0, result.Error);
    }

    [Fact]
    public void APasswordThatCannotBeStored_IsNotCalledCancelled()
    {
        // The dialog has shown the error, and then the user gave up.
        _askPassword = _ => new PasswordAnswer(IsDone: false, new IOException("disk full", DiskFull));

        Assert.Equal(new UnlockSupportResult(UnlockSupportExit.FileProblem, SetupStep.ChangingPassword, DiskFull),
            Result(Run(UnlockSupportCommand.SetPasswordSwitch)));

        Assert.Empty(_shown);
    }

    [Fact]
    public void AnInstallWithoutItsPassword_IsDone_ButSaysWhatFailed()
    {
        _developmentSource = NativeDll();
        _askPassword = _ => new PasswordAnswer(IsDone: false, new IOException("disk full", DiskFull));

        Assert.Equal(new UnlockSupportResult(UnlockSupportExit.Done, SetupStep.ChangingPassword, DiskFull),
            Result(Run(UnlockSupportCommand.InstallSwitch)));

        Assert.True(_installer.IsInstalled);
        Assert.False(Assert.Single(_shown).IsError);
    }

    [Fact]
    public void AnUninstallThatCannotFindThePasswords_SaysSo()
    {
        var exit = UnlockSupportCommand.Run([UnlockSupportCommand.UninstallSwitch], _installer,
            () => throw new InvalidOperationException("nobody"), TestStrings.English, (text, isError) => _shown.Add((text, isError)),
            _askPassword, _bundled, _developmentSource);

        Assert.Equal(new UnlockSupportResult(UnlockSupportExit.Failed, SetupStep.DeletingPasswords, InvalidOperation), Result(exit));
    }
}
