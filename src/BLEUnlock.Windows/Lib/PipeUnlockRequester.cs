using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using BLEUnlock.Windows.CredentialProvider.Protocol;

namespace BLEUnlock.Windows;

/// <summary>
/// Asks the sign-in plug-in to unlock, over the pipe it opens on this session's lock screen
/// (<see cref="UnlockProtocol"/>). The password is sent only if the pipe's owner is SYSTEM: a pipe created
/// by any other process of the user can't have that owner, so it never receives the password.
/// </summary>
/// <param name="isInstalled">Whether the plug-in is installed (<see cref="UnlockSupportInstaller.IsInstalled"/>).</param>
/// <param name="expectedOwner">The pipe's required owner; SYSTEM unless a test says otherwise.</param>
/// <param name="pipeName">The pipe; this session's by default.</param>
/// <param name="timeout">The limit for connecting, and again for the reply; one second each by default.</param>
/// <param name="needsUpdate">Whether the installed plug-in differs from the one the app carries
/// (<see cref="UnlockSupportInstaller.IsOutdated"/>); never, unless given.</param>
public sealed class PipeUnlockRequester(Func<bool> isInstalled, SecurityIdentifier? expectedOwner = null, string? pipeName = null,
    TimeSpan? timeout = null, Func<bool>? needsUpdate = null) : IUnlockRequester
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(1);

    private readonly Func<bool> _isInstalled = isInstalled ?? throw new ArgumentNullException(nameof(isInstalled));
    private readonly TimeSpan _timeout = timeout ?? DefaultTimeout;
    private readonly Func<bool> _needsUpdate = needsUpdate ?? (() => false);

    public SecurityIdentifier ExpectedOwner { get; } = expectedOwner ?? new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

    public string PipeName { get; } = pipeName ?? UnlockProtocol.PipeName(Process.GetCurrentProcess().SessionId);

    public bool IsAvailable => _isInstalled();

    public bool NeedsUpdate => _needsUpdate();

    public UnlockRequestResult RequestUnlock(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length > UnlockProtocol.MaxPasswordLength)
            return UnlockRequestResult.NotSent;

        byte[]? message = null;
        try
        {
            // Identification only: the plug-in may check who is calling, but can't act as the user. Asynchronous,
            // so the reply can be waited for with a time limit: this runs on the app's UI thread.
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous,
                TokenImpersonationLevel.Identification);
            pipe.Connect((int)_timeout.TotalMilliseconds);
            pipe.ReadMode = PipeTransmissionMode.Message;

            var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
            if (!ExpectedOwner.Equals(owner))
                return UnlockRequestResult.NotSent;

            message = UnlockProtocol.EncodeUnlock(password);
            var reply = new byte[1];
            using var limit = new CancellationTokenSource(_timeout);
            // Waiting here is safe: pipe I/O completes on the thread pool, never needing the UI thread.
            if (ExchangeAsync(pipe, message, reply, limit.Token).GetAwaiter().GetResult() != 1)
                return UnlockRequestResult.NotSent;
#pragma warning disable IDE0055 // aligned by hand
            return (UnlockReply)reply[0] switch
            {
                UnlockReply.Accepted         => UnlockRequestResult.Sent,
                UnlockReply.PasswordRejected => UnlockRequestResult.PasswordRejected,
                _                            => UnlockRequestResult.NotSent,
            };
#pragma warning restore IDE0055
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException
            or InvalidOperationException or OperationCanceledException)
        {
            return UnlockRequestResult.NotSent; // a plug-in that doesn't reply in time hasn't accepted
        }
        finally
        {
            if (message is not null)
                Array.Clear(message);
        }
    }

    /// <summary>Send the request and read the one-byte reply; the number of bytes read.</summary>
    private static async Task<int> ExchangeAsync(NamedPipeClientStream pipe, byte[] message, byte[] reply,
        CancellationToken token)
    {
        await pipe.WriteAsync(message, token).ConfigureAwait(false);
        await pipe.FlushAsync(token).ConfigureAwait(false);
        return await pipe.ReadAsync(reply, token).ConfigureAwait(false);
    }
}
