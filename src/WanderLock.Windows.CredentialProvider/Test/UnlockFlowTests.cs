using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security.Principal;
using WanderLock.Windows.CredentialProvider.Interop;
using WanderLock.Windows.CredentialProvider.Protocol;

namespace WanderLock.Windows.CredentialProvider.Test;

/// <summary>
/// From the app's request to LogonUI's sign-in: the provider offers one credential with automatic sign-in,
/// the credential returns the packed unlock logon once, and everything else fails closed.
/// </summary>
public sealed unsafe partial class UnlockFlowTests
{
    private const string UserSid = "S-1-5-21-1-2-3-1001";
    private const uint Negotiate = 42;

    private TimeSpan _now = TimeSpan.FromSeconds(100);
    private SecurityIdentifier? _signedIn; // the user signed in to the lock screen's session, for a "logon"
    private string? _stored; // the locked user's password, as the vault has it
    private readonly Mock<ICredentialProviderEvents> _events = new();
    private readonly WanderLockCredentialProvider _provider;

    public UnlockFlowTests()
    {
        _events.Setup(e => e.CredentialsChanged(It.IsAny<nuint>())).Returns(HResults.S_OK);
        _provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", ReadStored, () => _signedIn, startServer: _ => null);
    }

    // The user and user array stay hand-written: their methods take raw pointers, which Moq can't set up.
    // [GeneratedComClass] lets them be handed to native code as COM objects, as LogonUI's own ones are.
    [GeneratedComClass]
    private sealed partial class FakeUser(string sid, string qualifiedName) : ICredentialProviderUser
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

    [GeneratedComClass]
    private sealed partial class FakeUsers(params ICredentialProviderUser[] users) : ICredentialProviderUserArray
    {
        public int SetProviderFilter(Guid* providerToFilterTo) => HResults.S_OK;
        public int GetAccountOptions(out int options) { options = 0; return HResults.S_OK; }
        public int GetCount(out uint count) { count = (uint)users.Length; return HResults.S_OK; }
        public int GetAt(uint index, out ICredentialProviderUser? user) { user = users[index]; return HResults.S_OK; }
    }

    private void LockScreen(params ICredentialProviderUser[] users) => LockScreen(_provider, users);

    private void LockScreen(WanderLockCredentialProvider provider, params ICredentialProviderUser[] users)
    {
        Assert.Equal(HResults.S_OK, provider.SetUsageScenario(CredentialProviderUsageScenario.UnlockWorkstation, 0));
        Assert.Equal(HResults.S_OK, provider.SetUserArray(new FakeUsers(users.Length == 0
            ? [new FakeUser(UserSid, @"MicrosoftAccount\alex@example.com")] : users)));
        Assert.Equal(HResults.S_OK, provider.Advise(_events.Object, 7));
    }

    private char[]? ReadStored(SecurityIdentifier user) => user.Value == UserSid ? _stored?.ToCharArray() : null;

    /// <summary>The app's request, with <paramref name="password"/> stored for the user.</summary>
    private UnlockReply Request(WanderLockCredentialProvider provider, string password)
    {
        _stored = password;
        return provider.RequestUnlock();
    }

    private ICredentialProviderCredential2 OfferedCredential()
    {
        Assert.Equal(HResults.S_OK, _provider.GetCredentialCount(out var count, out var defaultIndex, out var autoLogon));
        Assert.Equal(1u, count);
        Assert.Equal(0u, defaultIndex);
        Assert.Equal(1, autoLogon);
        Assert.Equal(HResults.S_OK, _provider.GetCredentialAt(0, out var credential));
        return Assert.IsType<ICredentialProviderCredential2>(credential, exactMatch: false);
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

        _events.Verify(e => e.CredentialsChanged(7), Times.Once());
        _events.VerifyNoOtherCalls();
    }

    [Fact]
    public void WithoutAStoredPassword_TheAppIsTold_AndNothingIsOffered()
    {
        LockScreen();

        Assert.Equal(UnlockReply.NoPassword, _provider.RequestUnlock());

        _events.VerifyNoOtherCalls();
        Assert.Equal(HResults.S_OK, _provider.GetCredentialCount(out var count, out _, out _));
        Assert.Equal(0u, count);
    }

    [Fact]
    public void APasswordThatCannotBeRead_CountsAsNone()
    {
        var provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", _ => throw new IOException("disk"),
            () => _signedIn, startServer: _ => null);
        LockScreen(provider);

        Assert.Equal(UnlockReply.NoPassword, provider.RequestUnlock());
    }

    [Fact]
    public void ThePassword_IsNotRead_WhileThereIsNothingToUnlock()
    {
        var reads = 0;
        var provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", _ =>
        {
            reads++;
            return null;
        }, () => _signedIn, startServer: _ => null);

        Assert.Equal(UnlockReply.NotLocked, provider.RequestUnlock());
        Assert.Equal(0, reads);
    }

    [Fact]
    public void TheLockScreenGoing_WhileThePasswordIsRead_LeavesNothingBehind()
    {
        char[] read = [.. "pw"];
        WanderLockCredentialProvider? provider = null;
        provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", _ =>
        {
            provider!.UnAdvise();
            return read;
        }, () => _signedIn, startServer: _ => null);
        LockScreen(provider);

        Assert.Equal(UnlockReply.NotLocked, provider.RequestUnlock());

        Assert.Null(provider.TakePassword());
        Assert.Equal(new char[2], read); // wiped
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
        Assert.Equal(KerbUnlockLogon.Pack(KerbLogonType.WorkstationUnlock, "MicrosoftAccount", "alex@example.com", "pw!"), bytes);
        var (Response, _, Bytes) = Serialize(credential);
        Assert.Equal(CredentialProviderGetSerializationResponse.NoCredentialFinished, Response);
        Assert.Empty(Bytes);
        Assert.Equal(HResults.S_OK, _provider.GetCredentialCount(out var count, out _, out _));
        Assert.Equal(0u, count);
    }

    [Fact]
    public void AFailedPackageLookup_OffersNoCredential_AndUsesUpThePassword()
    {
        // The lookup comes before the password is packed, so nothing packed is left behind in unmanaged memory.
        var provider = new WanderLockCredentialProvider(() => _now, () => throw new InvalidOperationException("LSA"), "THISPC", ReadStored, () => _signedIn,
            startServer: _ => null);
        LockScreen(provider);
        Request(provider, "pw");
        Assert.Equal(HResults.S_OK, provider.GetCredentialAt(0, out var credential));

        var (response, serialization, _) = Serialize(credential!);

        Assert.Equal(CredentialProviderGetSerializationResponse.NoCredentialFinished, response);
        Assert.Equal(0, serialization.Serialization);
        Assert.Null(provider.TakePassword());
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

        Assert.Equal(KerbUnlockLogon.Pack(KerbLogonType.WorkstationUnlock, "THISPC", "alex", "pw"), Serialize(OfferedCredential()).Bytes);
    }

    [Fact]
    public void ARequest_ExpiresIfLogonUIDoesNotTakeIt()
    {
        LockScreen();
        Request(_provider, "pw");

        _now += PendingPassword.Lifetime + TimeSpan.FromSeconds(1);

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
        _events.Verify(e => e.CredentialsChanged(7), Times.Exactly(2)); // offered, then withdrawn
    }

    [Fact]
    public void AfterAFailedSignIn_TheAppIsToldTheNumbers()
    {
        LockScreen();
        Request(_provider, "pw");
        OfferedCredential().ReportResult(unchecked((int)0xC000006E), unchecked((int)0xC0000071), out _, out _); // the password expired

        Assert.Equal(new UnlockResponse(UnlockReply.PasswordRejected, unchecked((int)0xC000006E), unchecked((int)0xC0000071)), _provider.AnswerRequest());
        _provider.UnAdvise();
        Assert.Equal(new UnlockResponse(UnlockReply.NotLocked), _provider.AnswerRequest());
    }

    [Fact]
    public void WithoutAFailedSignIn_TheAppIsToldNoNumbers()
    {
        _stored = "pw";
        LockScreen();

        Assert.Equal(new UnlockResponse(UnlockReply.Accepted), _provider.AnswerRequest());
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

        // LogonUI may unadvise and advise again on the same lock screen: still the same lock, still refused.
        _provider.UnAdvise();
        _provider.Advise(_events.Object, 7);
        Assert.Equal(UnlockReply.PasswordRejected, Request(_provider, "old password"));

        // The next lock screen creates a new provider, which starts afresh.
        var nextLock = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", ReadStored, () => _signedIn, startServer: _ => null);
        LockScreen(nextLock);
        Assert.Equal(UnlockReply.Accepted, Request(nextLock, "new password"));
    }

    [Fact]
    public void ASuccessfulSignIn_IsNotAFailure()
    {
        LockScreen();
        Request(_provider, "pw");
        var credential = OfferedCredential();
        Serialize(credential);

        Assert.Equal(HResults.S_OK, credential.ReportResult(0, 0, out _, out _)); // STATUS_SUCCESS

        Assert.Equal(UnlockReply.Accepted, Request(_provider, "pw"));
    }

    [Fact]
    public void ANewerRequest_ReplacesAPendingOne_AndTheOldTimerLeavesItAlone()
    {
        var expiries = new List<Action>();
        var stopped = 0;
        var provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", ReadStored, () => _signedIn, startServer: _ => null,
            schedule: (_, action) =>
            {
                expiries.Add(action);
                return new Disposable(() => stopped++);
            });
        LockScreen(provider);

        Request(provider, "first");
        _now += TimeSpan.FromSeconds(5);
        Request(provider, "second");
        Assert.Equal(1, stopped); // the first request's timer is stopped

        expiries[0](); // a timer that fires anyway, as a timer already running may

        Assert.Equal(HResults.S_OK, provider.GetCredentialCount(out var count, out _, out _));
        Assert.Equal(1u, count);
        Assert.Equal("second", new string(provider.TakePassword()));
    }

    [Fact]
    public void UnAdvise_WipesAPendingRequest()
    {
        LockScreen();
        Request(_provider, "pw");

        _provider.UnAdvise();
        _provider.Advise(_events.Object, 7);

        Assert.Equal(HResults.S_OK, _provider.GetCredentialCount(out var count, out _, out _));
        Assert.Equal(0u, count);
        Assert.Null(_provider.TakePassword());
    }

    [Fact]
    public void ARequestNobodyTakes_IsWipedByTheTimer()
    {
        var expiries = new List<Action>();
        var provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", ReadStored, () => _signedIn, startServer: _ => null,
            schedule: (delay, action) =>
            {
                Assert.Equal(PendingPassword.Lifetime, delay);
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
        _signedIn = new SecurityIdentifier(UserSid);
        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));

        Assert.Equal(HResults.E_NOTIMPL, _provider.SetUsageScenario(CredentialProviderUsageScenario.CredUI, 0));
        _provider.SetUserArray(new FakeUsers(new FakeUser(UserSid, "alex")));
        _provider.Advise(_events.Object, 1);
        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));

        LockScreen();
        _provider.UnAdvise();
        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));
    }

    // ----- A locked session that Windows reports as a "logon" (since Windows 10, with fast user switching on) -----

    /// <summary>What LogonUI does in CPUS_LOGON.</summary>
    /// <returns>Whether the provider takes part.</returns>
    private bool LogonScreen(WanderLockCredentialProvider provider, params ICredentialProviderUser[] users)
    {
        var hr = provider.SetUsageScenario(CredentialProviderUsageScenario.Logon, 0);
        provider.SetUserArray(new FakeUsers(users));
        provider.Advise(_events.Object, 7);
        return hr == HResults.S_OK;
    }

    [Fact]
    public void ALogon_ToASessionSomeoneIsSignedInTo_IsUnlocked_WithALogonMessage()
    {
        _signedIn = new SecurityIdentifier(UserSid);

        Assert.True(LogonScreen(_provider, new FakeUser(UserSid, @"MicrosoftAccount\alex@example.com")));
        Assert.Equal(UnlockReply.Accepted, Request(_provider, "pw"));

        Assert.Equal(KerbUnlockLogon.Pack(KerbLogonType.InteractiveLogon, "MicrosoftAccount", "alex@example.com", "pw"),
            Serialize(OfferedCredential()).Bytes);
    }

    [Fact]
    public void TheSignInAfterARestart_IsLeftAlone()
    {
        var started = 0;
        var provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", ReadStored, () => null, startServer: _ =>
        {
            started++;
            return null;
        });

        Assert.False(LogonScreen(provider, new FakeUser(UserSid, "alex")));

        Assert.Equal(UnlockReply.NotLocked, Request(provider, "pw"));
        Assert.Equal(0, started); // no pipe either
    }

    [Fact]
    public void ALogon_ListingAnotherUser_FailsClosed()
    {
        _signedIn = new SecurityIdentifier("S-1-5-21-1-2-3-1002");

        LogonScreen(_provider, new FakeUser(UserSid, "alex"));

        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeveralUsers_TheSignedInOneIsUnlocked(bool isLogon)
    {
        // A PC with several accounts: LogonUI may list them all, and only one of them locked this session.
        _signedIn = new SecurityIdentifier(UserSid);
        FakeUser[] users = [new("S-1-5-21-1-2-3-1000", "a"), new(UserSid, "alex"), new("S-1-5-21-1-2-3-1002", "b")];
        if (isLogon)
            LogonScreen(_provider, users);
        else
            LockScreen(users);

        Assert.Equal(UnlockReply.Accepted, Request(_provider, "pw"));

        var credential = OfferedCredential();
        Assert.Equal(HResults.S_OK, credential.GetUserSid(out var sid)); // the tile it belongs to
        Assert.Equal(UserSid, Marshal.PtrToStringUni(sid));
        Marshal.FreeCoTaskMem(sid);
        Assert.Equal(KerbUnlockLogon.Pack(isLogon ? KerbLogonType.InteractiveLogon : KerbLogonType.WorkstationUnlock,
            "THISPC", "alex", "pw"), Serialize(credential).Bytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeveralUsers_WithoutTheSignedInOne_FailClosed(bool isLogon)
    {
        _signedIn = new SecurityIdentifier("S-1-5-21-1-2-3-1009");
        FakeUser[] users = [new(UserSid, "alex"), new("S-1-5-21-1-2-3-1002", "b")];
        if (isLogon)
            LogonScreen(_provider, users);
        else
            LockScreen(users);

        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));
    }

    [Fact]
    public void AnUnlock_ListingAnotherUserThanTheSignedInOne_FailsClosed()
    {
        _signedIn = new SecurityIdentifier("S-1-5-21-1-2-3-1002");
        LockScreen(new FakeUser(UserSid, "alex"));

        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));
    }

    [Fact]
    public void AUserWhoCannotBeRead_DoesNotHideTheSignedInOne()
    {
        _signedIn = new SecurityIdentifier(UserSid);
        LogonScreen(_provider, new FakeUser("", ""), new FakeUser(UserSid, "alex"));

        Assert.Equal(UnlockReply.Accepted, Request(_provider, "pw"));
    }

    [Fact]
    public void AUserWhoCannotBeRead_StillCountsAsListed()
    {
        // Who is signed in isn't known here, and two users are listed: it could be either.
        LockScreen(new FakeUser("", ""), new FakeUser(UserSid, "alex"));

        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));
    }

    [Fact]
    public void ThePipe_OpensForTheSignedInUser_AmongSeveral()
    {
        var started = new List<string>();
        var provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", ReadStored, () => new SecurityIdentifier(UserSid),
            startServer: sid =>
            {
                started.Add(sid.Value);
                return null;
            });

        LogonScreen(provider, new FakeUser("S-1-5-21-1-2-3-1002", "b"), new FakeUser(UserSid, "alex"));

        Assert.Equal([UserSid], started);
    }

    [Fact]
    public void IfTheSignedInUserCannotBeFound_ALogonIsLeftAlone()
    {
        var provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", ReadStored,
            () => throw new InvalidOperationException("WTS"), startServer: _ => null);

        Assert.False(LogonScreen(provider, new FakeUser(UserSid, "alex")));

        Assert.Equal(UnlockReply.NotLocked, Request(provider, "pw"));
    }

    [Fact]
    public void AnUnlock_DoesNotDependOnFindingTheSignedInUser()
    {
        var provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", ReadStored,
            () => throw new InvalidOperationException("WTS"), startServer: _ => null);
        LockScreen(provider);

        Assert.Equal(UnlockReply.Accepted, Request(provider, "pw"));
    }

    [Fact]
    public void SeveralUsers_FailClosed_IfTheSignedInOneIsNotKnown()
    {
        LockScreen(new FakeUser(UserSid, "a"), new FakeUser("S-1-5-21-1-2-3-1002", "b"));

        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));
    }

    [Fact]
    public void TheServer_StartsForTheLockedUser_AndStopsOnUnadvise()
    {
        var started = new List<string>();
        var stopped = 0;
        var provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", ReadStored, () => _signedIn, startServer: sid =>
        {
            started.Add(sid.Value);
            return new Disposable(() => stopped++);
        });

        provider.SetUsageScenario(CredentialProviderUsageScenario.UnlockWorkstation, 0);
        provider.SetUserArray(new FakeUsers(new FakeUser(UserSid, "alex")));
        Assert.Empty(started); // not before Advise
        provider.Advise(_events.Object, 1);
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
        Assert.Equal("WanderLock", Marshal.PtrToStringUni(descriptor->Label));
        Marshal.FreeCoTaskMem(descriptor->Label);
        Marshal.FreeCoTaskMem((nint)descriptor);

        Assert.Equal(HResults.S_OK, credential.GetStringValue(0, out var label));
        Assert.Equal("WanderLock", Marshal.PtrToStringUni(label));
        Marshal.FreeCoTaskMem(label);
        Assert.Equal(HResults.S_OK, credential.GetFieldState(0, out var state, out _));
        Assert.Equal(CredentialProviderFieldState.DisplayInBoth, state);
        Assert.Equal(HResults.E_INVALIDARG, credential.GetStringValue(1, out _));
    }

    [Fact]
    public void TheTile_SignsInAsSoonAsItIsChosen_AndHasNothingElseToOffer()
    {
        LockScreen();
        Request(_provider, "pw");
        var credential = OfferedCredential();

        Assert.Equal(HResults.S_OK, credential.SetSelected(out var autoLogon));
        Assert.Equal(1, autoLogon); // no button to press: LogonUI asks for the serialization at once
        Assert.Equal(HResults.S_OK, credential.Advise(Mock.Of<ICredentialProviderCredentialEvents>()));
        Assert.Equal(HResults.S_OK, credential.UnAdvise());
        Assert.Equal(HResults.S_OK, credential.SetDeselected());

        // No bitmap, checkbox, submit button, combo box or command link: each is refused, with nothing handed out.
        Assert.Equal(HResults.E_NOTIMPL, credential.GetBitmapValue(0, out var bitmap));
        Assert.Equal(0, bitmap);
        Assert.Equal(HResults.E_NOTIMPL, credential.GetCheckboxValue(0, out var isChecked, out var checkboxLabel));
        Assert.Equal((0, 0), (isChecked, checkboxLabel));
        Assert.Equal(HResults.E_NOTIMPL, credential.GetSubmitButtonValue(0, out var adjacentTo));
        Assert.Equal(0u, adjacentTo);
        Assert.Equal(HResults.E_NOTIMPL, credential.GetComboBoxValueCount(0, out var items, out var selected));
        Assert.Equal((0u, 0u), (items, selected));
        Assert.Equal(HResults.E_NOTIMPL, credential.GetComboBoxValueAt(0, 0, out var item));
        Assert.Equal(0, item);
        Assert.Equal(HResults.E_NOTIMPL, credential.SetStringValue(0, 0));
        Assert.Equal(HResults.E_NOTIMPL, credential.SetCheckboxValue(0, 1));
        Assert.Equal(HResults.E_NOTIMPL, credential.SetComboBoxSelectedValue(0, 0));
        Assert.Equal(HResults.E_NOTIMPL, credential.CommandLinkClicked(0));
    }

    // ----- LogonUI's notification, and several threads at once -----

    [Theory]
    [InlineData(unchecked((int)0x8001010E))] // RPC_E_WRONG_THREAD
    [InlineData(HResults.E_FAIL)]
    public void IfLogonUICannotBeTold_TheRequestIsNotAccepted_AndNothingIsLeftWaiting(int failure)
    {
        // Otherwise the app hears "accepted" while the lock screen never asks for the credential.
        _events.Setup(e => e.CredentialsChanged(It.IsAny<nuint>())).Returns(failure);
        LockScreen();

        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));

        Assert.Equal(HResults.S_OK, _provider.GetCredentialCount(out var count, out _, out _));
        Assert.Equal(0u, count);
        Assert.Null(_provider.TakePassword());
    }

    [Fact]
    public void IfTellingLogonUIThrows_TheRequestIsNotAccepted()
    {
        _events.Setup(e => e.CredentialsChanged(It.IsAny<nuint>())).Throws(new COMException("gone", HResults.E_FAIL));
        LockScreen();

        Assert.Equal(UnlockReply.NotLocked, Request(_provider, "pw"));
        Assert.Null(_provider.TakePassword());
    }

    [Fact]
    public void LogonUI_MaySignIn_FromInsideTheNotification()
    {
        // LogonUI may enumerate and sign in before CredentialsChanged returns: no lock may be held across it.
        byte[]? signedInWith = null;
        _events.Setup(e => e.CredentialsChanged(It.IsAny<nuint>()))
            .Callback(() => signedInWith = Serialize(OfferedCredential()).Bytes)
            .Returns(HResults.S_OK);
        LockScreen();

        var reply = Deadline.Run(TimeSpan.FromSeconds(10), "a request signed in during its notification",
            () => Request(_provider, "pw"));

        Assert.Equal(UnlockReply.Accepted, reply);
        Assert.Equal(KerbUnlockLogon.Pack(KerbLogonType.WorkstationUnlock, "MicrosoftAccount", "alex@example.com", "pw"), signedInWith);
        Assert.Null(_provider.TakePassword()); // used once
    }

    [Fact]
    public void RequestsTimersSignInsAndUnadvise_AtOnce_NeverDeadlock_AndUseEachPasswordOnce()
    {
        // The pipe thread, the expiry timers and LogonUI's thread all reach the provider at once.
        var provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", ReadStored, () => _signedIn, startServer: _ => null,
            schedule: (_, action) => new Timer(_ => action(), null, TimeSpan.FromMilliseconds(Random.Shared.Next(0, 3)),
                Timeout.InfiniteTimeSpan));
        LockScreen(provider);
        const int rounds = 2000;
        var accepted = 0;
        var signIns = 0;
        var errors = new List<Exception>();

        void Loop(Action round) => Enumerable.Range(0, rounds).ToList().ForEach(_ =>
        {
            try
            {
                round();
            }
            catch (Exception ex)
            {
                lock (errors)
                    errors.Add(ex);
            }
        });

        Deadline.Run(TimeSpan.FromSeconds(30), "requests, timers, sign-ins and UnAdvise at once", () =>
        {
            var threads = new[]
            {
                new Thread(() => Loop(() => // the pipe thread
                {
                    if (Request(provider, "pw") == UnlockReply.Accepted)
                        Interlocked.Increment(ref accepted);
                })),
                new Thread(() => Loop(() => // LogonUI: enumerate and sign in
                {
                    provider.GetCredentialCount(out var count, out _, out _);
                    if (count == 0 || provider.GetCredentialAt(0, out var credential) != HResults.S_OK || credential is null)
                        return;
                    credential.GetSerialization(out var response, out var serialization, out _, out _);
                    if (response == CredentialProviderGetSerializationResponse.ReturnCredentialFinished)
                    {
                        Interlocked.Increment(ref signIns);
                        Marshal.FreeCoTaskMem(serialization.Serialization);
                    }
                })),
                new Thread(() => Loop(() => // LogonUI: the lock screen goes and comes back
                {
                    provider.UnAdvise();
                    provider.Advise(_events.Object, 7);
                })),
            };
            foreach (var thread in threads)
            {
                thread.IsBackground = true; // a hung one must not keep the test run alive
                thread.Start();
            }
            foreach (var thread in threads)
                thread.Join();
        });

        Assert.Empty(errors);
        Assert.InRange(signIns, 0, accepted);
    }

    // ----- Crashes and hangs: whatever goes wrong here, LogonUI must carry on -----

    /// <summary>Whether a call by LogonUI returns, on a thread of its own so that a hang fails the test only.</summary>
    private static bool Answers(Action call)
    {
        var thread = new Thread(() => call()) { IsBackground = true };
        thread.Start();
        return thread.Join(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void ASignedInUserLookupThatHangs_DoesNotHoldUpTheLockScreen()
    {
        // For a domain account the lookup may wait on the network; LogonUI calls on the thread that draws the lock screen.
        using var never = new ManualResetEventSlim();
        var provider = new WanderLockCredentialProvider(() => _now, () => Negotiate, "THISPC", ReadStored,
            () =>
            {
                never.Wait(TestContext.Current.CancellationToken);
                return new SecurityIdentifier(UserSid);
            }, startServer: _ => null)
        { AnswerLimit = TimeSpan.FromMilliseconds(50) };

        var result = HResults.S_OK;
        var answered = Answers(() => result = provider.SetUsageScenario(CredentialProviderUsageScenario.Logon, 0));
        never.Set();

        Assert.True(answered);
        Assert.Equal(HResults.E_NOTIMPL, result); // not known to be a locked session: left alone
    }

    [Fact]
    public void ASignInPackageLookupThatHangs_DoesNotHoldUpTheLockScreen()
    {
        using var never = new ManualResetEventSlim();
        var provider = new WanderLockCredentialProvider(() => _now,
            () =>
            {
                never.Wait(TestContext.Current.CancellationToken);
                return Negotiate;
            }, "THISPC", ReadStored, () => _signedIn, startServer: _ => null)
        { AnswerLimit = TimeSpan.FromMilliseconds(50) };
        LockScreen(provider);
        Assert.Equal(UnlockReply.Accepted, Request(provider, "pw"));
        Assert.Equal(HResults.S_OK, provider.GetCredentialAt(0, out var credential));

        var response = CredentialProviderGetSerializationResponse.ReturnCredentialFinished;
        var answered = Answers(() => credential!.GetSerialization(out response, out _, out _, out _));
        never.Set();

        Assert.True(answered);
        Assert.Equal(CredentialProviderGetSerializationResponse.NoCredentialFinished, response);
    }

    [Fact]
    public void AnUnexpectedException_ReachesLogonUIAsAnErrorCode()
    {
        // Methods without a try/catch of their own rely on the generated COM code to catch: an exception that got
        // through to native code would end LogonUI.
        var fail = false;
        var provider = new WanderLockCredentialProvider(() => fail ? throw new InvalidOperationException("broken") : _now,
            () => Negotiate, "THISPC", ReadStored, () => _signedIn, startServer: _ => null);
        LockScreen(provider);
        Assert.Equal(UnlockReply.Accepted, Request(provider, "pw"));
        var native = ComInterfaceMarshaller<ICredentialProvider>.ConvertToUnmanaged(provider);
        try
        {
            fail = true;

            // Called through the COM vtable, as LogonUI does: IUnknown's three methods, then ICredentialProvider's.
            var getCredentialCount = ((delegate* unmanaged<void*, uint*, uint*, int*, int>**)native)[0][9];
            uint count, defaultIndex;
            int autoLogon;
            Assert.True(getCredentialCount(native, &count, &defaultIndex, &autoLogon) < 0); // FAILED(hr)
        }
        finally
        {
            ComInterfaceMarshaller<ICredentialProvider>.Free(native);
        }
    }
}
