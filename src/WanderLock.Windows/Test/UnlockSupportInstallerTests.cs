using WanderLock.Windows.CredentialProvider;
using Microsoft.Win32;

namespace WanderLock.Windows.Test;

/// <summary>
/// Installing the sign-in plug-in (DECISIONS.md 13): the native DLL copied to an admin-only folder and
/// registered as a COM class and a credential provider. Here under a per-test HKCU key and temp folders;
/// the app uses HKLM and Program Files, from an elevated copy of itself.
/// </summary>
public sealed class UnlockSupportInstallerTests : IDisposable
{
    private readonly string _root = $@"Software\WanderLock.Tests\{Guid.NewGuid():N}";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "WanderLockTests", Guid.NewGuid().ToString("N"));
    private readonly UnlockSupportInstaller _installer;

    public UnlockSupportInstallerTests()
    {
        Directory.CreateDirectory(_dir);
        _installer = Installer(untilRestart: false);
        // Windows' own keys, there on every PC
        foreach (var parent in new[] { ProviderKey, ClassKey })
            Registry.CurrentUser.CreateSubKey($@"{_root}\{Path.GetDirectoryName(parent)}").Dispose();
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

    private static string ProviderKey => $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{Clsid}";

    private static string ClassKey => $@"SOFTWARE\Classes\CLSID\{Clsid}";

    private UnlockSupportInstaller Installer(bool untilRestart) =>
        new(Registry.CurrentUser, _root, Path.Combine(_dir, "Program Files"), untilRestart);

    /// <summary>A stand-in for the native DLL: a file with no .NET metadata.</summary>
    private string NativeDll()
    {
        var path = Path.Combine(_dir, "native", "WanderLock.CredentialProvider.dll");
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
    public void ThePlugIn_HasTheAppsName()
    {
        // The plug-in can't refer to the model, so its tile's name is a copy.
        Assert.Equal(AppInfo.Name, WanderLockCredentialProvider.Label);
    }

    [Fact]
    public void Install_CopiesTheDll_AndRegistersIt()
    {
        _installer.Install(NativeDll());

        var installed = Path.Combine(_dir, "Program Files", "WanderLock.CredentialProvider.dll");
        Assert.True(File.Exists(installed));
        Assert.Equal("WanderLock", Value($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{Clsid}"));
        Assert.Equal("WanderLock", Value($@"SOFTWARE\Classes\CLSID\{Clsid}"));
        Assert.Equal(installed, Value($@"SOFTWARE\Classes\CLSID\{Clsid}\InprocServer32"));
        Assert.Equal("Apartment", Value($@"SOFTWARE\Classes\CLSID\{Clsid}\InprocServer32", "ThreadingModel"));
        Assert.Equal(installed, _installer.InstalledDll);
        Assert.True(_installer.IsInstalled);
    }

    [Fact]
    public void Install_ReplacesAnOlderDll()
    {
        _installer.Install(NativeDll());
        var source = NativeDll();
        File.WriteAllBytes(source, [0x4D, 0x5A, 9, 9]);

        _installer.Install(source);

        Assert.Equal([0x4D, 0x5A, 9, 9], File.ReadAllBytes(Path.Combine(_dir, "Program Files", "WanderLock.CredentialProvider.dll")));
    }

    [Fact]
    public void EachStep_IsReported_SoThatAFailureCanNameIt()
    {
        var steps = new List<SetupStep>();

        _installer.Install(NativeDll(), steps.Add);
        _installer.Uninstall(steps.Add);

        Assert.Equal([SetupStep.ReadingPlugIn, SetupStep.CopyingPlugIn, SetupStep.RegisteringPlugIn, SetupStep.UnregisteringPlugIn], steps);
    }

    [Fact]
    public void Uninstall_RemovesTheRegistration_AndTheDll()
    {
        _installer.Install(NativeDll());

        _installer.Uninstall();

        Assert.False(_installer.IsInstalled);
        Assert.Null(Value($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{Clsid}"));
        Assert.Null(Value($@"SOFTWARE\Classes\CLSID\{Clsid}"));
        Assert.False(File.Exists(Path.Combine(_dir, "Program Files", "WanderLock.CredentialProvider.dll")));
        _installer.Uninstall(); // twice is fine
    }

    [Fact]
    public void NotInstalled_AtFirst_OrWhenTheDllIsMissing()
    {
        Assert.False(_installer.IsInstalled);
        Assert.Equal("", _installer.InstalledDll);

        _installer.Install(NativeDll());
        File.Delete(Path.Combine(_dir, "Program Files", "WanderLock.CredentialProvider.dll"));

        Assert.False(_installer.IsInstalled);
        Assert.Equal("", _installer.InstalledDll);
    }

    [Fact]
    public void NotInstalled_WhenAnotherFileIsRegistered()
    {
        _installer.Install(NativeDll());
        using (var server = Registry.CurrentUser.OpenSubKey($@"{_root}\{ClassKey}\InprocServer32", writable: true)!)
            server.SetValue("", NativeDll()); // it exists, but isn't where the installer puts the plug-in

        Assert.False(_installer.IsInstalled);
        Assert.Equal("", _installer.InstalledDll);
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
        Assert.Equal([0x4D, 0x5A, 7, 7], File.ReadAllBytes(Path.Combine(_dir, "Program Files", "WanderLock.CredentialProvider.dll")));
    }

    [Fact]
    public void Install_FromAStream_RefusesTheManagedBuild()
    {
        using var stream = File.OpenRead(typeof(Exports).Assembly.Location);

        Assert.Throws<InvalidOperationException>(() => _installer.Install(stream));
        Assert.False(_installer.IsInstalled);
    }

    [Fact]
    public void DefaultSource_IsTheNativeFolderNextToTheApp()
    {
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "native", "WanderLock.CredentialProvider.dll"),
            UnlockSupportInstaller.DefaultSource);
    }

    /// <summary>
    /// Whether Windows keeps the key in memory only, so that a restart removes it: it then refuses a lasting key inside.
    /// </summary>
    private bool IsGoneAfterARestart(string subKey)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{_root}\{subKey}", writable: true);
        Assert.NotNull(key);
        try
        {
            key.CreateSubKey("probe").Dispose();
            key.DeleteSubKey("probe");
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    private bool[] AreGoneAfterARestart() =>
        [IsGoneAfterARestart(ProviderKey), IsGoneAfterARestart(ClassKey), IsGoneAfterARestart($@"{ClassKey}\InprocServer32")];

    [Fact]
    public void InstallUntilRestart_RegistersInMemoryOnly()
    {
        // If the plug-in ever broke the lock screen, a restart must bring back the normal sign-in, with none of our code.
        var installer = Installer(untilRestart: true);

        installer.Install(NativeDll());

        Assert.Equal([true, true, true], AreGoneAfterARestart());
        Assert.True(installer.IsInstalled);
        Assert.Equal("Apartment", Value($@"{ClassKey}\InprocServer32", "ThreadingModel"));
    }

    [Fact]
    public void Install_Normally_Lasts()
    {
        _installer.Install(NativeDll());

        Assert.Equal([false, false, false], AreGoneAfterARestart());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Install_ReplacesTheOtherKindOfRegistration(bool untilRestart)
    {
        // Windows ignores "in memory only" for a key that exists already.
        Installer(!untilRestart).Install(NativeDll());

        Installer(untilRestart).Install(NativeDll());

        Assert.Equal([untilRestart, untilRestart, untilRestart], AreGoneAfterARestart());
        Assert.True(_installer.IsInstalled);
    }

    [Fact]
    public void AfterTheRestart_ItCountsAsNotInstalled_AndCanBeInstalledAgain()
    {
        var installer = Installer(untilRestart: true);
        installer.Install(NativeDll());

        // What the restart leaves: the DLL, without its registration.
        Registry.CurrentUser.DeleteSubKeyTree($@"{_root}\{ProviderKey}");
        Registry.CurrentUser.DeleteSubKeyTree($@"{_root}\{ClassKey}");

        Assert.False(installer.IsInstalled);
        installer.Install(NativeDll());
        Assert.True(installer.IsInstalled);
    }
}
