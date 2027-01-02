using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using WanderLock.Windows.CredentialProvider.Protocol;

namespace WanderLock.Windows;

/// <summary>
/// Asks the sign-in plug-in to unlock, over the pipe it opens on this session's lock screen
/// (<see cref="UnlockProtocol"/>). It asks only if the pipe's owner is SYSTEM: a pipe created by any
/// other process of the user can't have that owner, so it can't pretend to be the plug-in. The password isn't sent; the
/// plug-in has it.
/// </summary>
/// <param name="expectedOwner">The pipe's required owner; SYSTEM unless a test says otherwise.</param>
/// <param name="pipeName">The pipe; this session's by default.</param>
/// <param name="timeout">The limit for connecting, and again for the reply; one second each by default.</param>
public sealed class PipeUnlockRequester(SecurityIdentifier? expectedOwner = null, string? pipeName = null,
    TimeSpan? timeout = null) : IUnlockRequester
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(1);

    private readonly TimeSpan _timeout = timeout ?? DefaultTimeout;

    public SecurityIdentifier ExpectedOwner { get; } = expectedOwner ?? new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

    public string PipeName { get; } = pipeName ?? UnlockProtocol.PipeName(Process.GetCurrentProcess().SessionId);

    public UnlockAnswer RequestUnlock()
    {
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
                return new UnlockAnswer(UnlockRequestResult.NotTrusted);

            var reply = new byte[UnlockProtocol.ReplyLength];
            using var limit = new CancellationTokenSource(_timeout);
            // Waiting here is safe: pipe I/O completes on the thread pool, never needing the UI thread.
            var length = ExchangeAsync(pipe, UnlockProtocol.EncodeUnlock(), reply, limit.Token).GetAwaiter().GetResult();
            if (length == 0)
                return new UnlockAnswer(UnlockRequestResult.NoAnswer);
#pragma warning disable IDE0055 // aligned by hand
            var response = UnlockProtocol.DecodeReply(reply.AsSpan(0, length));
            var result = response.Reply switch
            {
                UnlockReply.Accepted         => UnlockRequestResult.Sent,
                UnlockReply.PasswordRejected => UnlockRequestResult.PasswordRejected,
                UnlockReply.NotLocked        => UnlockRequestResult.NotLocked,
                UnlockReply.Refused          => UnlockRequestResult.Refused,
                UnlockReply.NoPassword       => UnlockRequestResult.NoPassword,
                _                            => UnlockRequestResult.Failed,
            };
#pragma warning restore IDE0055
            return new UnlockAnswer(result, result switch
            {
                UnlockRequestResult.Failed => $"it answered {reply[0]}",
                UnlockRequestResult.PasswordRejected => SignInError.Describe(response.Status, response.SubStatus),
                _ => "",
            });
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException
            or InvalidOperationException or OperationCanceledException)
        {
            return ex switch
            {
                TimeoutException => new UnlockAnswer(UnlockRequestResult.NotListening), // only connecting throws it
                OperationCanceledException => new UnlockAnswer(UnlockRequestResult.NoAnswer), // not in time, so it hasn't accepted
                UnauthorizedAccessException => new UnlockAnswer(UnlockRequestResult.AccessDenied),
                _ => new UnlockAnswer(UnlockRequestResult.Failed, Describe(ex)),
            };
        }
    }

    /// <summary>The kind of error, for the log: its message could hold private details.</summary>
    public static string Describe(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return FormattableString.Invariant($"{error.GetType().Name} 0x{error.HResult:X8}");
    }

    /// <summary>Send the request and read the reply; the number of bytes read.</summary>
    private static async Task<int> ExchangeAsync(NamedPipeClientStream pipe, byte[] message, byte[] reply,
        CancellationToken token)
    {
        await pipe.WriteAsync(message, token).ConfigureAwait(false);
        await pipe.FlushAsync(token).ConfigureAwait(false);
        return await pipe.ReadAsync(reply, token).ConfigureAwait(false);
    }
}
