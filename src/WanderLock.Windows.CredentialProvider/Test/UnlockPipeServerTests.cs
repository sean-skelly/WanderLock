using System.IO.Pipes;
using System.Security.Principal;
using WanderLock.Windows.CredentialProvider.Protocol;

namespace WanderLock.Windows.CredentialProvider.Test;

/// <summary>
/// The plug-in's end of the pipe, with real pipes in this process: it answers only the locked session's
/// user, reads one message, and replies with one byte, or a few more after a failed sign-in.
/// </summary>
public sealed class UnlockPipeServerTests : IDisposable
{
    private static readonly SecurityIdentifier CurrentUser = WindowsIdentity.GetCurrent().User!;
    private readonly string _pipeName = "WanderLock.Tests." + Guid.NewGuid().ToString("N");
    private int _requests;
    private UnlockReply _reply = UnlockReply.Accepted;
    private UnlockPipeServer? _server;

    /// <summary>A short client timeout, so tests of slow clients run quickly.</summary>
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    /// <summary>Long enough for anything that works; reaching it means a hang.</summary>
    private static readonly TimeSpan HangLimit = TimeSpan.FromSeconds(10);

    private UnlockPipeServer Start(SecurityIdentifier allowedUser, SecurityIdentifier? extraAccess = null,
        TimeSpan? timeout = null, Func<UnlockResponse>? onUnlock = null)
    {
        _server = new UnlockPipeServer(_pipeName, allowedUser, owner: null, onUnlock ?? (() =>
        {
            Interlocked.Increment(ref _requests);
            return _reply;
        }), extraAccess, timeout);
        _server.Start();
        return _server;
    }

    public void Dispose() => _server?.Dispose();

    private NamedPipeClientStream Connect()
    {
        var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.None,
            TokenImpersonationLevel.Identification);
        client.Connect(2000);
        client.ReadMode = PipeTransmissionMode.Message;
        return client;
    }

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
    public void TheLockedUser_IsAccepted_AndTheRequestPassedOn()
    {
        Start(CurrentUser);

        var reply = Send(_pipeName, UnlockProtocol.EncodeUnlock());

        Assert.Equal((byte)UnlockReply.Accepted, reply);
        Assert.Equal(1, _requests);
    }

    [Fact]
    public void TheProvidersAnswer_IsReplied()
    {
        _reply = UnlockReply.NotLocked;
        Start(CurrentUser);

        Assert.Equal((byte)UnlockReply.NotLocked, Send(_pipeName, UnlockProtocol.EncodeUnlock()));
    }

    [Fact]
    public void AnAppFromBeforeTheNumbers_StillGetsTheReply_AndSoDoesTheNextOne()
    {
        // It reads one byte and hangs up, although the reply after a failed sign-in is longer now.
        Start(CurrentUser, onUnlock: () => new UnlockResponse(UnlockReply.PasswordRejected, 1, 2));

        Assert.Equal((byte)UnlockReply.PasswordRejected, Send(_pipeName, UnlockProtocol.EncodeUnlock()));
        Assert.Equal((byte)UnlockReply.PasswordRejected, Send(_pipeName, UnlockProtocol.EncodeUnlock()));
    }

    [Fact]
    public void AnotherUser_IsRefused_BeforeAnythingIsAsked()
    {
        // The pipe's ACL normally keeps other users out entirely; this checks the second line of defence.
        Start(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), extraAccess: CurrentUser);

        var reply = Send(_pipeName, UnlockProtocol.EncodeUnlock());

        Assert.Equal((byte)UnlockReply.Refused, reply);
        Assert.Equal(0, _requests);
    }

    [Fact]
    public void AMalformedMessage_IsABadRequest()
    {
        Start(CurrentUser);

        Assert.Equal((byte)UnlockReply.BadRequest, Send(_pipeName, "hello"u8.ToArray()));
        Assert.Equal(0, _requests);
    }

    [Fact]
    public void SeveralRequests_InTurn()
    {
        Start(CurrentUser);

        Send(_pipeName, UnlockProtocol.EncodeUnlock());
        Send(_pipeName, UnlockProtocol.EncodeUnlock());

        Assert.Equal(2, _requests);
    }

    [Fact]
    public void ThePipe_StaysOpenBetweenRequests_SoItsNameIsNeverFree()
    {
        // Re-creating the pipe after each request would leave a moment for another program to take the name.
        var server = Start(CurrentUser);

        Send(_pipeName, UnlockProtocol.EncodeUnlock());
        Send(_pipeName, UnlockProtocol.EncodeUnlock());
        Send(_pipeName, [1, 2, 3]);

        Assert.Equal(1, server.InstancesCreated);
        Assert.ThrowsAny<Exception>(() => new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1).Dispose());
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        Start(CurrentUser).Dispose();

        Assert.Throws<TimeoutException>(() => Send(_pipeName, UnlockProtocol.EncodeUnlock(), timeoutMs: 300));
    }

    [Fact]
    public void ALoopThatStartsAfterDispose_NeverOpensThePipe()
    {
        // Dispose doesn't wait for the loop, so the loop may first run after Dispose has returned (as if Start
        // came last). It must not open the pipe then: a client could connect to a server that is stopped.
        var server = new UnlockPipeServer(_pipeName, CurrentUser, owner: null, () => UnlockReply.Accepted);
        server.Dispose();
        server.Start();

        Thread.Sleep(300); // time for the loop to run

        Assert.Equal(0, server.InstancesCreated);
        Assert.Throws<TimeoutException>(() => Send(_pipeName, UnlockProtocol.EncodeUnlock(), timeoutMs: 100));
    }

    [Fact]
    public void ANameTakenByAnotherProgram_IsNotShared_SoNothingIsServed()
    {
        // The squatter allows more instances, so a second one could be made beside it, with the squatter's
        // security. Two things refuse it, and this fails only if both go: the server insists on the first
        // instance, and it allows one instance, which Windows won't add to a pipe that allows more.
        using var squatter = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 2,
            PipeTransmissionMode.Message, PipeOptions.Asynchronous);
        var server = Start(CurrentUser);

        Thread.Sleep(300); // time for the loop to run

        Assert.Equal(0, server.InstancesCreated);
    }

    // ----- Slow, stuck and crowded clients: the server must never stop serving or hold up LogonUI -----

    [Fact]
    public void AClientThatSendsNothing_TimesOut_AndTheNextIsServed()
    {
        Start(CurrentUser, timeout: Short);
        using (Connect())
            Thread.Sleep(Short * 3); // connected, but silent past the timeout

        var reply = Deadline.Run(HangLimit, "the request after a silent client",
            () => Send(_pipeName, UnlockProtocol.EncodeUnlock()));

        Assert.Equal((byte)UnlockReply.Accepted, reply);
        Assert.Equal(1, _requests);
    }

    [Fact]
    public void AClientThatNeverReadsTheReply_DoesNotHoldUpTheNext()
    {
        Start(CurrentUser, timeout: Short);
        using var stalled = Connect();
        stalled.Write(UnlockProtocol.EncodeUnlock());
        stalled.Flush(); // and never reads the reply, nor hangs up

        var reply = Deadline.Run(HangLimit, "the request after a client that never reads",
            () => Send(_pipeName, UnlockProtocol.EncodeUnlock()));

        Assert.Equal((byte)UnlockReply.Accepted, reply);
        Assert.Equal(2, _requests);
    }

    [Fact]
    public void AClientThatHangsUpBeforeTheReply_DoesNotStopTheServer()
    {
        Start(CurrentUser, timeout: Short);
        using (var quitter = Connect())
        {
            quitter.Write(UnlockProtocol.EncodeUnlock());
            quitter.Flush();
        }

        var reply = Deadline.Run(HangLimit, "the request after a client that hung up",
            () => Send(_pipeName, UnlockProtocol.EncodeUnlock()));

        Assert.Equal((byte)UnlockReply.Accepted, reply);
    }

    [Fact]
    public void AClientThatHangsUpBeforeTheServerFirstWaits_DoesNotStopTheServer()
    {
        // .NET never saw this client connect, but Windows fails every wait until its connection is undone.
        _server = new UnlockPipeServer(_pipeName, CurrentUser, owner: null, () => _reply)
        {
            BeforeFirstWait = () =>
            {
                using var quitter = Connect();
                quitter.Write(UnlockProtocol.EncodeUnlock());
                quitter.Flush();
            },
        };
        _server.Start();
        Assert.True(SpinWait.SpinUntil(() => _server.InstancesCreated == 1, HangLimit), "the pipe never opened");

        var reply = Deadline.Run(HangLimit, "the request after a client that hung up early",
            () => Send(_pipeName, UnlockProtocol.EncodeUnlock()));

        Assert.Equal((byte)UnlockReply.Accepted, reply);
        Assert.Equal(1, _server.InstancesCreated); // the same pipe: its name was never free
    }

    [Fact]
    public async Task Dispose_DoesNotWait_ForARequestStillBeingHandled()
    {
        // LogonUI calls Dispose (through UnAdvise) on its own thread, while the pipe thread may be inside
        // CredentialsChanged, waiting for that same thread. Dispose must not wait for it.
        var cancel = TestContext.Current.CancellationToken;
        using var handling = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var server = Start(CurrentUser, onUnlock: () =>
        {
            handling.Set();
            release.Wait(HangLimit, cancel);
            return UnlockReply.Accepted;
        });
        var client = Task.Run(() =>
        {
            try
            {
                Send(_pipeName, UnlockProtocol.EncodeUnlock());
            }
            catch (IOException)
            {
                // the server went away mid-request: expected here
            }
        }, cancel);
        try
        {
            Assert.True(handling.Wait(HangLimit, cancel), "the request never reached the server");

            var watch = System.Diagnostics.Stopwatch.StartNew();
            Deadline.Run(HangLimit, "Dispose during a request", server.Dispose);

            Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(500),
                $"Dispose took {watch.ElapsedMilliseconds} ms; LogonUI's thread would have been frozen that long.");
        }
        finally
        {
            release.Set();
            await client.WaitAsync(HangLimit, cancel);
        }
    }

    [Fact]
    public void ManyClientsAtOnce_AreAllAnswered_AndTheServerStillServes()
    {
        Start(CurrentUser);
        const int clients = 20;
        var replies = new byte?[clients];
        var errors = new List<Exception>();

        void SendOne(int i)
        {
            try
            {
                replies[i] = Send(_pipeName, UnlockProtocol.EncodeUnlock(), timeoutMs: 20_000);
            }
            catch (Exception ex)
            {
                lock (errors)
                    errors.Add(ex);
            }
        }

        Deadline.Run(TimeSpan.FromSeconds(30), $"{clients} clients at once", () =>
        {
            // Threads, not tasks: blocking clients on the thread pool would starve the server's own work.
            var threads = Enumerable.Range(0, clients)
                                    .Select(i => new Thread(() => SendOne(i)) { IsBackground = true })
                                    .ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());
        });

        Assert.Empty(errors);
        Assert.All(replies, reply => Assert.Equal((byte)UnlockReply.Accepted, reply));
        Assert.Equal(clients, _requests);
        Assert.Equal((byte)UnlockReply.Accepted, Send(_pipeName, UnlockProtocol.EncodeUnlock()));
    }
}
