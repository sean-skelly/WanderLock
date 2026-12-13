using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using BLEUnlockWin.CredentialProvider.Protocol;

namespace BLEUnlockWin.CredentialProvider;

/// <summary>
/// The plug-in's end of the unlock pipe. Created by LogonUI (running as SYSTEM) for the locked session:
/// <list type="bullet">
/// <item>the pipe's ACL lets in only SYSTEM and the locked user, and its owner is SYSTEM, which the tray
/// app checks before it sends the password;</item>
/// <item>it is the first instance of the name, so a pipe squatted by another process makes it fail rather
/// than share the name;</item>
/// <item>each caller is checked again (impersonated at identification level), one message is read, and a
/// one-byte <see cref="UnlockReply"/> is written.</item>
/// </list>
/// Runs on a background thread; nothing it does may throw to LogonUI.
/// </summary>
internal sealed class UnlockPipeServer : IDisposable
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    private readonly string _pipeName;
    private readonly SecurityIdentifier _allowedUser;
    private readonly SecurityIdentifier? _owner;
    private readonly SecurityIdentifier? _extraAccess;
    private readonly Func<char[], UnlockReply> _onUnlock;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    /// <param name="owner">The pipe's owner; SYSTEM in LogonUI. Null keeps the default (tests run as the user).</param>
    /// <param name="onUnlock">Called with a valid request's password; the buffer is cleared afterwards.</param>
    /// <param name="extraAccess">Tests only: a second SID let through the ACL, to exercise the caller check.</param>
    public UnlockPipeServer(string pipeName, SecurityIdentifier allowedUser, SecurityIdentifier? owner,
        Func<char[], UnlockReply> onUnlock, SecurityIdentifier? extraAccess = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(pipeName);
        _pipeName = pipeName;
        _allowedUser = allowedUser ?? throw new ArgumentNullException(nameof(allowedUser));
        _owner = owner;
        _onUnlock = onUnlock ?? throw new ArgumentNullException(nameof(onUnlock));
        _extraAccess = extraAccess;
    }

    public void Start() => _loop ??= Task.Run(() => RunAsync(_stop.Token));

    public void Dispose()
    {
        if (_stop.IsCancellationRequested)
            return;
        _stop.Cancel();
        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // The loop ends on cancellation; nothing to report.
        }
        _stop.Dispose();
    }

    private PipeSecurity CreateSecurity()
    {
        var security = new PipeSecurity();
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        security.AddAccessRule(new PipeAccessRule(system, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(_allowedUser, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        if (_extraAccess != null)
            security.AddAccessRule(new PipeAccessRule(_extraAccess, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        if (_owner != null)
            security.SetOwner(_owner);
        return security;
    }

    /// <summary>How many pipe instances the server has made: one, kept for its whole life (tests).</summary>
    internal int InstancesCreated { get; private set; }

    private async Task RunAsync(CancellationToken stop)
    {
        // One instance, made once with FirstPipeInstance and reused for every connection: re-creating it after
        // each request would leave a moment in which another program could take the name.
        NamedPipeServerStream pipe;
        try
        {
            pipe = NamedPipeServerStreamAcl.Create(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message,
                PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, UnlockProtocol.MaxMessageLength + 1, 1,
                CreateSecurity());
            InstancesCreated++;
        }
        catch (Exception)
        {
            return; // a squatted name (or no pipe at all) never unlocks
        }

        using (pipe)
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                    await ServeAsync(pipe, stop).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception) when (!stop.IsCancellationRequested)
                {
                    // A failed connection never unlocks; make the instance ready for the next one.
                    if (!TryDisconnect(pipe))
                        return; // unusable: stop rather than re-create it
                    await Task.Delay(TimeSpan.FromMilliseconds(200), stop).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Make the instance ready for the next client, whether this one hung up or not.</summary>
    private static bool TryDisconnect(NamedPipeServerStream pipe)
    {
        try
        {
            pipe.Disconnect();
            return true;
        }
        catch (InvalidOperationException)
        {
            return true; // never connected: nothing to undo
        }
        catch (IOException)
        {
            return false;
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        var buffer = new byte[UnlockProtocol.MaxMessageLength + 1];
        char[] password = [];
        try
        {
            var reply = UnlockReply.BadRequest;
            if (!IsAllowedCaller(pipe))
            {
                reply = UnlockReply.Refused;
            }
            else
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(ReadTimeout);
                var read = await pipe.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                if (pipe.IsMessageComplete
                    && UnlockProtocol.TryDecodeUnlock(buffer.AsSpan(0, read), out password) == UnlockDecodeResult.Ok)
                    reply = _onUnlock(password);
            }

            await pipe.WriteAsync(new[] { (byte)reply }, stop).ConfigureAwait(false);
            await pipe.FlushAsync(stop).ConfigureAwait(false);
            pipe.WaitForPipeDrain();
        }
        finally
        {
            Array.Clear(buffer);
            Array.Clear(password);
            TryDisconnect(pipe);
        }
    }

    /// <summary>The caller's user, read while impersonating it (the client allows identification).</summary>
    private bool IsAllowedCaller(NamedPipeServerStream pipe)
    {
        try
        {
            SecurityIdentifier? caller = null;
            pipe.RunAsClient(() =>
            {
                using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
                caller = identity.User;
            });
            return caller == _allowedUser;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
