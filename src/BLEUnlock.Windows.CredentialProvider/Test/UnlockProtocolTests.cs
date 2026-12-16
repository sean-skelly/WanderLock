using System.Text;
using BLEUnlock.Windows.CredentialProvider.Protocol;

namespace BLEUnlock.Windows.CredentialProvider.Test;

/// <summary>
/// The message the tray app sends the sign-in plug-in over the named pipe: "BLEU", version, command,
/// then the password as UTF-16 with its byte length. The reply is one status byte.
/// </summary>
public class UnlockProtocolTests
{
    [Fact]
    public void Unlock_RoundTrips()
    {
        var message = UnlockProtocol.EncodeUnlock("pässwörd 🔑");

        Assert.Equal(UnlockDecodeResult.Ok, UnlockProtocol.TryDecodeUnlock(message, out var password));
        Assert.Equal("pässwörd 🔑", new string(password));
    }

    [Fact]
    public void Message_HasTheDocumentedLayout()
    {
        var message = UnlockProtocol.EncodeUnlock("ab");

        Assert.Equal("BLEU"u8.ToArray(), message[..4]);
        Assert.Equal(UnlockProtocol.Version, message[4]);
        Assert.Equal(UnlockProtocol.UnlockCommand, message[5]);
        Assert.Equal(4, BitConverter.ToUInt16(message, 6));
        Assert.Equal(Encoding.Unicode.GetBytes("ab"), message[8..]);
    }

    [Fact]
    public void PipeName_IsPerSession()
    {
        Assert.Equal(@"BLEUnlockWin.Unlock.3", UnlockProtocol.PipeName(3));
        Assert.NotEqual(UnlockProtocol.PipeName(1), UnlockProtocol.PipeName(2));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Encode_RejectsAnEmptyPassword(string? password)
    {
        Assert.ThrowsAny<ArgumentException>(() => UnlockProtocol.EncodeUnlock(password));
    }

    [Fact]
    public void Encode_RejectsAnOverlongPassword()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            UnlockProtocol.EncodeUnlock(new string('x', UnlockProtocol.MaxPasswordLength + 1)));
        Assert.NotEmpty(UnlockProtocol.EncodeUnlock(new string('x', UnlockProtocol.MaxPasswordLength)));
    }

    [Fact]
    public void Decode_RejectsMalformedMessages()
    {
        var good = UnlockProtocol.EncodeUnlock("pw");

        Assert.Equal(UnlockDecodeResult.Malformed, UnlockProtocol.TryDecodeUnlock(good.AsSpan(..7), out _)); // short header
        Assert.Equal(UnlockDecodeResult.Malformed, UnlockProtocol.TryDecodeUnlock(good.AsSpan(..^1), out _)); // truncated

        var badMagic = (byte[])good.Clone();
        badMagic[0] = (byte)'X';
        Assert.Equal(UnlockDecodeResult.Malformed, UnlockProtocol.TryDecodeUnlock(badMagic, out _));

        var extra = good.Append((byte)0).ToArray();
        Assert.Equal(UnlockDecodeResult.Malformed, UnlockProtocol.TryDecodeUnlock(extra, out _));

        var odd = (byte[])good.Clone();
        odd[6] = 3; // odd byte count can't be UTF-16
        Assert.Equal(UnlockDecodeResult.Malformed, UnlockProtocol.TryDecodeUnlock(odd.AsSpan(..11), out _));

        var empty = (byte[])good.Clone();
        empty[6] = 0;
        Assert.Equal(UnlockDecodeResult.Malformed, UnlockProtocol.TryDecodeUnlock(empty.AsSpan(..8), out _));
    }

    [Fact]
    public void Decode_ReportsAnotherVersionOrCommand()
    {
        var message = UnlockProtocol.EncodeUnlock("pw");

        var version = (byte[])message.Clone();
        version[4] = 99;
        Assert.Equal(UnlockDecodeResult.UnsupportedVersion, UnlockProtocol.TryDecodeUnlock(version, out _));

        var command = (byte[])message.Clone();
        command[5] = 99;
        Assert.Equal(UnlockDecodeResult.UnknownCommand, UnlockProtocol.TryDecodeUnlock(command, out _));
    }

    [Fact]
    public void Decode_RejectsAnOverlongPassword()
    {
        var message = UnlockProtocol.EncodeUnlock("pw");
        var length = (UnlockProtocol.MaxPasswordLength + 1) * 2;
        var big = new byte[8 + length];
        message[..6].CopyTo(big, 0);
        BitConverter.GetBytes((ushort)length).CopyTo(big, 6);

        Assert.Equal(UnlockDecodeResult.Malformed, UnlockProtocol.TryDecodeUnlock(big, out _));
    }

    [Fact]
    public void MaxMessageLength_FitsTheLongestPassword()
    {
        Assert.Equal(UnlockProtocol.MaxMessageLength,
            UnlockProtocol.EncodeUnlock(new string('x', UnlockProtocol.MaxPasswordLength)).Length);
    }
}
