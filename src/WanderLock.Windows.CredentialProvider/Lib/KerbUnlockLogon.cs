using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace WanderLock.Windows.CredentialProvider;

/// <summary>The message types used here, of <c>KERB_LOGON_SUBMIT_TYPE</c> (ntsecapi.h).</summary>
internal enum KerbLogonType
{
    /// <summary><c>KerbInteractiveLogon</c>: Windows reports a sign-in (<c>CPUS_LOGON</c>), also for a locked session.</summary>
    InteractiveLogon = 2,
    /// <summary><c>KerbWorkstationUnlockLogon</c>: Windows reports an unlock (<c>CPUS_UNLOCK_WORKSTATION</c>).</summary>
    WorkstationUnlock = 7,
}

/// <summary>
/// Packs a <c>KERB_INTERACTIVE_UNLOCK_LOGON</c> (ntsecapi.h) the way LogonUI expects a credential provider's
/// serialization, as Microsoft's sample <c>KerbInteractiveUnlockLogonPack</c> does: the structure, then the
/// strings, with each <c>UNICODE_STRING.Buffer</c> holding the string's offset from the start. x64 layout only.
/// </summary>
internal static class KerbUnlockLogon
{
    // KERB_INTERACTIVE_LOGON: MessageType (4) + padding (4) + 3 × UNICODE_STRING (2 + 2 + padding 4 + pointer 8);
    // then the LUID LogonId (8).
    private const int HeaderSize = 64;

    /// <summary>The serialization for unlocking as <paramref name="domain"/>\<paramref name="user"/>. Clear it after use.</summary>
    public static byte[] Pack(KerbLogonType type, string domain, string user, ReadOnlySpan<char> password)
    {
        ArgumentNullException.ThrowIfNull(domain);
        ArgumentException.ThrowIfNullOrEmpty(user);
        if (password.IsEmpty)
            throw new ArgumentException("The password is empty.", nameof(password));
        if (!Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("Only the 64-bit layout is supported.");

        var domainBytes = MemoryMarshal.AsBytes(domain.AsSpan());
        var userBytes = MemoryMarshal.AsBytes(user.AsSpan());
        var passwordBytes = MemoryMarshal.AsBytes(password);
        if (domainBytes.Length > ushort.MaxValue || userBytes.Length > ushort.MaxValue || passwordBytes.Length > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(password), "A string is too long for a UNICODE_STRING.");

        var packed = new byte[HeaderSize + domainBytes.Length + userBytes.Length + passwordBytes.Length];
        var span = packed.AsSpan();
        BinaryPrimitives.WriteInt32LittleEndian(span, (int)type);

        var offset = HeaderSize;
        offset = WriteString(span, 8, domainBytes, offset);
        offset = WriteString(span, 24, userBytes, offset);
        WriteString(span, 40, passwordBytes, offset);
        // LogonId (56..63) stays zero.
        return packed;
    }

    private static int WriteString(Span<byte> packed, int at, ReadOnlySpan<byte> value, int offset)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(packed[at..], (ushort)value.Length); // Length
        BinaryPrimitives.WriteUInt16LittleEndian(packed[(at + 2)..], (ushort)value.Length); // MaximumLength
        BinaryPrimitives.WriteInt64LittleEndian(packed[(at + 8)..], offset); // Buffer, as an offset
        value.CopyTo(packed[offset..]);
        return offset + value.Length;
    }
}
