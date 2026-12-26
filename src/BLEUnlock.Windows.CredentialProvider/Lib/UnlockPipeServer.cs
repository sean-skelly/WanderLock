using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using BLEUnlock.Windows.CredentialProvider.Protocol;
using Microsoft.Win32.SafeHandles;

namespace BLEUnlock.Windows.CredentialProvider;

/// <summary>
/// The plug-in's end of the unlock pipe. Created by LogonUI (running as SYSTEM) for the locked session:
/// <list type="bullet">
/// <item>the pipe's ACL lets in only SYSTEM and the locked user, and its owner is SYSTEM, which the tray
/// app checks before it sends the password;</item>
/// <item>it is the first instance of the name, so a pipe squatted by another process makes it fail rather
/// than share the name;</item>
/// <item>each caller is checked again (impersonated at identification level), one message is read, a
/// one-byte <see cref="UnlockReply"/> is written, and the server waits for the client to hang up.</item>
/// </list>
/// Runs on a background thread. Nothing it does may throw to LogonUI or make LogonUI wait: each wait on a
/// client is bounded by the timeout (a client that stalls is dropped, and the next one served), and
/// <see cref="Dispose"/> returns at once.
/// </summary>
internal sealed partial class UnlockPipeServer : IDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

    /// <summary>The pause after a failed connection, so a failure that repeats can't become a busy loop.</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);

    private readonly TimeSpan _timeout;
    private readonly string _pipeName;
    private readonly SecurityIdentifier _allowedUser;
    private readonly SecurityIdentifier? _owner;
    private readonly SecurityIdentifier? _extraAccess;
    private readonly Func<char[], UnlockReply> _onUnlock;
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Held only to create the pipe and to stop, so a pipe never outlives <see cref="Dispose"/>.</summary>
    private readonly Lock _gate = new();
    private NamedPipeServerStream? _pipe;
    private Task? _loop;

    /// <param name="owner">The pipe's owner; SYSTEM in LogonUI. Null keeps the default (tests run as the user).</param>
    /// <param name="onUnlock">Called with a valid request's password; the buffer is cleared afterwards.</param>
    /// <param name="extraAccess">Tests only: a second SID let through the ACL, to exercise the caller check.</param>
    /// <param name="timeout">How long the server waits on a client at each step (its request; then taking the
    /// reply and hanging up); two seconds by default.</param>
    public UnlockPipeServer(string pipeName, SecurityIdentifier allowedUser, SecurityIdentifier? owner,
        Func<char[], UnlockReply> onUnlock, SecurityIdentifier? extraAccess = null, TimeSpan? timeout = null)
    {
        _timeout = timeout ?? DefaultTimeout;
        ArgumentException.ThrowIfNullOrEmpty(pipeName);
        _pipeName = pipeName;
        _allowedUser = allowedUser ?? throw new ArgumentNullException(nameof(allowedUser));
        _owner = owner;
        _onUnlock = onUnlock ?? throw new ArgumentNullException(nameof(onUnlock));
        _extraAccess = extraAccess;
    }

    public void Start() => _loop ??= Task.Run(() => RunAsync(_stop.Token));

    /// <summary>
    /// Stop serving, without waiting. LogonUI calls this (through UnAdvise) on its own thread, while the pipe
    /// thread may be inside a request, perhaps in a CredentialsChanged call that waits for that very thread.
    /// Closing the pipe frees its name at once and ends any read or write in progress; a request still being
    /// handled finds the pipe gone. Once this returns the pipe is closed, or will never be made. The token
    /// source isn't disposed, so the loop can't fail on it.
    /// </summary>
    public void Dispose()
    {
        NamedPipeServerStream? pipe;
        lock (_gate)
        {
            if (_stop.IsCancellationRequested)
                return;
            _stop.Cancel();
            pipe = _pipe;
            _pipe = null;
        }
        pipe?.Dispose();
    }

    private PipeSecurity CreateSecurity()
    {
        var security = new PipeSecurity();
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        security.AddAccessRule(new PipeAccessRule(system, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(_allowedUser, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        if (_extraAccess is not null)
            security.AddAccessRule(new PipeAccessRule(_extraAccess, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        if (_owner is not null)
            security.SetOwner(_owner);
        return security;
    }

    /// <summary>How many pipe instances the server has made: one, kept for its whole life (tests).</summary>
    internal int InstancesCreated { get; private set; }

    /// <summary>
    /// Runs once the pipe is open, before the server first waits for a client: the moment in which one can already
    /// connect (tests).
    /// </summary>
    internal Action BeforeFirstWait { get; init; } = () => { };

    private async Task RunAsync(CancellationToken stop)
    {
        // One instance, made once with FirstPipeInstance and reused for every connection: re-creating it after
        // each request would leave a moment in which another program could take the name.
        NamedPipeServerStream pipe;
        try
        {
            // Made and published together, unless stopped already: Dispose then either sees it or prevents it.
            lock (_gate)
            {
                if (stop.IsCancellationRequested)
                    return;
                pipe = NamedPipeServerStreamAcl.Create(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message,
                    PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, UnlockProtocol.MaxMessageLength + 1, 1,
                    CreateSecurity());
                _pipe = pipe;
            }
            InstancesCreated++;
        }
        catch (Exception)
        {
            return; // a squatted name (or no pipe at all) never unlocks
        }

        using (pipe)
        {
            BeforeFirstWait();
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                    await ServeAsync(pipe, stop).ConfigureAwait(false);
                }
                catch (Exception) when (stop.IsCancellationRequested)
                {
                    return; // stopping: the pipe is closed, or about to be
                }
                catch (Exception)
                {
                    // A client that failed, stalled or hung up never unlocks: make the instance ready for the next
                    // one. A timeout ends only that client; only Dispose ends the loop.
                    if (!TryDisconnect(pipe))
                        return; // unusable: stop rather than re-create it
                    try
                    {
                        await Task.Delay(RetryDelay, stop).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }
            }
        }
    }

    /// <summary>Make the instance ready for the next client, whether this one hung up or not.</summary>
    /// <returns>False if the pipe is broken, or closed by <see cref="Dispose"/>.</returns>
    private static bool TryDisconnect(NamedPipeServerStream pipe)
    {
        try
        {
            try
            {
                pipe.Disconnect();
            }
            catch (InvalidOperationException ex) when (ex is not ObjectDisposedException)
            {
                // .NET knows of no client. Windows may: one that connected and hung up before the server waited for it.
                // Until that connection is undone, every wait fails. If there is none, this fails, which is harmless.
                _ = DisconnectNamedPipe(pipe.SafePipeHandle);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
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
                using var request = CancellationTokenSource.CreateLinkedTokenSource(stop);
                request.CancelAfter(_timeout);
                var read = await pipe.ReadAsync(buffer, request.Token).ConfigureAwait(false);
                if (pipe.IsMessageComplete
                    && UnlockProtocol.TryDecodeUnlock(buffer.AsSpan(0, read), out password) == UnlockDecodeResult.Ok)
                    reply = _onUnlock(password);
            }

            // A timer of its own: the handler may have taken a while.
            using var answer = CancellationTokenSource.CreateLinkedTokenSource(stop);
            answer.CancelAfter(_timeout);
            await pipe.WriteAsync(new[] { (byte)reply }, answer.Token).ConfigureAwait(false);
            await pipe.FlushAsync(answer.Token).ConfigureAwait(false);
            // Disconnecting discards a reply the client hasn't read, so wait for the client to hang up, which it
            // does once it has the reply (a read of 0 bytes). WaitForPipeDrain can't be timed out or cancelled.
            await pipe.ReadAsync(buffer.AsMemory(0, 1), answer.Token).ConfigureAwait(false);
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

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DisconnectNamedPipe(SafePipeHandle pipe);
}
