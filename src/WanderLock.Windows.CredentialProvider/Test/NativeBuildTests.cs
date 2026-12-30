using System.Runtime.InteropServices;
using WanderLock.Windows.CredentialProvider.Interop;

namespace WanderLock.Windows.CredentialProvider.Test;

/// <summary>
/// The Native AOT build of the plug-in, loaded the way LogonUI loads it (LoadLibrary, then the exports).
/// Catches what works as normal .NET but breaks when compiled to native code. Needs the native DLL:
/// <c>dotnet publish src/WanderLock.Windows.CredentialProvider/Lib -c Release -r win-x64</c>; skipped without it.
/// </summary>
public unsafe class NativeBuildTests
{
    private static string NativeDllPath => Path.Combine(TestPaths.Source, "WanderLock.Windows.CredentialProvider", "Lib",
        "bin", "Release", "net11.0-windows", "win-x64", "publish", "WanderLock.CredentialProvider.dll");

    [Fact]
    public void NativeDll_ExportsTheComEntryPoints_AndOffersNothingYet()
    {
        if (!File.Exists(NativeDllPath))
            Assert.Skip($"Native build not found; publish it first ({NativeDllPath}).");

        var library = NativeLibrary.Load(NativeDllPath);
        // Never freed: a Native AOT library can't be unloaded (DllCanUnloadNow says so too).
        var getClassObject = (delegate* unmanaged<Guid*, Guid*, nint*, int>)NativeLibrary.GetExport(library, "DllGetClassObject");
        var canUnloadNow = (delegate* unmanaged<int>)NativeLibrary.GetExport(library, "DllCanUnloadNow");

        Assert.Equal(HResults.S_FALSE, canUnloadNow());
        CredentialProviderComTests.AssertOffersNothingYet(CredentialProviderComTests.CreateThroughCom(getClassObject));
    }
}
