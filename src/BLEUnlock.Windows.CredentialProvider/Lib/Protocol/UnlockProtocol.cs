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
    /// <summary>The plug-in will sign in with the stored password.</summary>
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

    /// <summary>No password is stored for the locked user, or it can't be read.</summary>
    NoPassword = 5,
}

/// <summary>
/// The message the tray app sends the sign-in plug-in over a named pipe that the plug-in creates in the user's session:
/// "please unlock". It carries no password, which only the plug-in can read (<see cref="PasswordVault"/>). Shared by both
/// sides, so they always agree. Layout: <c>"BLEU"</c>, version byte, command byte. The reply is one
/// <see cref="UnlockReply"/> byte.
/// </summary>
internal static class UnlockProtocol
{
    /// <summary>Version 1 carried the password.</summary>
    public const byte Version = 2;
    public const byte UnlockCommand = 1;

    public const int MessageLength = 6;

    private static ReadOnlySpan<byte> Magic => "BLEU"u8;

    /// <summary>The pipe's name in the given Windows session (each session has its own lock screen).</summary>
    public static string PipeName(int sessionId) => $"BLEUnlockWin.Unlock.{sessionId}";

    /// <summary>The unlock request.</summary>
    public static byte[] EncodeUnlock() => [.. Magic, Version, UnlockCommand];

    /// <summary>Whether this is an unlock request.</summary>
    public static UnlockDecodeResult DecodeUnlock(ReadOnlySpan<byte> message)
    {
        if (message.Length < MessageLength || !message[..4].SequenceEqual(Magic))
            return UnlockDecodeResult.Malformed;
        if (message[4] != Version)
            return UnlockDecodeResult.UnsupportedVersion;
        if (message[5] != UnlockCommand)
            return UnlockDecodeResult.UnknownCommand;
        return message.Length == MessageLength ? UnlockDecodeResult.Ok : UnlockDecodeResult.Malformed;
    }
}
