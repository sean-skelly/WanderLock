using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security.Principal;
using BLEUnlock.Windows.CredentialProvider.Interop;
using BLEUnlock.Windows.CredentialProvider.Protocol;

namespace BLEUnlock.Windows.CredentialProvider;

/// <summary>
/// The provider LogonUI creates. It takes part only in unlocking a locked session, with exactly one user:
/// <list type="number">
/// <item>once advised, it opens the unlock pipe for that user (<see cref="UnlockPipeServer"/>);</item>
/// <item>an accepted request keeps the password for <see cref="RequestLifetime"/> and tells LogonUI that
/// the credentials changed (if LogonUI can't be told, the request is withdrawn and not accepted);</item>
/// <item>LogonUI then sees one credential with automatic sign-in (the "invisible" tile, shown only for that
/// moment), whose serialization is the packed unlock logon; the password is used once.</item>
/// </list>
/// Every method fails closed: nothing here may throw to LogonUI.
/// </summary>
[GeneratedComClass]
internal sealed unsafe partial class BleUnlockCredentialProvider : ICredentialProvider, ICredentialProviderSetUserArray
{
    /// <summary>How long an accepted request waits for LogonUI to take it.</summary>
    public static readonly TimeSpan RequestLifetime = TimeSpan.FromSeconds(15);

    /// <summary>The tile's only field: a label.</summary>
    internal const string Label = "BLE Unlock Win";

    /// <summary>CREDENTIAL_PROVIDER_NO_DEFAULT.</summary>
    private const uint NoDefault = uint.MaxValue;

    private readonly Lock _gate = new();
    private readonly Func<TimeSpan> _clock;
    private readonly Func<uint> _authenticationPackage;
    private readonly string _computerName;
    private readonly Func<SecurityIdentifier, IDisposable?> _startServer;
    private readonly Func<TimeSpan, Action, IDisposable?> _schedule;

    private ICredentialProviderEvents? _events;
    private nuint _adviseContext;
    private (string Sid, string Domain, string User)? _user;
    private IDisposable? _server;
    private char[]? _password;
    private TimeSpan _requestedAt;
    private IDisposable? _expiry;
    private bool _signInFailed;
    private BleUnlockCredential? _credential;

    /// <summary>For LogonUI (through the class factory).</summary>
    public BleUnlockCredentialProvider()
        : this(() => Stopwatch.GetElapsedTime(0), LsaAuthentication.NegotiatePackage, Environment.MachineName, startServer: null,
            schedule: (delay, action) => new Timer(_ => action(), null, delay, Timeout.InfiniteTimeSpan))
    {
        _startServer = StartServerFor;
    }

    /// <param name="startServer">Opens the unlock pipe for the user; null if it couldn't.</param>
    /// <param name="schedule">Runs an action once after a delay (a timer); wipes a request nobody took.</param>
    internal BleUnlockCredentialProvider(Func<TimeSpan> clock, Func<uint> authenticationPackage, string computerName,
        Func<SecurityIdentifier, IDisposable?>? startServer, Func<TimeSpan, Action, IDisposable?>? schedule = null)
    {
        _clock = clock;
        _authenticationPackage = authenticationPackage;
        _computerName = computerName;
        _startServer = startServer ?? (_ => null);
        _schedule = schedule ?? ((_, _) => null);
    }

    internal CredentialProviderUsageScenario Scenario { get; private set; }

    // ----- Requests from the tray app (pipe thread) -----

    /// <summary>The tray app asks to unlock. Takes ownership of <paramref name="password"/> (clears it when done).</summary>
    internal UnlockReply RequestUnlock(char[] password)
    {
        ICredentialProviderEvents? events;
        nuint context;
        char[] request;
        lock (_gate)
        {
            if (Scenario != CredentialProviderUsageScenario.UnlockWorkstation || _events is null || _user is null)
            {
                Array.Clear(password);
                return UnlockReply.NotLocked;
            }
            if (_signInFailed)
            {
                // One wrong password only: Windows locks accounts out after repeated failures.
                Array.Clear(password);
                return UnlockReply.PasswordRejected;
            }
            ClearPassword();
            _password = (char[])password.Clone();
            Array.Clear(password);
            _requestedAt = _clock();
            request = _password;
            _expiry = _schedule(RequestLifetime, () => Expire(request));
            events = _events;
            context = _adviseContext;
        }

        // Called without the lock: LogonUI may enumerate and sign in before this call returns.
        if (TellLogonUI(events, context))
            return UnlockReply.Accepted;

        // LogonUI wasn't told, so it won't ask for the credential: withdraw this request (unless LogonUI took it
        // anyway, or a newer one replaced it) and tell the app it wasn't accepted.
        lock (_gate)
        {
            if (ReferenceEquals(_password, request))
                ClearPassword();
        }
        return UnlockReply.NotLocked;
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
    internal char[]? TakePassword()
    {
        lock (_gate)
        {
            if (!HasPendingRequest())
                return null;
            var password = _password;
            _password = null;
            StopExpiry();
            return password;
        }
    }

    internal (string Sid, string Domain, string User)? User
    {
        get
        {
            lock (_gate)
                return _user;
        }
    }

    internal uint AuthenticationPackage() => _authenticationPackage();

    /// <summary>The sign-in failed: drop the credential so the tile goes away, and refuse further requests
    /// for the rest of this lock (the tray app then asks the user to set the password again).</summary>
    internal void SignInFailed()
    {
        ICredentialProviderEvents? events;
        nuint context;
        lock (_gate)
        {
            _signInFailed = true;
            ClearPassword();
            _credential = null;
            events = _events;
            context = _adviseContext;
        }
        events?.CredentialsChanged(context);
    }

    private bool HasPendingRequest()
    {
        if (_password is null)
            return false;
        if (_clock() - _requestedAt <= RequestLifetime)
            return true;
        ClearPassword();
        return false;
    }

    private void ClearPassword()
    {
        if (_password is not null)
            Array.Clear(_password);
        _password = null;
        StopExpiry();
    }

    private void StopExpiry()
    {
        _expiry?.Dispose();
        _expiry = null;
    }

    /// <summary>The timer for <paramref name="request"/> ran out: wipe it now rather than whenever LogonUI next asks.</summary>
    private void Expire(char[] request)
    {
        ICredentialProviderEvents? events;
        nuint context;
        lock (_gate)
        {
            if (!ReferenceEquals(_password, request))
                return; // taken, replaced or cleared already
            ClearPassword();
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
        if (_server is not null || _events is null || _user is not { } user
            || Scenario != CredentialProviderUsageScenario.UnlockWorkstation)
            return;
        _server = _startServer(new SecurityIdentifier(user.Sid));
    }

    /// <summary>The real pipe server, for LogonUI: owned by SYSTEM, named for this session.</summary>
    internal IDisposable? StartServerFor(SecurityIdentifier user)
    {
        var server = new UnlockPipeServer(UnlockProtocol.PipeName(Process.GetCurrentProcess().SessionId), user,
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), RequestUnlock);
        server.Start();
        return server;
    }

    // ----- ICredentialProvider -----

    public int SetUsageScenario(CredentialProviderUsageScenario scenario, uint flags)
    {
        // Only the lock screen of a signed-in user; E_NOTIMPL leaves every other scenario to other providers.
        lock (_gate)
            Scenario = scenario;
        return scenario == CredentialProviderUsageScenario.UnlockWorkstation ? HResults.S_OK : HResults.E_NOTIMPL;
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
            ClearPassword();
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
        lock (_gate)
        {
            if (HasPendingRequest())
            {
                count = 1;
                defaultIndex = 0;
                autoLogonWithDefault = 1; // sign in at once, without the user touching the tile
                return HResults.S_OK;
            }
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
            if (index == 0 && HasPendingRequest() && _user is not null)
            {
                credential = _credential ??= new BleUnlockCredential(this);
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
            var user = OnlyUser(users);
            lock (_gate)
            {
                _user = user;
                StartServerIfReady();
            }
            return HResults.S_OK;
        }
        catch
        {
            return HResults.S_OK; // no user: the provider simply never unlocks
        }
    }

    /// <summary>The locked session's user, if the array holds exactly one; otherwise none (fail closed).</summary>
    private (string Sid, string Domain, string User)? OnlyUser(ICredentialProviderUserArray users)
    {
        if (users.GetCount(out var count) != HResults.S_OK || count != 1
            || users.GetAt(0, out var user) != HResults.S_OK || user is null)
            return null;

        var sid = TakeString(user.GetSid(out var sidPointer), sidPointer);
        var key = PropertyKey.QualifiedUserName;
        var qualified = TakeString(user.GetStringValue(&key, out var namePointer), namePointer);
        if (string.IsNullOrEmpty(sid) || string.IsNullOrEmpty(qualified))
            return null;

        var (domain, name) = KerbUnlockLogon.SplitQualifiedName(qualified, _computerName);
        return (sid, domain, name);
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
