using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security.Principal;
using WanderLock.Windows.CredentialProvider.Interop;
using WanderLock.Windows.CredentialProvider.Protocol;

namespace WanderLock.Windows.CredentialProvider;

/// <summary>
/// The provider LogonUI creates. It takes part only in unlocking a locked session, for the user signed in to it. Windows
/// reports that as an unlock or, since Windows 10, as a logon; a logon counts only while someone is signed in to the
/// session, so the sign-in after a restart is left alone.
/// <list type="number">
/// <item>once advised, it opens the unlock pipe for that user (<see cref="UnlockPipeServer"/>);</item>
/// <item>an accepted request reads the user's stored password (<see cref="PasswordVault"/>), keeps it for a moment
/// (<see cref="PendingPassword"/>) and tells LogonUI that the credentials changed (if LogonUI can't be told, the request is withdrawn and not accepted);</item>
/// <item>LogonUI then sees one credential with automatic sign-in (the "invisible" tile, shown only for that
/// moment), whose serialization is the packed unlock logon; the password is used once.</item>
/// </list>
/// Every method fails closed: nothing here may throw to LogonUI.
/// </summary>
[GeneratedComClass]
internal sealed unsafe partial class WanderLockCredentialProvider : ICredentialProvider, ICredentialProviderSetUserArray
{
    /// <summary>The tile's only field: a label.</summary>
    internal const string Label = "WanderLock";

    /// <summary>CREDENTIAL_PROVIDER_NO_DEFAULT.</summary>
    private const uint NoDefault = uint.MaxValue;

    private readonly Lock _gate = new();
    private readonly Func<uint> _authenticationPackage;
    private readonly string _computerName;
    private readonly Func<SecurityIdentifier, char[]?> _readPassword;
    private readonly Func<SecurityIdentifier?> _findSignedInUser;
    private readonly Func<SecurityIdentifier, IDisposable?> _startServer;
    private readonly PendingPassword _pending;

    private ICredentialProviderEvents? _events;
    private nuint _adviseContext;
    private IReadOnlyList<LockedUser?> _listed = []; // the lock screen's users; null for one that couldn't be read
    private SecurityIdentifier? _signedIn; // the session's user; null if nobody is signed in, or it couldn't be found out
    private IDisposable? _server;
    private bool _signInFailed;
    private (int Status, int SubStatus) _signInError; // the numbers Windows gave for it, for the app's log
    private WanderLockCredential? _credential;

    /// <summary>For LogonUI (through the class factory).</summary>
    public WanderLockCredentialProvider()
        : this(() => Stopwatch.GetElapsedTime(0), LsaAuthentication.NegotiatePackage, Environment.MachineName,
            PasswordVault.ForThisComputer().Read, SignedInUser.OfThisSession, startServer: null, schedule: (delay, action) => new Timer(_ => action(), null, delay, Timeout.InfiniteTimeSpan))
    {
        _startServer = StartServerFor;
    }

    /// <param name="readPassword">The user's stored password, or null if there is none.</param>
    /// <param name="signedInUser">The user signed in to this session, or null for nobody.</param>
    /// <param name="startServer">Opens the unlock pipe for the user; null if it couldn't.</param>
    /// <param name="schedule">Runs an action once after a delay (a timer); wipes a request nobody took.</param>
    internal WanderLockCredentialProvider(Func<TimeSpan> clock, Func<uint> authenticationPackage, string computerName,
        Func<SecurityIdentifier, char[]?> readPassword, Func<SecurityIdentifier?> signedInUser,
        Func<SecurityIdentifier, IDisposable?>? startServer,
        Func<TimeSpan, Action, IDisposable?>? schedule = null)
    {
        _authenticationPackage = authenticationPackage;
        _computerName = computerName;
        _readPassword = readPassword;
        _findSignedInUser = signedInUser;
        _startServer = startServer ?? (_ => null);
        _pending = new PendingPassword(clock, schedule ?? ((_, _) => null), OnRequestExpired);
    }

    /// <summary>How long LogonUI's thread waits for Windows to answer a lookup; without an answer, nothing is unlocked.</summary>
    internal TimeSpan AnswerLimit { get; init; } = TimeSpan.FromSeconds(2);

    internal CredentialProviderUsageScenario Scenario { get; private set; }

    /// <summary>The logon message to pack: the one that goes with what Windows reports.</summary>
    internal KerbLogonType LogonType => Scenario == CredentialProviderUsageScenario.UnlockWorkstation
        ? KerbLogonType.WorkstationUnlock
        : KerbLogonType.InteractiveLogon;

    /// <summary>The user to unlock for, or null while there is nothing to unlock. Call with the lock held.</summary>
    private LockedUser? UserToUnlock => Scenario switch
    {
        // Only the user who is signed in: anyone else listed would be signing in, not unlocking.
        CredentialProviderUsageScenario.UnlockWorkstation or CredentialProviderUsageScenario.Logon when _signedIn is not null =>
            _listed.FirstOrDefault(user => user?.Sid == _signedIn.Value),
        // An unlock is always the signed-in user's, so the only one listed is that user.
        CredentialProviderUsageScenario.UnlockWorkstation when _listed.Count == 1 => _listed[0],
        _ => null,
    };

    // ----- Requests from the tray app (pipe thread) -----

    /// <summary>The tray app asks to unlock: what became of it, and the error if a sign-in failed during this lock.</summary>
    internal UnlockResponse AnswerRequest()
    {
        var reply = RequestUnlock();
        if (reply != UnlockReply.PasswordRejected)
            return reply;
        lock (_gate)
            return new UnlockResponse(reply, _signInError.Status, _signInError.SubStatus);
    }

    /// <summary>The tray app asks to unlock.</summary>
    internal UnlockReply RequestUnlock()
    {
        SecurityIdentifier user;
        lock (_gate)
        {
            if (WhyNotNow() is { } refusal)
                return refusal;
            user = new SecurityIdentifier(UserToUnlock!.Sid);
        }

        var password = ReadPassword(user); // a file, so without the lock
        if (password is null)
            return UnlockReply.NoPassword;

        ICredentialProviderEvents events;
        nuint context;
        int request;
        lock (_gate)
        {
            // Again: the lock screen may have gone, or a sign-in failed, meanwhile.
            if ((WhyNotNow() ?? (UserToUnlock!.Sid == user.Value ? null : UnlockReply.NotLocked)) is { } refusal)
            {
                Array.Clear(password);
                return refusal;
            }
            request = _pending.Hold(password);
            events = _events!;
            context = _adviseContext;
        }

        // Called without the lock: LogonUI may enumerate and sign in before this call returns.
        if (TellLogonUI(events, context))
            return UnlockReply.Accepted;

        // LogonUI wasn't told, so it won't ask for the credential: withdraw this request (unless LogonUI took it
        // anyway, or a newer one replaced it) and tell the app it wasn't accepted.
        _pending.Withdraw(request);
        return UnlockReply.NotLocked;
    }

    /// <summary>Why a request can't be taken now, or null if it can. Call with the lock held.</summary>
    private UnlockReply? WhyNotNow()
    {
        if (_events is null || UserToUnlock is null)
            return UnlockReply.NotLocked;
        // One wrong password only: Windows locks accounts out after repeated failures.
        return _signInFailed ? UnlockReply.PasswordRejected : null;
    }

    private char[]? ReadPassword(SecurityIdentifier user)
    {
        try
        {
            return _readPassword(user);
        }
        catch (Exception)
        {
            return null; // fail closed
        }
    }

    private static bool TellLogonUI(ICredentialProviderEvents events, nuint context)
    {
        try
        {
            return events.CredentialsChanged(context) >= 0; // SUCCEEDED(hr)
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Hand the pending password to the credential, once; null if there is none or it expired.</summary>
    internal char[]? TakePassword() => _pending.Take();

    internal LockedUser? User
    {
        get
        {
            lock (_gate)
                return UserToUnlock;
        }
    }

    internal uint AuthenticationPackage() => TimeLimit.Ask(_authenticationPackage, AnswerLimit);

    /// <summary>The sign-in failed: drop the credential so the tile goes away, and refuse further requests
    /// for the rest of this lock (the tray app then asks the user to set the password again).</summary>
    /// <param name="status">The NTSTATUS that Windows gave; the app logs it.</param>
    /// <param name="subStatus">Its details.</param>
    internal void SignInFailed(int status, int subStatus)
    {
        ICredentialProviderEvents? events;
        nuint context;
        lock (_gate)
        {
            _signInFailed = true;
            _signInError = (status, subStatus);
            _pending.Clear();
            _credential = null;
            events = _events;
            context = _adviseContext;
        }
        events?.CredentialsChanged(context);
    }

    /// <summary>LogonUI never took the password, now wiped: tell it that the credential is gone (timer thread).</summary>
    private void OnRequestExpired()
    {
        ICredentialProviderEvents? events;
        nuint context;
        lock (_gate)
        {
            events = _events;
            context = _adviseContext;
        }
        try
        {
            events?.CredentialsChanged(context);
        }
        catch (Exception)
        {
            // fail closed: a timer thread must not crash LogonUI
        }
    }

    private void StartServerIfReady()
    {
        if (_server is not null || _events is null || UserToUnlock is not { } user)
            return;
        _server = _startServer(new SecurityIdentifier(user.Sid));
    }

    /// <summary>The real pipe server, for LogonUI: owned by SYSTEM, named for this session.</summary>
    internal IDisposable? StartServerFor(SecurityIdentifier user)
    {
        var server = new UnlockPipeServer(UnlockProtocol.PipeName(Process.GetCurrentProcess().SessionId), user,
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), AnswerRequest);
        server.Start();
        return server;
    }

    // ----- ICredentialProvider -----

    public int SetUsageScenario(CredentialProviderUsageScenario scenario, uint flags)
    {
        // Only the lock screen of a signed-in user; E_NOTIMPL leaves everything else to other providers.
        var signedIn = scenario is CredentialProviderUsageScenario.UnlockWorkstation or CredentialProviderUsageScenario.Logon
            ? FindSignedInUser()
            : null;
        lock (_gate)
        {
            Scenario = scenario;
            _signedIn = signedIn;
        }
        return scenario == CredentialProviderUsageScenario.UnlockWorkstation || signedIn is not null
            ? HResults.S_OK
            : HResults.E_NOTIMPL;
    }

    private SecurityIdentifier? FindSignedInUser()
    {
        try
        {
            return TimeLimit.Ask(_findSignedInUser, AnswerLimit);
        }
        catch
        {
            return null; // fail closed: without knowing whose session it is, a logon may be a sign-in
        }
    }

    public int SetSerialization(CredentialProviderCredentialSerialization* serialization) => HResults.E_NOTIMPL;

    public int Advise(ICredentialProviderEvents events, nuint adviseContext)
    {
        try
        {
            lock (_gate)
            {
                _events = events;
                _adviseContext = adviseContext;
                StartServerIfReady();
            }
            return HResults.S_OK;
        }
        catch
        {
            return HResults.E_FAIL;
        }
    }

    public int UnAdvise()
    {
        IDisposable? server;
        lock (_gate)
        {
            _events = null;
            _adviseContext = 0;
            _pending.Clear();
            _credential = null;
            server = _server;
            _server = null;
        }
        try
        {
            server?.Dispose();
        }
        catch
        {
            // Stopping the pipe must not fail LogonUI.
        }
        return HResults.S_OK;
    }

    public int GetFieldDescriptorCount(out uint count)
    {
        count = 1;
        return HResults.S_OK;
    }

    public int GetFieldDescriptorAt(uint index, CredentialProviderFieldDescriptor** descriptor)
    {
        if (index != 0)
        {
            if (descriptor != null)
                *descriptor = null;
            return HResults.E_INVALIDARG;
        }
        if (descriptor == null)
            return HResults.E_POINTER;

        *descriptor = null;
        var memory = (CredentialProviderFieldDescriptor*)Marshal.AllocCoTaskMem(sizeof(CredentialProviderFieldDescriptor));
        *memory = new CredentialProviderFieldDescriptor
        {
            FieldId = 0,
            Type = CredentialProviderFieldType.LargeText,
            Label = Marshal.StringToCoTaskMemUni(Label),
        };
        *descriptor = memory;
        return HResults.S_OK;
    }

    public int GetCredentialCount(out uint count, out uint defaultIndex, out int autoLogonWithDefault)
    {
        if (_pending.IsWaiting())
        {
            count = 1;
            defaultIndex = 0;
            autoLogonWithDefault = 1; // sign in at once, without the user touching the tile
            return HResults.S_OK;
        }
        count = 0;
        defaultIndex = NoDefault;
        autoLogonWithDefault = 0;
        return HResults.S_OK;
    }

    public int GetCredentialAt(uint index, out ICredentialProviderCredential? credential)
    {
        lock (_gate)
        {
            if (index == 0 && _pending.IsWaiting() && UserToUnlock is not null)
            {
                credential = _credential ??= new WanderLockCredential(this);
                return HResults.S_OK;
            }
        }
        credential = null;
        return HResults.E_INVALIDARG;
    }

    // ----- ICredentialProviderSetUserArray -----

    public int SetUserArray(ICredentialProviderUserArray users)
    {
        try
        {
            var listed = ReadUsers(users);
            lock (_gate)
            {
                _listed = listed;
                StartServerIfReady();
            }
            return HResults.S_OK;
        }
        catch
        {
            return HResults.S_OK; // no user: the provider simply never unlocks
        }
    }

    /// <summary>Everyone the lock screen lists, with null for a user who can't be read: one still counts as listed.</summary>
    private LockedUser?[] ReadUsers(ICredentialProviderUserArray users)
    {
        if (users.GetCount(out var count) != HResults.S_OK)
            return [];
        var listed = new LockedUser?[count];
        for (var i = 0u; i < count; i++)
            listed[i] = ReadUser(users, i);
        return listed;
    }

    private LockedUser? ReadUser(ICredentialProviderUserArray users, uint index)
    {
        if (users.GetAt(index, out var user) != HResults.S_OK || user is null)
            return null;

        var sid = TakeString(user.GetSid(out var sidPointer), sidPointer);
        var key = PropertyKey.QualifiedUserName;
        var qualified = TakeString(user.GetStringValue(&key, out var namePointer), namePointer);
        return string.IsNullOrEmpty(sid) || string.IsNullOrEmpty(qualified)
            ? null
            : LockedUser.FromQualifiedName(sid, qualified, _computerName);
    }

    private static string? TakeString(int hr, nint pointer)
    {
        try
        {
            return hr == HResults.S_OK && pointer != 0 ? Marshal.PtrToStringUni(pointer) : null;
        }
        finally
        {
            if (pointer != 0)
                Marshal.FreeCoTaskMem(pointer);
        }
    }
}
