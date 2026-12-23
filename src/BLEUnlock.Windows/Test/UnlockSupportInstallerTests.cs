using BLEUnlock.Windows.CredentialProvider;
using Microsoft.Win32;

namespace BLEUnlock.Windows.Test;

/// <summary>
/// Installing the sign-in plug-in (PLAN decision 13): the native DLL copied to an admin-only folder and
/// registered as a COM class and a credential provider. Here under a per-test HKCU key and temp folders;
/// the app uses HKLM and Program Files, from an elevated copy of itself.
/// </summary>
public sealed class UnlockSupportInstallerTests : IDisposable
{
    private readonly string _root = $@"Software\BLEUnlockWin.Tests\{Guid.NewGuid():N}";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private readonly UnlockSupportInstaller _installer;

    public UnlockSupportInstallerTests()
    {
        Directory.CreateDirectory(_dir);
        _installer = new UnlockSupportInstaller(Registry.CurrentUser, _root, Path.Combine(_dir, "Program Files"));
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

    private static string Clsid => Exports.ProviderClsid.ToString("B").ToUpperInvariant();

    /// <summary>A stand-in for the native DLL: a file with no .NET metadata.</summary>
    private string NativeDll()
    {
        var path = Path.Combine(_dir, "native", "BLEUnlockWin.CredentialProvider.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0x4D, 0x5A, 1, 2, 3]); // not a .NET assembly
        return path;
    }

    private string? Value(string subKey, string? name = null)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{_root}\{subKey}");
        return key?.GetValue(name ?? "") as string;
    }

    [Fact]
    public void Install_CopiesTheDll_AndRegistersIt()
    {
        _installer.Install(NativeDll());

        var installed = Path.Combine(_dir, "Program Files", "BLEUnlockWin.CredentialProvider.dll");
        Assert.True(File.Exists(installed));
        Assert.Equal("BLE Unlock Win", Value($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{Clsid}"));
        Assert.Equal("BLE Unlock Win", Value($@"SOFTWARE\Classes\CLSID\{Clsid}"));
        Assert.Equal(installed, Value($@"SOFTWARE\Classes\CLSID\{Clsid}\InprocServer32"));
        Assert.Equal("Apartment", Value($@"SOFTWARE\Classes\CLSID\{Clsid}\InprocServer32", "ThreadingModel"));
        Assert.True(_installer.IsInstalled);
    }

    [Fact]
    public void Install_ReplacesAnOlderDll()
    {
        _installer.Install(NativeDll());
        var source = NativeDll();
        File.WriteAllBytes(source, [0x4D, 0x5A, 9, 9]);

        _installer.Install(source);

        Assert.Equal([0x4D, 0x5A, 9, 9], File.ReadAllBytes(Path.Combine(_dir, "Program Files", "BLEUnlockWin.CredentialProvider.dll")));
    }

    [Fact]
    public void Uninstall_RemovesTheRegistration_AndTheDll()
    {
        _installer.Install(NativeDll());

        _installer.Uninstall();

        Assert.False(_installer.IsInstalled);
        Assert.Null(Value($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{Clsid}"));
        Assert.Null(Value($@"SOFTWARE\Classes\CLSID\{Clsid}"));
        Assert.False(File.Exists(Path.Combine(_dir, "Program Files", "BLEUnlockWin.CredentialProvider.dll")));
        _installer.Uninstall(); // twice is fine
    }

    [Fact]
    public void NotInstalled_AtFirst_OrWhenTheDllIsMissing()
    {
        Assert.False(_installer.IsInstalled);

        _installer.Install(NativeDll());
        File.Delete(Path.Combine(_dir, "Program Files", "BLEUnlockWin.CredentialProvider.dll"));

        Assert.False(_installer.IsInstalled);
    }

    [Fact]
    public void Install_RefusesAMissingFile_OrTheManagedBuild()
    {
        Assert.Throws<FileNotFoundException>(() => _installer.Install(Path.Combine(_dir, "nope.dll")));

        // The plug-in's normal .NET build (next to the tests) must never be loaded into the lock screen.
        var managed = typeof(Exports).Assembly.Location;
        Assert.Throws<InvalidOperationException>(() => _installer.Install(managed));
        Assert.False(_installer.IsInstalled);
    }

    [Fact]
    public void Install_FromAStream_AsTheSingleExeDoes()
    {
        using var stream = new MemoryStream([0x4D, 0x5A, 7, 7]);

        _installer.Install(stream);

        Assert.True(_installer.IsInstalled);
        Assert.Equal([0x4D, 0x5A, 7, 7], File.ReadAllBytes(Path.Combine(_dir, "Program Files", "BLEUnlockWin.CredentialProvider.dll")));
    }

    [Fact]
    public void Install_FromAStream_RefusesTheManagedBuild()
    {
        using var stream = File.OpenRead(typeof(Exports).Assembly.Location);

        Assert.Throws<InvalidOperationException>(() => _installer.Install(stream));
        Assert.False(_installer.IsInstalled);
    }

    // ----- Whether the installed plug-in is the one this app carries -----

    private static Func<Stream?> Carried(params byte[] image) => () => new MemoryStream(image);

    [Fact]
    public void NotOutdated_WhenNotInstalled()
    {
        Assert.False(_installer.IsOutdated(Carried(0x4D, 0x5A, 2)));
    }

    [Fact]
    public void NotOutdated_WhenTheInstalledPlugInIsTheCarriedOne()
    {
        _installer.Install(new MemoryStream([0x4D, 0x5A, 2]));

        Assert.False(_installer.IsOutdated(Carried(0x4D, 0x5A, 2)));
    }

    [Fact]
    public void Outdated_WhenTheAppCarriesADifferentPlugIn_UntilItIsInstalled()
    {
        // The app was updated, the plug-in installed by the old one wasn't.
        _installer.Install(new MemoryStream([0x4D, 0x5A, 1]));
        var carried = Carried(0x4D, 0x5A, 2, 2);

        Assert.True(_installer.IsOutdated(carried));

        using (var stream = carried())
            _installer.Install(stream!);

        Assert.False(_installer.IsOutdated(carried));
    }

    [Fact]
    public void NotOutdated_WhenTheAppCarriesNoPlugIn()
    {
        // A normal (not published) build: there is nothing to update to.
        _installer.Install(new MemoryStream([0x4D, 0x5A, 1]));

        Assert.False(_installer.IsOutdated(() => null));
    }

    [Fact]
    public void TheCarriedPlugIn_IsReadOnce_AndTheInstalledOne_OnlyWhenItChanges()
    {
        // The tray menu asks every second while it is open.
        _installer.Install(new MemoryStream([0x4D, 0x5A, 1]));
        var opened = 0;
        Func<Stream?> carried = () => { opened++; return new MemoryStream([0x4D, 0x5A, 2]); };

        for (var i = 0; i < 5; i++)
            Assert.True(_installer.IsOutdated(carried));

        Assert.Equal(1, opened);
    }

    [Fact]
    public void DefaultSource_IsTheNativeFolderNextToTheApp()
    {
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "native", "BLEUnlockWin.CredentialProvider.dll"),
            UnlockSupportInstaller.DefaultSource);
    }
}
