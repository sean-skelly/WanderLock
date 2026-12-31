using Microsoft.Win32;

namespace WanderLock.Windows.Test;

/// <summary>
/// Whether the sign-in plug-in is installed, and whether this copy of the app carries a newer one or needs one. Under a per-test
/// HKCU key and temp folder, as in <see cref="UnlockSupportInstallerTests"/>.
/// </summary>
public sealed class UnlockSupportTests : IDisposable
{
    private readonly string _root = $@"Software\WanderLock.Tests\{Guid.NewGuid():N}";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "WanderLockTests", Guid.NewGuid().ToString("N"));
    private readonly UnlockSupportInstaller _installer;
    private int _opened; // how often the carried plug-in was read
    private int _installs;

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

    /// <summary>A stand-in for the DLL: its version, and a build number to tell two builds of one version apart.</summary>
    private static byte[] Image(string version, byte build)
    {
        var parts = Version.Parse(version);
        return [0x4D, 0x5A, (byte)parts.Major, (byte)parts.Minor, (byte)parts.Build, build]; // not a .NET assembly
    }

    private static Version VersionOf(string path)
    {
        var image = File.ReadAllBytes(path);
        return new Version(image[2], image[3], image[4]);
    }

    private void Install(string version, byte build = 0)
    {
        _installer.Install(new MemoryStream(Image(version, build)));
        // The file is read again when its size or time changes. All stand-ins have the same size, and two installs in one
        // test can fall within the same tick of the clock, so each gets a time of its own.
        File.SetLastWriteTimeUtc(_installer.InstalledDll, new DateTime(2026, 1, 1, 0, 0, ++_installs, DateTimeKind.Utc));
    }

    /// <summary>The app, carrying this version of the plug-in.</summary>
    private UnlockSupport AppCarrying(string version, string required = "1.0", byte build = 0, bool isDevelopmentBuild = false) =>
        new(_installer, () =>
        {
            _opened++;
            return new MemoryStream(Image(version, build));
        }, Version.Parse(version), Version.Parse(required), isDevelopmentBuild, VersionOf);

    [Fact]
    public void IsInstalled_FollowsTheInstallation()
    {
        var support = AppCarrying("1.0.0");
        Assert.False(support.IsInstalled);

        Install("1.0.0");
        Assert.True(support.IsInstalled);

        _installer.Uninstall();
        Assert.False(support.IsInstalled);
    }

    [Fact]
    public void TheCarriedVersion_IsKnown_WhetherOrNotAnythingIsInstalled() =>
        Assert.Equal(new Version(1, 2, 3), AppCarrying("1.2.3", required: "1.2").CarriedVersion);

    [Fact]
    public void NotInstalled_ThereIsNothingToUpdate()
    {
        var support = AppCarrying("2.0.0", required: "2.0");

        Assert.False(support.HasUpdate);
        Assert.False(support.RequiresUpdate);
        Assert.Equal(0, _opened); // nothing to compare with
    }

    [Theory]
    [InlineData("1.0.0", "1.0.0", "1.0", false, false)]
    [InlineData("1.0.0", "1.0.1", "1.0", true, false)]  // newer, but the old one still works
    [InlineData("1.0.0", "1.1.0", "1.0", true, false)]  // the app can do without what 1.1 added
    [InlineData("1.0.9", "1.1.0", "1.1", true, true)]   // or it can't
    [InlineData("1.9.0", "1.0.0", "1.0", false, false)] // an older app: the newer plug-in works with it too
    [InlineData("1.9.9", "2.0.0", "2.0", true, true)]   // a breaking change
    [InlineData("2.0.0", "1.9.9", "1.0", false, true)]  // an older app, from before the breaking change
    [InlineData("0.0.0", "1.0.0", "1.0", true, true)]   // a file without a version
    public void AnUpdate_IsOfferedForANewerPlugIn_AndRequiredForOneThatDoesNotWork(string installed, string carried, string required,
        bool hasUpdate, bool requiresUpdate)
    {
        Install(installed);
        var support = AppCarrying(carried, required);

        Assert.Equal(hasUpdate, support.HasUpdate);
        Assert.Equal(requiresUpdate, support.RequiresUpdate);
    }

    [Fact]
    public void InstallingTheCarriedPlugIn_IsTheUpdate()
    {
        Install("1.5.0");
        var support = AppCarrying("2.0.0", required: "2.0");
        Assert.True(support.RequiresUpdate);

        Install("2.0.0");

        Assert.False(support.HasUpdate);
        Assert.False(support.RequiresUpdate);
    }

    [Theory]
    [InlineData(false)] // each build differs, if only by its commit: no news for users
    [InlineData(true)] // while working on the plug-in, its latest build is what counts
    public void AnotherBuildOfTheSameVersion_IsAnUpdateOnlyForADevelopmentBuild(bool isDevelopmentBuild)
    {
        Install("1.0.0", build: 1);
        var support = AppCarrying("1.0.0", build: 2, isDevelopmentBuild: isDevelopmentBuild);

        Assert.Equal(isDevelopmentBuild, support.HasUpdate);
        Assert.False(support.RequiresUpdate);

        Install("1.0.0", build: 2);
        Assert.False(support.HasUpdate);
    }

    [Fact]
    public void AnAppThatCarriesNoPlugIn_OffersNoUpdate()
    {
        // A normal (not published) build: there is nothing to update to.
        Install("1.0.0");

        Assert.False(new UnlockSupport(_installer, () => null, new Version(1, 1, 0), new Version(1, 0), isDevelopmentBuild: false, VersionOf).HasUpdate);
    }

    [Fact]
    public void AnInstalledPlugInThatCannotBeRead_IsLeftAlone()
    {
        Install("1.0.0");
        using var inUse = new FileStream(_installer.InstalledDll, FileMode.Open, FileAccess.Read, FileShare.None);
        var support = AppCarrying("2.0.0", required: "2.0");

        Assert.False(support.HasUpdate);
        Assert.False(support.RequiresUpdate); // it may well work
    }

    [Fact]
    public void TheCarriedPlugIn_IsReadOnce()
    {
        // The tray menu asks every second while it is open.
        Install("1.0.0");
        var support = AppCarrying("1.1.0");

        for (var i = 0; i < 5; i++)
            Assert.True(support.HasUpdate);

        Assert.Equal(1, _opened);
    }

    [Fact]
    public void TheInstalledPlugIn_IsReadAgainOnlyWhenItChanges()
    {
        Install("1.0.0");
        var support = AppCarrying("1.1.0");
        Assert.True(support.HasUpdate);

        using (new FileStream(_installer.InstalledDll, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.True(support.HasUpdate); // unchanged, so not opened: it couldn't be
    }

    [Fact]
    public void Description_ForTheLog_GivesTheVersions()
    {
        Assert.Equal("not installed", AppCarrying("1.0.0").Description);
        Install("1.0.0");
        Assert.Equal("installed (1.0.0)", AppCarrying("1.0.0").Description);
        Assert.Equal("installed (1.0.0, this app has 1.1.0)", AppCarrying("1.1.0").Description);
        Assert.Equal("installed (1.0.0, another build)", AppCarrying("1.0.0", build: 2, isDevelopmentBuild: true).Description);
        Assert.Equal("installed, but needs an update (1.0.0, this app needs 2.1)",
            AppCarrying("2.1.0", required: "2.1").Description);
    }

    [Fact]
    public void Constructor_RequiresItsDependencies()
    {
        var version = new Version(1, 0, 0);

        Assert.Throws<ArgumentNullException>(() => new UnlockSupport(null!, () => null, version, version, false));
        Assert.Throws<ArgumentNullException>(() => new UnlockSupport(_installer, null!, version, version, false));
        Assert.Throws<ArgumentNullException>(() => new UnlockSupport(_installer, () => null, null!, version, false));
        Assert.Throws<ArgumentNullException>(() => new UnlockSupport(_installer, () => null, version, null!, false));
    }
}
