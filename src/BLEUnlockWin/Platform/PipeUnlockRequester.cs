using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using BLEUnlockWin.CredentialProvider.Protocol;
using BLEUnlockWin.Model.Proximity;

namespace BLEUnlockWin.Platform;

/// <summary>
/// Asks the sign-in plug-in to unlock, over the pipe it opens on this session's lock screen
/// (<see cref="UnlockProtocol"/>). The password is sent only if the pipe's owner is SYSTEM: a pipe created
/// by any other process of the user can't have that owner, so it never receives the password.
/// </summary>
public sealed class PipeUnlockRequester : IUnlockRequester
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(1);

    private readonly Func<bool> _isInstalled;
    private readonly TimeSpan _timeout;

    /// <param name="isInstalled">Whether the plug-in is installed (<see cref="UnlockSupportInstaller.IsInstalled"/>).</param>
    /// <param name="expectedOwner">The pipe's required owner; SYSTEM unless a test says otherwise.</param>
    /// <param name="pipeName">The pipe; this session's by default.</param>
    public PipeUnlockRequester(Func<bool> isInstalled, SecurityIdentifier? expectedOwner = null, string? pipeName = null,
        TimeSpan? timeout = null)
    {
        _isInstalled = isInstalled ?? throw new ArgumentNullException(nameof(isInstalled));
        ExpectedOwner = expectedOwner ?? new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        PipeName = pipeName ?? UnlockProtocol.PipeName(Process.GetCurrentProcess().SessionId);
        _timeout = timeout ?? DefaultTimeout;
    }

    public SecurityIdentifier ExpectedOwner { get; }

    public string PipeName { get; }

    public bool IsAvailable => _isInstalled();

    public UnlockRequestResult RequestUnlock(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length > UnlockProtocol.MaxPasswordLength)
            return UnlockRequestResult.NotSent;

        byte[]? message = null;
        try
        {
            // Identification only: the plug-in may check who is calling, but can't act as the user.
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.None,
                TokenImpersonationLevel.Identification);
            pipe.Connect((int)_timeout.TotalMilliseconds);
            pipe.ReadMode = PipeTransmissionMode.Message;

            var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
            if (!ExpectedOwner.Equals(owner))
                return UnlockRequestResult.NotSent;

            message = UnlockProtocol.EncodeUnlock(password);
            pipe.Write(message);
            pipe.Flush();

            var reply = new byte[1];
            if (pipe.Read(reply) != 1)
                return UnlockRequestResult.NotSent;
            return (UnlockReply)reply[0] switch
            {
                UnlockReply.Accepted => UnlockRequestResult.Sent,
                UnlockReply.PasswordRejected => UnlockRequestResult.PasswordRejected,
                _ => UnlockRequestResult.NotSent,
            };
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException
            or InvalidOperationException)
        {
            return UnlockRequestResult.NotSent;
        }
        finally
        {
            if (message != null)
                Array.Clear(message);
        }
    }
}
