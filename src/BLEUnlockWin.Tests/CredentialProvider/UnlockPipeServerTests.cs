using System.IO.Pipes;
using System.Security.Principal;
using BLEUnlockWin.CredentialProvider;
using BLEUnlockWin.CredentialProvider.Protocol;
using Xunit;

namespace BLEUnlockWin.Tests.CredentialProvider;

/// <summary>
/// The plug-in's end of the pipe, with real pipes in this process: it answers only the locked session's
/// user, reads one message, and replies with one byte.
/// </summary>
public sealed class UnlockPipeServerTests : IDisposable
{
    private static readonly SecurityIdentifier CurrentUser = WindowsIdentity.GetCurrent().User!;
    private readonly string _pipeName = "BLEUnlockWin.Tests." + Guid.NewGuid().ToString("N");
    private readonly List<string> _passwords = new();
    private UnlockReply _reply = UnlockReply.Accepted;
    private UnlockPipeServer? _server;

    private UnlockPipeServer Start(SecurityIdentifier allowedUser, SecurityIdentifier? extraAccess = null)
    {
        _server = new UnlockPipeServer(_pipeName, allowedUser, owner: null, password =>
        {
            lock (_passwords)
                _passwords.Add(new string(password));
            return _reply;
        }, extraAccess);
        _server.Start();
        return _server;
    }

    public void Dispose() => _server?.Dispose();

    internal static byte? Send(string pipeName, byte[] message, int timeoutMs = 2000)
    {
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.None,
            TokenImpersonationLevel.Identification);
        client.Connect(timeoutMs);
        client.ReadMode = PipeTransmissionMode.Message;
        client.Write(message);
        client.Flush();
        var reply = new byte[1];
        return client.Read(reply) == 1 ? reply[0] : null;
    }

    [Fact]
    public void TheLockedUser_IsAccepted_AndThePasswordPassedOn()
    {
        Start(CurrentUser);

        var reply = Send(_pipeName, UnlockProtocol.EncodeUnlock("secret"));

        Assert.Equal((byte)UnlockReply.Accepted, reply);
        Assert.Equal(["secret"], _passwords);
    }

    [Fact]
    public void TheProvidersAnswer_IsReplied()
    {
        _reply = UnlockReply.NotLocked;
        Start(CurrentUser);

        Assert.Equal((byte)UnlockReply.NotLocked, Send(_pipeName, UnlockProtocol.EncodeUnlock("secret")));
    }

    [Fact]
    public void AnotherUser_IsRefused_BeforeThePasswordIsUsed()
    {
        // The pipe's ACL normally keeps other users out entirely; this checks the second line of defence.
        Start(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), extraAccess: CurrentUser);

        var reply = Send(_pipeName, UnlockProtocol.EncodeUnlock("secret"));

        Assert.Equal((byte)UnlockReply.Refused, reply);
        Assert.Empty(_passwords);
    }

    [Fact]
    public void AMalformedMessage_IsABadRequest()
    {
        Start(CurrentUser);

        Assert.Equal((byte)UnlockReply.BadRequest, Send(_pipeName, "hello"u8.ToArray()));
        Assert.Empty(_passwords);
    }

    [Fact]
    public void SeveralRequests_InTurn()
    {
        Start(CurrentUser);

        Send(_pipeName, UnlockProtocol.EncodeUnlock("one"));
        Send(_pipeName, UnlockProtocol.EncodeUnlock("two"));

        Assert.Equal(["one", "two"], _passwords);
    }

    [Fact]
    public void ThePipe_StaysOpenBetweenRequests_SoItsNameIsNeverFree()
    {
        // Re-creating the pipe after each request would leave a moment for another program to take the name.
        var server = Start(CurrentUser);

        Send(_pipeName, UnlockProtocol.EncodeUnlock("one"));
        Send(_pipeName, UnlockProtocol.EncodeUnlock("two"));
        Send(_pipeName, [1, 2, 3]);

        Assert.Equal(1, server.InstancesCreated);
        Assert.ThrowsAny<Exception>(() => new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1).Dispose());
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        Start(CurrentUser).Dispose();

        Assert.Throws<TimeoutException>(() => Send(_pipeName, UnlockProtocol.EncodeUnlock("secret"), timeoutMs: 300));
    }
}
