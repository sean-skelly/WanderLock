using System.Buffers.Binary;

namespace WanderLock.Windows.CredentialProvider.Protocol;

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

/// <summary>The plug-in's reply, with the two numbers that Windows gave for a failed sign-in.</summary>
/// <param name="Status">The NTSTATUS, with <see cref="UnlockReply.PasswordRejected"/>; 0 if it isn't known, as from plug-ins before 1.1.</param>
/// <param name="SubStatus">What it says in more detail; often 0.</param>
internal readonly record struct UnlockResponse(UnlockReply Reply, int Status = 0, int SubStatus = 0)
{
    public static implicit operator UnlockResponse(UnlockReply reply) => new(reply);
}

/// <summary>
/// The message the tray app sends the sign-in plug-in over a named pipe that the plug-in creates in the user's session:
/// "please unlock". It carries no password, which only the plug-in can read (<see cref="PasswordVault"/>). Shared by both
/// sides, so they always agree. Layout: <c>"BLEU"</c>, version byte, command byte. The reply is one
/// <see cref="UnlockReply"/> byte; after a failed sign-in, the two numbers that Windows gave for it follow
/// (<see cref="UnlockResponse"/>), four bytes each, the lowest first.
/// </summary>
internal static class UnlockProtocol
{
    /// <summary>Version 1 carried the password.</summary>
    public const byte Version = 2;
    public const byte UnlockCommand = 1;

    public const int MessageLength = 6;

    private static ReadOnlySpan<byte> Magic => "BLEU"u8;

    /// <summary>The pipe's name in the given Windows session (each session has its own lock screen).</summary>
    public static string PipeName(int sessionId) => $"WanderLock.Unlock.{sessionId}";

    /// <summary>The unlock request.</summary>
    public static byte[] EncodeUnlock() => [.. Magic, Version, UnlockCommand];

    /// <summary>The longest reply: one byte for <see cref="UnlockReply"/>, then the two numbers of a failed sign-in.</summary>
    public const int ReplyLength = 1 + (2 * sizeof(int));

    /// <summary>The reply. Apps from before the numbers read only its first byte.</summary>
    public static byte[] EncodeReply(UnlockResponse response)
    {
        if (response.Reply != UnlockReply.PasswordRejected || response.Status == 0)
            return [(byte)response.Reply];
        var reply = new byte[ReplyLength];
        reply[0] = (byte)response.Reply;
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1), response.Status);
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1 + sizeof(int)), response.SubStatus);
        return reply;
    }

    /// <summary>Read a reply, which is at least one byte long.</summary>
    public static UnlockResponse DecodeReply(ReadOnlySpan<byte> reply) => reply.Length < ReplyLength
        ? new UnlockResponse((UnlockReply)reply[0])
        : new UnlockResponse((UnlockReply)reply[0], BinaryPrimitives.ReadInt32LittleEndian(reply[1..]),
            BinaryPrimitives.ReadInt32LittleEndian(reply[(1 + sizeof(int))..]));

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
