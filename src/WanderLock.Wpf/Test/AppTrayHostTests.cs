namespace WanderLock.Wpf.Test;

/// <summary>
/// The tray menu's app-shell actions that need no window: Bluetooth settings, the command line
/// of the elevated copy that installs the sign-in plug-in, and what each button of the update dialog opens.
/// The windows and dialogs themselves aren't tested.
/// </summary>
public sealed class AppTrayHostTests
{
    private readonly Mock<IUrlOpener> _urls = new();
    private readonly AppTrayHost _host;

    public AppTrayHostTests()
    {
        _host = new AppTrayHost(Mock.Of<IPasswordStore>(), TestStrings.English, _urls.Object, Mock.Of<ILogFolder>(), Mock.Of<IUnlockSupport>(),
            new EventScriptEditor("unused", Mock.Of<IProcessLauncher>(), NoLog.Instance), NoLog.Instance);
    }

    [Fact]
    public void OpenBluetoothSettings_OpensTheBluetoothPageOfSettings()
    {
        _host.OpenBluetoothSettings();

        _urls.Verify(u => u.Open("ms-settings:bluetooth"), Times.Once);
    }

    [Fact]
    public void TheElevatedCopy_IsGivenOnlyTheSwitch_WhenTheAppIsItsOwnExe()
    {
        var arguments = UnlockSupportCommand.ElevatedArguments(@"C:\Apps\WanderLock.exe", @"C:\Apps\",
            UnlockSupportCommand.InstallSwitch);

        Assert.Equal(UnlockSupportCommand.InstallSwitch, arguments);
    }

    [Theory]
    [InlineData(@"C:\Program Files\dotnet\dotnet.exe")]
    [InlineData(@"C:\Program Files\dotnet\DOTNET.EXE")]
    public void TheElevatedCopy_RunsTheAppsDll_WhenTheAppRunsUnderDotnet(string processPath)
    {
        var arguments = UnlockSupportCommand.ElevatedArguments(processPath, @"C:\My Apps\BLE\",
            UnlockSupportCommand.UninstallSwitch);

        Assert.Equal($"exec \"C:\\My Apps\\BLE\\WanderLock.dll\" {UnlockSupportCommand.UninstallSwitch}", arguments);
    }

    private static readonly Uri Download = new("https://github.com/owner/repo/releases/download/v2.0/WanderLock.zip");
    private static readonly Uri Releases = new("https://github.com/owner/repo/releases/tag/v2.0");

    [Fact]
    public void TheUpdateDialog_OffersDownload_OnlyWhenThereIsADownload()
    {
        var withDownload = new UpdateCheckResult(UpdateCheckStatus.Available, "2.0", Download, Releases);
        var withoutDownload = new UpdateCheckResult(UpdateCheckStatus.Available, "2.0", null, Releases);

        Assert.Equal([UpdateChoice.Download, UpdateChoice.OpenReleases, UpdateChoice.Cancel], UpdatePrompt.Choices(withDownload));
        Assert.Equal([UpdateChoice.OpenReleases, UpdateChoice.Cancel], UpdatePrompt.Choices(withoutDownload));
    }

    [Theory]
    [InlineData(false, "Update Available")]
    [InlineData(true, "Important Update Available")]
    public void TheUpdateDialog_SaysWhenAnUpdateIsImportant(bool isImportant, string expected) // UPD-12
    {
        var result = new UpdateCheckResult(UpdateCheckStatus.Available, "2.0", Download, Releases, IsImportant: isImportant);

        Assert.Equal(expected, TestStrings.English[UpdatePrompt.Heading(result)]);
    }

    [Fact]
    public void EachUpdateChoice_OpensItsOwnPage_AndCancelOpensNothing()
    {
        var result = new UpdateCheckResult(UpdateCheckStatus.Available, "2.0", Download, Releases);

        Assert.Equal(Download.OriginalString, UpdatePrompt.UrlFor(result, UpdateChoice.Download));
        Assert.Equal(Releases.OriginalString, UpdatePrompt.UrlFor(result, UpdateChoice.OpenReleases));
        Assert.Equal("", UpdatePrompt.UrlFor(result, UpdateChoice.Cancel));
    }

    [Fact]
    public void AnUpdateChoiceWithoutAPage_OpensNothing()
    {
        var result = new UpdateCheckResult(UpdateCheckStatus.Available, "2.0");

        Assert.Equal("", UpdatePrompt.UrlFor(result, UpdateChoice.Download));
        Assert.Equal("", UpdatePrompt.UrlFor(result, UpdateChoice.OpenReleases));
    }
}
