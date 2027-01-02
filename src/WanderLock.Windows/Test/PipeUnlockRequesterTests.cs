using System.IO.Pipes;
using System.Security.Principal;
using WanderLock.Windows.CredentialProvider;
using WanderLock.Windows.CredentialProvider.Protocol;

namespace WanderLock.Windows.Test;

/// <summary>
/// The app's end of the unlock pipe, against the plug-in's real server in this process. It
/// asks only a pipe with the expected owner (SYSTEM in the app), so another program that takes the name
/// can't pretend to be the plug-in.
/// </summary>
public sealed class PipeUnlockRequesterTests : IDisposable
{
    private static readonly SecurityIdentifier CurrentUser = WindowsIdentity.GetCurrent().User!;
    // The default owner of objects this process creates (the user, or Administrators when elevated).
    private static readonly SecurityIdentifier DefaultOwner = WindowsIdentity.GetCurrent().Owner!;
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);

    private readonly string _pipeName = "WanderLock.Tests." + Guid.NewGuid().ToString("N");
    private int _received;
    private UnlockResponse _reply = UnlockReply.Accepted;
    private UnlockPipeServer? _server;

    private void StartServer()
    {
        _server = new UnlockPipeServer(_pipeName, CurrentUser, owner: null, () =>
        {
            Interlocked.Increment(ref _received);
            return _reply;
        });
        _server.Start();
    }

    public void Dispose() => _server?.Dispose();

    /// <summary>For requests that should work: generous, as a busy test run can slow a pipe that works.</summary>
    private static readonly TimeSpan Patient = TimeSpan.FromSeconds(5);

    /// <summary>For requests that must fail: short, so waiting for a missing or silent pipe stays quick.</summary>
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(500);

    private PipeUnlockRequester Requester(SecurityIdentifier expectedOwner, TimeSpan? timeout = null) =>
        new(expectedOwner, _pipeName, timeout ?? Patient);

    [Fact]
    public void Asks_APipeWithTheExpectedOwner()
    {
        StartServer();

        Assert.Equal(UnlockRequestResult.Sent, Requester(DefaultOwner).RequestUnlock().Result);

        Assert.Equal(1, _received);
    }

    [Fact]
    public void NeverAsks_APipeOwnedBySomeoneElse()
    {
        StartServer(); // owned by this user, not SYSTEM

        Assert.Equal(UnlockRequestResult.NotTrusted, Requester(LocalSystem).RequestUnlock().Result);

        Assert.Equal(0, _received);
    }

    [Theory]
    [InlineData((byte)UnlockReply.NotLocked, UnlockRequestResult.NotLocked)]
    [InlineData((byte)UnlockReply.Refused, UnlockRequestResult.Refused)]
    [InlineData((byte)UnlockReply.NoPassword, UnlockRequestResult.NoPassword)]
    [InlineData((byte)UnlockReply.BadRequest, UnlockRequestResult.Failed)]
    public void ARefusal_IsReportedWithItsReason(byte reply, UnlockRequestResult expected)
    {
        _reply = (UnlockReply)reply;
        StartServer();

        Assert.Equal(expected, Requester(DefaultOwner).RequestUnlock().Result);
    }

    [Fact]
    public void ARejectedPassword_IsReported() // as a plug-in before 1.1 says it
    {
        _reply = UnlockReply.PasswordRejected;
        StartServer();

        Assert.Equal(new UnlockAnswer(UnlockRequestResult.PasswordRejected), Requester(DefaultOwner).RequestUnlock());
    }

    [Fact]
    public void AFailedSignIn_IsReportedWithItsReason()
    {
        _reply = new UnlockResponse(UnlockReply.PasswordRejected, unchecked((int)0xC0000234));
        StartServer();

        Assert.Equal(new UnlockAnswer(UnlockRequestResult.PasswordRejected, "the account is locked (0xC0000234)"), Requester(DefaultOwner).RequestUnlock());
    }

    [Fact]
    public void AnAnswerThatTheAppDoesNotKnow_IsNamed()
    {
        _reply = (UnlockReply)42;
        StartServer();

        Assert.Equal(new UnlockAnswer(UnlockRequestResult.Failed, "it answered 42"), Requester(DefaultOwner).RequestUnlock());
    }

    [Fact]
    public void ABrokenConnection_IsNamed_ByItsKindOnly()
    {
        var cancel = TestContext.Current.CancellationToken;
        using var breaking = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous);
        _ = Task.Run(async () =>
        {
            await breaking.WaitForConnectionAsync(cancel);
            var request = new byte[UnlockProtocol.MessageLength + 1];
            _ = await breaking.ReadAsync(request, cancel);
            breaking.Disconnect();
        }, cancel);

        var answer = Requester(DefaultOwner).RequestUnlock();

        // Windows reports it as an error, or as the end of the data.
        if (answer.Result == UnlockRequestResult.Failed)
            Assert.Matches("^[A-Za-z]+Exception 0x[0-9A-F]{8}$", answer.Problem);
        else
            Assert.Equal(new UnlockAnswer(UnlockRequestResult.NoAnswer), answer);
    }

    [Fact]
    public void AnError_IsDescribed_WithoutItsMessage() =>
        Assert.Equal("IOException 0x8007006D", PipeUnlockRequester.Describe(new IOException("private", unchecked((int)0x8007006D))));

    [Fact]
    public void NoPipe_IsNotUnlocked_WithoutWaitingLong()
    {
        var started = DateTime.UtcNow;

        Assert.Equal(UnlockRequestResult.NotListening, Requester(DefaultOwner, timeout: Short).RequestUnlock().Result);

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void APipeThatNeverReplies_IsNotUnlocked_WithoutWaitingLong()
    {
        // The request runs on the app's UI thread: a plug-in stuck before replying must not freeze the tray app.
        var cancel = TestContext.Current.CancellationToken;
        using var silent = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message,
            PipeOptions.Asynchronous);
        _ = Task.Run(async () =>
        {
            await silent.WaitForConnectionAsync(cancel);
            var request = new byte[UnlockProtocol.MessageLength + 1];
            _ = await silent.ReadAsync(request, cancel); // takes the request, never answers
        }, cancel);

        var result = Deadline.Run(TimeSpan.FromSeconds(10), "a request to a pipe that never replies",
            () => Requester(DefaultOwner, timeout: Short).RequestUnlock().Result);

        Assert.Equal(UnlockRequestResult.NoAnswer, result);
    }

    [Fact]
    public void ADefaultRequester_ExpectsSystem_AndThisSessionsPipe()
    {
        var requester = new PipeUnlockRequester();

        Assert.Equal(LocalSystem, requester.ExpectedOwner);
        Assert.Equal(UnlockProtocol.PipeName(System.Diagnostics.Process.GetCurrentProcess().SessionId), requester.PipeName);
    }
}
