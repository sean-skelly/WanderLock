using System.Security.Principal;
using BLEUnlockWin.CredentialProvider;
using BLEUnlockWin.CredentialProvider.Protocol;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Platform;
using Xunit;

namespace BLEUnlockWin.Tests.Platform;

/// <summary>
/// The app's end of the unlock pipe, against the plug-in's real server in this process. The password is
/// only sent to a pipe owned by the expected owner (SYSTEM in the app), so a pipe squatted by another
/// process never receives it.
/// </summary>
public sealed class PipeUnlockRequesterTests : IDisposable
{
    private static readonly SecurityIdentifier CurrentUser = WindowsIdentity.GetCurrent().User!;
    // The default owner of objects this process creates (the user, or Administrators when elevated).
    private static readonly SecurityIdentifier DefaultOwner = WindowsIdentity.GetCurrent().Owner!;
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);

    private readonly string _pipeName = "BLEUnlockWin.Tests." + Guid.NewGuid().ToString("N");
    private readonly List<string> _received = new();
    private UnlockReply _reply = UnlockReply.Accepted;
    private UnlockPipeServer? _server;

    private void StartServer()
    {
        _server = new UnlockPipeServer(_pipeName, CurrentUser, owner: null, password =>
        {
            lock (_received)
                _received.Add(new string(password));
            return _reply;
        });
        _server.Start();
    }

    public void Dispose() => _server?.Dispose();

    private PipeUnlockRequester Requester(SecurityIdentifier expectedOwner, bool installed = true) =>
        new(() => installed, expectedOwner, _pipeName, TimeSpan.FromMilliseconds(500));

    [Fact]
    public void SendsThePassword_ToAPipeWithTheExpectedOwner()
    {
        StartServer();

        Assert.Equal(UnlockRequestResult.Sent, Requester(DefaultOwner).RequestUnlock("secret"));

        Assert.Equal(["secret"], _received);
    }

    [Fact]
    public void NeverSends_ToAPipeOwnedBySomeoneElse()
    {
        StartServer(); // owned by this user, not SYSTEM

        Assert.Equal(UnlockRequestResult.NotSent, Requester(LocalSystem).RequestUnlock("secret"));

        Assert.Empty(_received);
    }

    [Fact]
    public void ARefusal_IsReportedAsNotUnlocked()
    {
        _reply = UnlockReply.NotLocked;
        StartServer();

        Assert.Equal(UnlockRequestResult.NotSent, Requester(DefaultOwner).RequestUnlock("secret"));
    }

    [Fact]
    public void ARejectedPassword_IsReported()
    {
        _reply = UnlockReply.PasswordRejected;
        StartServer();

        Assert.Equal(UnlockRequestResult.PasswordRejected, Requester(DefaultOwner).RequestUnlock("secret"));
    }

    [Fact]
    public void NoPipe_IsNotUnlocked_WithoutWaitingLong()
    {
        var started = DateTime.UtcNow;

        Assert.Equal(UnlockRequestResult.NotSent, Requester(DefaultOwner).RequestUnlock("secret"));

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(3));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IsAvailable_FollowsTheInstallation(bool installed)
    {
        Assert.Equal(installed, Requester(LocalSystem, installed).IsAvailable);
    }

    [Fact]
    public void ADefaultRequester_ExpectsSystem_AndThisSessionsPipe()
    {
        var requester = new PipeUnlockRequester(() => true);

        Assert.Equal(LocalSystem, requester.ExpectedOwner);
        Assert.Equal(UnlockProtocol.PipeName(System.Diagnostics.Process.GetCurrentProcess().SessionId), requester.PipeName);
    }

    [Fact]
    public void EmptyOrOverlongPasswords_AreNotSent()
    {
        StartServer();

        Assert.Equal(UnlockRequestResult.NotSent, Requester(DefaultOwner).RequestUnlock(""));
        Assert.Equal(UnlockRequestResult.NotSent, Requester(DefaultOwner).RequestUnlock(new string('x', UnlockProtocol.MaxPasswordLength + 1)));
        Assert.Empty(_received);
    }
}
