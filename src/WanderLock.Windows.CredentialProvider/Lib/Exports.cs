using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using WanderLock.Windows.CredentialProvider.Interop;

namespace WanderLock.Windows.CredentialProvider;

/// <summary>
/// The DLL's COM entry points, exported by Native AOT. Nothing may throw out of these: an exception in a
/// native entry point would end LogonUI, so everything fails closed with an HRESULT.
/// </summary>
internal static unsafe class Exports
{
    /// <summary>This provider's CLSID, registered under Credential Providers and HKCR\CLSID.</summary>
    public static readonly Guid ProviderClsid = new("BE90E997-BF1B-434F-B174-792A82582517");

    [UnmanagedCallersOnly(EntryPoint = "DllGetClassObject")]
    public static int DllGetClassObject(Guid* clsid, Guid* iid, nint* result) => DllGetClassObjectCore(clsid, iid, result);

    [UnmanagedCallersOnly(EntryPoint = "DllCanUnloadNow")]
    public static int DllCanUnloadNow() => DllCanUnloadNowCore();

    internal static int DllGetClassObjectCore(Guid* clsid, Guid* iid, nint* result)
    {
        if (result == null)
            return HResults.E_POINTER;
        *result = 0;
        try
        {
            if (clsid == null || iid == null)
                return HResults.E_INVALIDARG;
            if (*clsid != ProviderClsid)
                return HResults.CLASS_E_CLASSNOTAVAILABLE;
            var hr = ComServer.QueryInterface(new ClassFactory(), *iid, out var pointer);
            *result = pointer;
            return hr;
        }
        catch
        {
            return HResults.E_FAIL;
        }
    }

    /// <summary>Never: a Native AOT library can't be unloaded.</summary>
    internal static int DllCanUnloadNowCore() => HResults.S_FALSE;
}

/// <summary>Hands managed objects to native callers through source-generated COM wrappers (AOT-safe).</summary>
internal static class ComServer
{
    private static readonly StrategyBasedComWrappers Wrappers = new();

    public static int QueryInterface(object instance, Guid iid, out nint result)
    {
        var unknown = Wrappers.GetOrCreateComInterfaceForObject(instance, CreateComInterfaceFlags.None);
        try
        {
            return Marshal.QueryInterface(unknown, in iid, out result);
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }
}

/// <summary>Creates the provider for LogonUI.</summary>
[GeneratedComClass]
internal sealed unsafe partial class ClassFactory : IClassFactory
{
    public int CreateInstance(nint outer, Guid* iid, nint* result)
    {
        if (result == null)
            return HResults.E_POINTER;
        *result = 0;
        try
        {
            if (outer != 0)
                return HResults.CLASS_E_NOAGGREGATION;
            if (iid == null)
                return HResults.E_INVALIDARG;
            var hr = ComServer.QueryInterface(new WanderLockCredentialProvider(), *iid, out var pointer);
            *result = pointer;
            return hr;
        }
        catch
        {
            return HResults.E_FAIL;
        }
    }

    public int LockServer(int lockServer) => HResults.S_OK;
}
