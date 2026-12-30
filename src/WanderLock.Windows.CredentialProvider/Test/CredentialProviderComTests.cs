using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using WanderLock.Windows.CredentialProvider.Interop;

namespace WanderLock.Windows.CredentialProvider.Test;

/// <summary>
/// The plug-in seen through COM, as LogonUI sees it: DllGetClassObject → IClassFactory → ICredentialProvider.
/// Until it is asked to unlock it offers no credential, so it changes nothing on the lock screen.
/// </summary>
public unsafe class CredentialProviderComTests
{
    private static readonly Guid IidClassFactory = typeof(IClassFactory).GUID;
    private static readonly Guid IidCredentialProvider = typeof(ICredentialProvider).GUID;

    internal static ICredentialProvider CreateThroughCom(delegate* unmanaged<Guid*, Guid*, nint*, int> getClassObject)
    {
        var clsid = Exports.ProviderClsid;
        var iidFactory = IidClassFactory;
        nint factoryPointer;
        Assert.Equal(HResults.S_OK, getClassObject(&clsid, &iidFactory, &factoryPointer));
        var factory = ComInterfaceMarshaller<IClassFactory>.ConvertToManaged((void*)factoryPointer)!;
        Marshal.Release(factoryPointer);

        var iidProvider = IidCredentialProvider;
        nint providerPointer;
        Assert.Equal(HResults.S_OK, factory.CreateInstance(0, &iidProvider, &providerPointer));
        var provider = ComInterfaceMarshaller<ICredentialProvider>.ConvertToManaged((void*)providerPointer)!;
        Marshal.Release(providerPointer);
        return provider;
    }

    internal static void AssertOffersNothingYet(ICredentialProvider provider)
    {
        // A "logon" to a session someone is signed in to, as the tests' is, is a locked PC.
        Assert.Equal(HResults.S_OK, provider.SetUsageScenario(CredentialProviderUsageScenario.Logon, 0));
        Assert.Equal(HResults.E_NOTIMPL, provider.SetUsageScenario(CredentialProviderUsageScenario.CredUI, 0));
        Assert.Equal(HResults.S_OK, provider.SetUsageScenario(CredentialProviderUsageScenario.UnlockWorkstation, 0));

        Assert.Equal(HResults.S_OK, provider.GetCredentialCount(out var count, out var defaultIndex, out var autoLogon));
        Assert.Equal(0u, count);
        Assert.Equal(uint.MaxValue, defaultIndex); // CREDENTIAL_PROVIDER_NO_DEFAULT
        Assert.Equal(0, autoLogon);
        Assert.Equal(HResults.E_INVALIDARG, provider.GetCredentialAt(0, out var credential));
        Assert.Null(credential);
    }

    [Fact]
    public void ThroughCom_OnlyALockedSession_AndNoCredentialYet()
    {
        var provider = CreateThroughCom(&Exports.DllGetClassObject);

        AssertOffersNothingYet(provider);
    }

    [Fact]
    public void DllGetClassObject_RejectsOtherClasses()
    {
        var clsid = Guid.NewGuid();
        var iid = IidClassFactory;
        nint pointer = 1;

        Assert.Equal(HResults.CLASS_E_CLASSNOTAVAILABLE, Exports.DllGetClassObjectCore(&clsid, &iid, &pointer));
        Assert.Equal(0, pointer);
        Assert.Equal(HResults.E_POINTER, Exports.DllGetClassObjectCore(&clsid, &iid, null));
    }

    [Fact]
    public void DllCanUnloadNow_IsNever()
    {
        // A Native AOT library can't be unloaded.
        Assert.Equal(HResults.S_FALSE, Exports.DllCanUnloadNowCore());
        Assert.Equal(HResults.S_FALSE, ((delegate* unmanaged<int>)&Exports.DllCanUnloadNow)()); // the export LogonUI calls
    }

    [Fact]
    public void ClassFactory_LockServer_Succeeds()
    {
        // Nothing to count: the library is never unloaded (DllCanUnloadNow).
        var clsid = Exports.ProviderClsid;
        var iid = IidClassFactory;
        nint pointer;
        Assert.Equal(HResults.S_OK, Exports.DllGetClassObjectCore(&clsid, &iid, &pointer));
        var factory = ComInterfaceMarshaller<IClassFactory>.ConvertToManaged((void*)pointer)!;
        Marshal.Release(pointer);

        Assert.Equal(HResults.S_OK, factory.LockServer(1));
        Assert.Equal(HResults.S_OK, factory.LockServer(0));
    }

    [Fact]
    public void ClassFactory_RefusesAggregation()
    {
        var factory = new ClassFactory();
        var iid = IidCredentialProvider;
        nint pointer = 1;

        Assert.Equal(HResults.CLASS_E_NOAGGREGATION, factory.CreateInstance(42, &iid, &pointer));
        Assert.Equal(0, pointer);
    }

    [Fact]
    public void Provider_HasOneField_AndRejectsBadArguments()
    {
        var provider = new WanderLockCredentialProvider();

        Assert.Equal(HResults.S_OK, provider.GetFieldDescriptorCount(out var count));
        Assert.Equal(1u, count);
        Assert.Equal(HResults.E_INVALIDARG, provider.GetFieldDescriptorAt(1, null));
        Assert.Equal(HResults.E_POINTER, provider.GetFieldDescriptorAt(0, null));
        Assert.Equal(HResults.E_NOTIMPL, provider.SetSerialization(null));
        Assert.Equal(HResults.S_OK, provider.UnAdvise());
    }
}
