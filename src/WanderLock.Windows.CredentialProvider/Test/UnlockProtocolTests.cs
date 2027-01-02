using WanderLock.Windows.CredentialProvider.Protocol;

namespace WanderLock.Windows.CredentialProvider.Test;

/// <summary>
/// The message the tray app sends the sign-in plug-in over the named pipe: "BLEU", version, command. It carries no
/// password: the plug-in keeps that itself. The reply is one status byte, and after a failed sign-in also the two numbers
/// that Windows gave for it.
/// </summary>
public class UnlockProtocolTests
{
    [Fact]
    public void Unlock_RoundTrips()
    {
        Assert.Equal(UnlockDecodeResult.Ok, UnlockProtocol.DecodeUnlock(UnlockProtocol.EncodeUnlock()));
    }

    [Fact]
    public void Message_HasTheDocumentedLayout_AndNothingElse()
    {
        Assert.Equal([.. "BLEU"u8, 2, 1], UnlockProtocol.EncodeUnlock());
        Assert.Equal(UnlockProtocol.MessageLength, UnlockProtocol.EncodeUnlock().Length);
    }

    [Fact]
    public void PipeName_IsPerSession()
    {
        Assert.Equal(@"WanderLock.Unlock.3", UnlockProtocol.PipeName(3));
        Assert.NotEqual(UnlockProtocol.PipeName(1), UnlockProtocol.PipeName(2));
    }

    [Fact]
    public void Decode_RejectsMalformedMessages()
    {
        var good = UnlockProtocol.EncodeUnlock();

        Assert.Equal(UnlockDecodeResult.Malformed, UnlockProtocol.DecodeUnlock([]));
        Assert.Equal(UnlockDecodeResult.Malformed, UnlockProtocol.DecodeUnlock(good.AsSpan(..^1))); // truncated
        Assert.Equal(UnlockDecodeResult.Malformed, UnlockProtocol.DecodeUnlock([.. good, 0])); // too long

        good[0] = (byte)'X';
        Assert.Equal(UnlockDecodeResult.Malformed, UnlockProtocol.DecodeUnlock(good));
    }

    [Fact]
    public void Decode_ReportsAnotherVersionOrCommand()
    {
        var version = UnlockProtocol.EncodeUnlock();
        version[4] = 99;
        Assert.Equal(UnlockDecodeResult.UnsupportedVersion, UnlockProtocol.DecodeUnlock(version));

        var command = UnlockProtocol.EncodeUnlock();
        command[5] = 99;
        Assert.Equal(UnlockDecodeResult.UnknownCommand, UnlockProtocol.DecodeUnlock(command));
    }

    [Fact]
    public void AReply_IsOneByte_WithoutAFailedSignIn()
    {
        Assert.Equal([0], UnlockProtocol.EncodeReply(UnlockReply.Accepted));
        Assert.Equal([1], UnlockProtocol.EncodeReply(new UnlockResponse(UnlockReply.NotLocked, 5, 6))); // the numbers belong to a failed sign-in only
        Assert.Equal([4], UnlockProtocol.EncodeReply(UnlockReply.PasswordRejected)); // no number is known
    }

    [Fact]
    public void AFailedSignIn_IsRepliedWithItsNumbers()
    {
        var response = new UnlockResponse(UnlockReply.PasswordRejected, unchecked((int)0xC000006D), unchecked((int)0xC000006A));

        var reply = UnlockProtocol.EncodeReply(response);

        Assert.Equal([4, 0x6D, 0, 0, 0xC0, 0x6A, 0, 0, 0xC0], reply);
        Assert.Equal(UnlockProtocol.ReplyLength, reply.Length);
        Assert.Equal(response, UnlockProtocol.DecodeReply(reply));
    }

    [Theory]
    [InlineData(1)] // from a plug-in before 1.1
    [InlineData(5)] // cut off
    public void AReplyWithoutBothNumbers_IsReadWithoutThem(int length)
    {
        byte[] reply = [4, 1, 2, 3, 4, 5, 6, 7, 8];

        Assert.Equal(new UnlockResponse(UnlockReply.PasswordRejected), UnlockProtocol.DecodeReply(reply.AsSpan(..length)));
    }

    [Fact]
    public void Decode_RefusesTheFirstVersion_WhichCarriedThePassword()
    {
        byte[] first = [.. "BLEU"u8, 1, 1, 4, 0, (byte)'p', 0, (byte)'w', 0];

        Assert.Equal(UnlockDecodeResult.UnsupportedVersion, UnlockProtocol.DecodeUnlock(first));
    }
}
