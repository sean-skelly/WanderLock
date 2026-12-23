namespace BLEUnlock.Wpf.Test;

/// <summary>
/// The sign-in plug-in this app would install: the one embedded in a published exe, or in a development build
/// the native DLL in the <c>native\</c> folder. The test build carries none of its own.
/// </summary>
public sealed class BundledUnlockSupportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void ABuildThatIsntPublished_CarriesNoPlugIn()
    {
        Assert.Null(BundledUnlockSupport.Open());
        Assert.Null(BundledUnlockSupport.OpenCarried(developmentSource: null));
    }

    [Fact]
    public void ADevelopmentBuild_CarriesThePlugInInItsNativeFolder()
    {
        Directory.CreateDirectory(_dir);
        var source = Path.Combine(_dir, "BLEUnlockWin.CredentialProvider.dll");
        File.WriteAllBytes(source, [0x4D, 0x5A, 3]);

        using var carried = BundledUnlockSupport.OpenCarried(source);

        Assert.NotNull(carried);
        var bytes = new MemoryStream();
        carried.CopyTo(bytes);
        Assert.Equal([0x4D, 0x5A, 3], bytes.ToArray());
    }

    [Fact]
    public void ADevelopmentBuild_WithoutTheNativeFolder_CarriesNoPlugIn()
    {
        Assert.Null(BundledUnlockSupport.OpenCarried(Path.Combine(_dir, "missing.dll")));
    }
}
