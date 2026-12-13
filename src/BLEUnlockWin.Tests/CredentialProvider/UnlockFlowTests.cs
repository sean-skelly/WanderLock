using System.Runtime.InteropServices;
using BLEUnlockWin.CredentialProvider;
using BLEUnlockWin.CredentialProvider.Interop;
using BLEUnlockWin.CredentialProvider.Protocol;
using Xunit;

namespace BLEUnlockWin.Tests.CredentialProvider;

/// <summary>
/// From the app's request to LogonUI's sign-in: the provider offers one credential with automatic sign-in,
/// the credential returns the packed unlock logon once, and everything else fails closed.
/// </summary>
public sealed unsafe class UnlockFlowTests
{
    private const string UserSid = "S-1-5-21-1-2-3-1001";
    private const uint Negotiate = 42;

    private TimeSpan _now = TimeSpan.FromSeconds(100);
    private readonly FakeEvents _events = new();
    private readonly BleUnlockCredentialProvider _provider;

    public UnlockFlowTests()
    {
        _provider = new BleUnlockCredentialProvider(() => _now, () => Negotiate, "THISPC", startServer: _ => null);
    }

    private sealed class FakeEvents : ICredentialProviderEvents
    {
        public readonly List<nuint> Changes = new();
        public int CredentialsChanged(nuint adviseContext) { Changes.Add(adviseContext); return HResults.S_OK; }
    }

    private sealed class FakeUser(string sid, string qualifiedName) : ICredentialProviderUser
    {
        public int GetSid(out nint value) { value = Marshal.StringToCoTaskMemUni(sid); return HResults.S_OK; }
        public int GetProviderID(out Guid providerId) { providerId = Guid.Empty; return HResults.S_OK; }
        public int GetStringValue(PropertyKey* key, out nint value)
        {
            var asked = *key;
            var wanted = PropertyKey.QualifiedUserName;
            value = asked.FormatId == wanted.FormatId && asked.PropertyId == wanted.PropertyId
                ? Marshal.StringToCoTaskMemUni(qualifiedName) : 0;
            return value == 0 ? HResults.E_INVALIDARG : HResults.S_OK;
        }
        public int GetValue(PropertyKey* key, nint propVariant) => HResults.E_NOTIMPL;
    }

    private sealed class FakeUsers(params ICredentialProviderUser[] users) : ICredentialProviderUserArray
    {
        public int SetProviderFilter(Guid* providerToFilterTo) => HResults.S_OK;
        public int GetAccountOptions(out int options) { options = 0; return HResults.S_OK; }
        public int GetCount(out uint count) { count = (uint)users.Length; return HResults.S_OK; }
        public int GetAt(uint index, out ICredentialProviderUser? user) { user = users[index]; return HResults.S_OK; }
    }

    private void LockScreen(params ICredentialProviderUser[] users) => LockScreen(_provider, users);

    private void LockScreen(BleUnlockCredentialProvider provider, params ICredentialProviderUser[] users)
    {
        Assert.Equal(HResults.S_OK, provider.SetUsageScenario(CredentialProviderUsageScenario.UnlockWorkstation, 0));
        Assert.Equal(HResults.S_OK, provider.SetUserArray(new FakeUsers(users.Length == 0
            ? [new FakeUser(UserSid, @"MicrosoftAccount\alex@example.com")] : users)));
        Assert.Equal(HResults.S_OK, provider.Advise(_events, 7));
    }

    private static UnlockReply Request(BleUnlockCredentialProvider provider, string password) =>
        provider.RequestUnlock(password.ToCharArray());

    private ICredentialProviderCredential2 OfferedCredential()
    {
        Assert.Equal(HResults.S_OK, _provider.GetCredentialCount(out var count, out var defaultIndex, out var autoLogon));
        Assert.Equal(1u, count);
        Assert.Equal(0u, defaultIndex);
        Assert.Equal(1, autoLogon);
        Assert.Equal(HResults.S_OK, _provider.GetCredentialAt(0, out var credential));
        return Assert.IsAssignableFrom<ICredentialProviderCredential2>(credential);
    }

    private static (CredentialProviderGetSerializationResponse Response, CredentialProviderCredentialSerialization Serialization, byte[] Bytes)
        Serialize(ICredentialProviderCredential credential)
    {
        Assert.Equal(HResults.S_OK, credential.GetSerialization(out var response, out var serialization, out var status, out _));
        Assert.Equal(0, status);
        var bytes = new byte[serialization.SerializationSize];
        if (serialization.Serialization != 0)
        {
            Marshal.Copy(serialization.Serialization, bytes, 0, bytes.Length);
            Marshal.FreeCoTaskMem(serialization.Serialization);
        }
        return (response, serialization, bytes);
    }

    [Fact]
    public void Request_OnTheLockScreen_IsAccepted_AndLogonUIIsTold()
    {
        LockScreen();

        Assert.Equal(UnlockReply.Accepted, Request(_provider, "pw"));

        Assert.Equal([(nuint)7], _events.Changes);
    }

    [Fact]
    public void TheCredential_SignsTheUserIn_Once()
    {
        LockScreen();
        Request(_provider, "pw!");
        var credential = OfferedCredential();

        var (response, serialization, bytes) = Serialize(credential);

        Assert.Equal(CredentialProviderGetSerializationResponse.ReturnCredentialFinished, response);
        Assert.Equal(Negotiate, serialization.AuthenticationPackage);
        Assert.Equal(Exports.ProviderClsid, serialization.CredentialProvider);
        Assert.Equal(KerbUnlockLogon.Pack("MicrosoftAccount", "alex@example.com", "pw!"), bytes);

        var again = Serialize(credential);
        Assert.Equal(CredentialProviderGetSerializationResponse.NoCredentialFinished, again.Response);
        Assert.Empty(again.Bytes);
        Assert.Equal(HResults.S_OK, _provider.GetCredentialCount(out var count, out _, out _));
        Assert.Equal(0u, count);
    }

    [Fact]
    public void TheCredential_BelongsToTheLockedUser()
    {
        LockScreen();
        Request(_provider, "pw");

        Assert.Equal(HResults.S_OK, OfferedCredential().GetUserSid(out var sid));
        Assert.Equal(UserSid, Marshal.PtrToStringUni(sid));
        Marshal.FreeCoTaskMem(sid);
    }

    [Fact]
    public void ALocalAccount_UsesTheComputerName()
    {
        LockScreen(new FakeUser(UserSid, "alex"));
        Request(_provider, "pw");

        Assert.Equal(KerbUnlockLogon.Pack("THISPC", "alex", "pw"), Serialize(OfferedCredential()).Bytes);
    }

    [Fact]
    public void ARequest_ExpiresIfLogonUIDoesNotTakeIt()
    {
        LockScreen();
        Request(_provider, "pw");

        _now += BleUnlockCredentialProvider.RequestLifetime + TimeSpan.FromSeconds(1);

        Assert.Equal(HResults.S_OK, _provider.GetCredentialCount(out var count, out _, out _));
        Assert.Equal(0u, count);
    }

    [Fact]
    public void AFailedSignIn_DropsTheCredential()
    {
        LockScreen();
        Request(_provider, "wrong");
        var credential = OfferedCredential();
        Serialize(credential);

        Assert.Equal(HResults.S_OK, credential.ReportResult(unchecked((int)0xC000006D), 0, out var text, out _)); // STATUS_LOGON_FAILURE
        Assert.Equal(0, text);

        Assert.Equal(HResults.S_OK, _provider.GetCredentialCount(out var count, out _, out _));
        Assert.Equal(0u, count);
        Assert.Equal(2, _events.Changes.Count); // offered, then withdrawn
    }

    [Fact]
    public void AfterAFailedSignIn_FurtherRequestsAreRefused_UntilTheNextLock()
    {
        // One wrong password only: Windows locks local accounts out after 10 by default.
        LockScreen();
        Request(_provider, "old password");
        OfferedCredential().ReportResult(unchecked((int)0xC000006D), 0, out _, out _);

        Assert.Equal(UnlockReply.PasswordRejected, Request(_provider, "old password"));
        Assert.Equal(HResults.S_OK, _provider.GetCredentialCount(out var count, out _, out _));
        Assert.Equal(0u, count);
    }

    [Fact]
    public void ARequestNobodyTakes_IsWipedByTheTimer()
    {
        var expiries = new List<Action>();
        var provider = new BleUnlockCredentialProvider(() => _now, () => Negotiate, "THISPC", startServer: _ => null,
            schedule: (delay, action) =>
            {
                Assert.Equal(BleUnlockCredentialProvider.RequestLifetime, delay);
                expiries.Add(action);
                return new NoOpDisposable();
            });
        LockScreen(provider);
        Request(provider, "pw");

        Assert.Single(expiries)();

        Assert.Equal(HResults.S_OK, provider.GetCredentialCount(out var count, out _, out _));
        Assert.Equal(0u, count);
        Assert.Null(provider.TakePassword());
    }

    private sealed class NoOpDisposable : IDisposable
    {
        public void Dispose() { }
    }

    [Fact]
    public void NotAdvised_OrAnotherScenario_IsNotLocked()
    {
        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));

        _provider.SetUsageScenario(CredentialProviderUsageScenario.Logon, 0);
        _provider.SetUserArray(new FakeUsers(new FakeUser(UserSid, "alex")));
        _provider.Advise(_events, 1);
        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));

        LockScreen();
        _provider.UnAdvise();
        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));
    }

    [Fact]
    public void SeveralUsers_FailClosed()
    {
        LockScreen(new FakeUser(UserSid, "a"), new FakeUser("S-1-5-21-1-2-3-1002", "b"));

        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));
    }

    [Fact]
    public void TheServer_StartsForTheLockedUser_AndStopsOnUnadvise()
    {
        var started = new List<string>();
        var stopped = 0;
        var provider = new BleUnlockCredentialProvider(() => _now, () => Negotiate, "THISPC", startServer: sid =>
        {
            started.Add(sid.Value);
            return new Disposable(() => stopped++);
        });

        provider.SetUsageScenario(CredentialProviderUsageScenario.UnlockWorkstation, 0);
        provider.SetUserArray(new FakeUsers(new FakeUser(UserSid, "alex")));
        Assert.Empty(started); // not before Advise
        provider.Advise(_events, 1);
        Assert.Equal([UserSid], started);

        provider.UnAdvise();
        Assert.Equal(1, stopped);
    }

    private sealed class Disposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    [Fact]
    public void TheTile_HasOneLabel()
    {
        LockScreen();
        Request(_provider, "pw");
        var credential = OfferedCredential();

        Assert.Equal(HResults.S_OK, _provider.GetFieldDescriptorCount(out var count));
        Assert.Equal(1u, count);
        CredentialProviderFieldDescriptor* descriptor;
        Assert.Equal(HResults.S_OK, _provider.GetFieldDescriptorAt(0, &descriptor));
        Assert.Equal(CredentialProviderFieldType.LargeText, descriptor->Type);
        Assert.Equal("BLE Unlock Win", Marshal.PtrToStringUni(descriptor->Label));
        Marshal.FreeCoTaskMem(descriptor->Label);
        Marshal.FreeCoTaskMem((nint)descriptor);

        Assert.Equal(HResults.S_OK, credential.GetStringValue(0, out var label));
        Assert.Equal("BLE Unlock Win", Marshal.PtrToStringUni(label));
        Marshal.FreeCoTaskMem(label);
        Assert.Equal(HResults.S_OK, credential.GetFieldState(0, out var state, out _));
        Assert.Equal(CredentialProviderFieldState.DisplayInBoth, state);
        Assert.Equal(HResults.E_INVALIDARG, credential.GetStringValue(1, out _));
    }
}
