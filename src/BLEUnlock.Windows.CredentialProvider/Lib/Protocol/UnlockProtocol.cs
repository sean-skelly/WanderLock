using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace BLEUnlock.Windows.CredentialProvider.Protocol;

/// <summary>How decoding an unlock message went.</summary>
internal enum UnlockDecodeResult
{
    Ok,
    Malformed,
    UnsupportedVersion,
    UnknownCommand,
}

/// <summary>The plug-in's one-byte reply.</summary>
internal enum UnlockReply : byte
{
    /// <summary>The plug-in will sign in with the password.</summary>
    Accepted = 0,

    /// <summary>The lock screen isn't asking for an unlock (not locked, or another scenario).</summary>
    NotLocked = 1,

    /// <summary>The caller isn't the locked session's user.</summary>
    Refused = 2,

    /// <summary>The message couldn't be read.</summary>
    BadRequest = 3,

    /// <summary>A sign-in with the stored password already failed during this lock; no more tries, so a changed
    /// password can't lock the account out.</summary>
    PasswordRejected = 4,
}

/// <summary>
/// The message the tray app sends the sign-in plug-in over a named pipe that the plug-in creates in the
/// user's session. Shared by both sides (the tray app links this file), so they always agree. Layout:
/// <c>"BLEU"</c>, version byte, command byte, little-endian ushort byte length, then the password as UTF-16
/// without a terminator. The reply is one <see cref="UnlockReply"/> byte.
/// </summary>
internal static class UnlockProtocol
{
    public const byte Version = 1;
    public const byte UnlockCommand = 1;

    /// <summary>The longest password accepted, in UTF-16 code units (Windows allows 256 characters).</summary>
    public const int MaxPasswordLength = 256;

    private const int HeaderLength = 8;

    public const int MaxMessageLength = HeaderLength + MaxPasswordLength * 2;

    private static ReadOnlySpan<byte> Magic => "BLEU"u8;

    /// <summary>The pipe's name in the given Windows session (each session has its own lock screen).</summary>
    public static string PipeName(int sessionId) => $"BLEUnlockWin.Unlock.{sessionId}";

    /// <summary>The unlock request. The caller should clear the returned bytes after sending.</summary>
    public static byte[] EncodeUnlock(ReadOnlySpan<char> password)
    {
        if (password.IsEmpty)
            throw new ArgumentException("The password is empty.", nameof(password));
        if (password.Length > MaxPasswordLength)
            throw new ArgumentOutOfRangeException(nameof(password), "The password is too long.");

        var bytes = MemoryMarshal.AsBytes(password);
        var message = new byte[HeaderLength + bytes.Length];
        Magic.CopyTo(message);
        message[4] = Version;
        message[5] = UnlockCommand;
        BinaryPrimitives.WriteUInt16LittleEndian(message.AsSpan(6), (ushort)bytes.Length);
        bytes.CopyTo(message.AsSpan(HeaderLength));
        return message;
    }

    /// <summary>Read an unlock request. The caller should clear <paramref name="password"/> after use.</summary>
    public static UnlockDecodeResult TryDecodeUnlock(ReadOnlySpan<byte> message, out char[] password)
    {
        password = [];
        if (message.Length < HeaderLength || !message[..4].SequenceEqual(Magic))
            return UnlockDecodeResult.Malformed;
        if (message[4] != Version)
            return UnlockDecodeResult.UnsupportedVersion;
        if (message[5] != UnlockCommand)
            return UnlockDecodeResult.UnknownCommand;

        int length = BinaryPrimitives.ReadUInt16LittleEndian(message[6..]);
        if (length == 0 || length % 2 != 0 || length > MaxPasswordLength * 2 || message.Length != HeaderLength + length)
            return UnlockDecodeResult.Malformed;

        password = MemoryMarshal.Cast<byte, char>(message[HeaderLength..]).ToArray();
        return UnlockDecodeResult.Ok;
    }
}
