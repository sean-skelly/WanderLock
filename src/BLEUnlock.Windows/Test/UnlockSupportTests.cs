using Microsoft.Win32;

namespace BLEUnlock.Windows.Test;

/// <summary>
/// Whether the sign-in plug-in is installed, and whether it is the one this copy of the app carries. Under a per-test
/// HKCU key and temp folder, as in <see cref="UnlockSupportInstallerTests"/>.
/// </summary>
public sealed class UnlockSupportTests : IDisposable
{
    private readonly string _root = $@"Software\BLEUnlockWin.Tests\{Guid.NewGuid():N}";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private readonly UnlockSupportInstaller _installer;
    private int _opened; // how often the carried plug-in was read

    public UnlockSupportTests()
    {
        _installer = new UnlockSupportInstaller(Registry.CurrentUser, _root, _dir, untilRestart: false);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static byte[] Image(params byte[] version) => [0x4D, 0x5A, .. version]; // not a .NET assembly

    private void Install(params byte[] version) => _installer.Install(new MemoryStream(Image(version)));

    /// <summary>The app, carrying this version of the plug-in.</summary>
    private UnlockSupport AppCarrying(params byte[] version) => new(_installer, () =>
    {
        _opened++;
        return new MemoryStream(Image(version));
    });

    [Fact]
    public void IsInstalled_FollowsTheInstallation()
    {
        var support = AppCarrying(1);
        Assert.False(support.IsInstalled);

        Install(1);
        Assert.True(support.IsInstalled);

        _installer.Uninstall();
        Assert.False(support.IsInstalled);
    }

    [Fact]
    public void NotInstalled_NeedsNoUpdate()
    {
        Assert.False(AppCarrying(2).NeedsUpdate);
        Assert.Equal(0, _opened); // nothing to compare with
    }

    [Fact]
    public void TheCarriedPlugInInstalled_NeedsNoUpdate()
    {
        Install(2);

        Assert.False(AppCarrying(2).NeedsUpdate);
    }

    [Fact]
    public void ADifferentPlugInInstalled_NeedsAnUpdate_UntilTheCarriedOneIsInstalled()
    {
        // The app was updated, the plug-in installed by the old one wasn't.
        Install(1);
        var support = AppCarrying(2, 2);

        Assert.True(support.NeedsUpdate);

        Install(2, 2);

        Assert.False(support.NeedsUpdate);
    }

    [Fact]
    public void AnAppThatCarriesNoPlugIn_OffersNoUpdate()
    {
        // A normal (not published) build: there is nothing to update to.
        Install(1);

        Assert.False(new UnlockSupport(_installer, () => null).NeedsUpdate);
    }

    [Fact]
    public void AnInstalledPlugInThatCannotBeRead_OffersNoUpdate()
    {
        Install(1);
        using var inUse = new FileStream(_installer.InstalledDll, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.False(AppCarrying(2).NeedsUpdate);
    }

    [Fact]
    public void TheCarriedPlugIn_IsReadOnce()
    {
        // The tray menu asks every second while it is open.
        Install(1);
        var support = AppCarrying(2);

        for (var i = 0; i < 5; i++)
            Assert.True(support.NeedsUpdate);

        Assert.Equal(1, _opened);
    }

    [Fact]
    public void TheInstalledPlugIn_IsReadAgainOnlyWhenItChanges()
    {
        Install(1);
        var support = AppCarrying(2);
        Assert.True(support.NeedsUpdate);

        using (new FileStream(_installer.InstalledDll, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.True(support.NeedsUpdate); // unchanged, so not opened: it couldn't be
    }

    [Fact]
    public void Constructor_RequiresItsDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new UnlockSupport(null!, () => null));
        Assert.Throws<ArgumentNullException>(() => new UnlockSupport(_installer, null!));
    }
}
