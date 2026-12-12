using System.Security.Cryptography;

namespace BLEUnlockWin.Model.Bluetooth;

/// <summary>
/// Resolvable private addresses (Bluetooth Core Specification Vol 6 Part B 1.3.2.2, Vol 3 Part H 2.2.2): the
/// rotating addresses phones advertise from. The 48-bit address is prand (24 bits, top two bits 01) followed by
/// hash = ah(IRK, prand), so whoever holds the device's Identity Resolving Key can recognise each address.
/// Byte order follows the specification's notation: most significant byte first, for the key and the address
/// (the address as a number, as Windows reports it).
/// </summary>
public static class ResolvablePrivateAddress
{
    public const int IrkLength = 16;

    /// <summary>True for a resolvable private address (top two bits 01).</summary>
    public static bool IsResolvable(ulong address) => ((address >> 46) & 0b11) == 0b01;

    /// <summary>The random address hash function ah(k, r) = e(k, r') mod 2^24 (Vol 3 Part H 2.2.2).</summary>
    public static uint Ah(ReadOnlySpan<byte> irk, uint prand)
    {
        if (irk.Length != IrkLength)
            throw new ArgumentException($"An Identity Resolving Key is {IrkLength} bytes.", nameof(irk));

        // r' = 104 zero bits followed by the 24 bits of r.
        Span<byte> block = stackalloc byte[16];
        block[13] = (byte)(prand >> 16);
        block[14] = (byte)(prand >> 8);
        block[15] = (byte)prand;

        using var aes = Aes.Create();
        aes.Key = irk.ToArray();
        Span<byte> encrypted = stackalloc byte[16];
        aes.EncryptEcb(block, encrypted, PaddingMode.None);
        return (uint)(encrypted[13] << 16 | encrypted[14] << 8 | encrypted[15]);
    }

    /// <summary>True when the address is a resolvable private address made with this key.</summary>
    public static bool Resolves(ReadOnlySpan<byte> irk, ulong address) =>
        IsResolvable(address) && Ah(irk, (uint)(address >> 24) & 0xFFFFFF) == (uint)(address & 0xFFFFFF);

    /// <summary>The address a device with this key would advertise from for the given prand (used in tests).</summary>
    public static ulong Create(ReadOnlySpan<byte> irk, uint prand)
    {
        prand = (prand & 0x3FFFFF) | 0x400000; // top two bits 01
        return (ulong)prand << 24 | Ah(irk, prand);
    }
}
