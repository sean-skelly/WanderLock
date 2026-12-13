using BLEUnlockWin.Platform;
using Microsoft.Win32;
using Xunit;

namespace BLEUnlockWin.Tests.Platform;

/// <summary>
/// The exe's own install switches (PLAN decision 13): the tray menu runs an elevated copy of the app with
/// <c>--install-unlock-support</c> or <c>--uninstall-unlock-support</c>, which does the work, says how it
/// went, and exits. No path is accepted: only the plug-in the exe carries (or, in a development build, the
/// one in the <c>native\</c> folder) can be installed.
/// </summary>
public sealed class UnlockSupportCommandTests : IDisposable
{
    private readonly string _root = $@"Software\BLEUnlockWin.Tests\{Guid.NewGuid():N}";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private readonly UnlockSupportInstaller _installer;
    private readonly List<(string Text, bool IsError)> _shown = new();
    private Func<Stream?> _bundled = () => null;
    private string? _developmentSource;

    public UnlockSupportCommandTests()
    {
        Directory.CreateDirectory(_dir);
        _installer = new UnlockSupportInstaller(Registry.CurrentUser, _root, Path.Combine(_dir, "installed"));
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
        UnlockSupportCommand.Run(args, _installer, TestStrings.English, (text, isError) => _shown.Add((text, isError)),
            _bundled, _developmentSource);

    private byte[] Installed() => File.ReadAllBytes(Path.Combine(_dir, "installed", "BLEUnlockWin.CredentialProvider.dll"));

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
        // Only a publish for win-x64 embeds the native DLL (BLEUnlockWin.csproj); a normal build has none.
        Assert.Null(BundledUnlockSupport.Open());
    }

    [Fact]
    public void Install_ReportsAFailure()
    {
        // A release build (no development folder) that somehow carries no plug-in.
        Assert.Equal(1, Run(UnlockSupportCommand.InstallSwitch));

        var (text, isError) = Assert.Single(_shown);
        Assert.True(isError);
        Assert.Equal("Unlock support could not be installed: This build doesn't include the sign-in plug-in.", text);
        Assert.False(_installer.IsInstalled);
    }

    [Fact]
    public void Install_SaysWhereThePlugInWasLookedFor_WhenTheDevelopmentFolderHasNone()
    {
        _developmentSource = Path.Combine(_dir, "native", "BLEUnlockWin.CredentialProvider.dll");

        Assert.Equal(1, Run(UnlockSupportCommand.InstallSwitch));

        Assert.Equal(($"Unlock support could not be installed: The sign-in plug-in wasn't found at {_developmentSource}.", true),
            Assert.Single(_shown));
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
}
