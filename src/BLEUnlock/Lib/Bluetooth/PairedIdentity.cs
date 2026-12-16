namespace BLEUnlock.Bluetooth;

/// <summary>
/// A paired device: its identity address (fixed; the device's ID is derived from it), name and Identity
/// Resolving Key, which recognises the rotating addresses it advertises from.
/// </summary>
/// <param name="IdentityAddress">"AA:BB:CC:DD:EE:FF", upper case.</param>
/// <param name="Irk">16 bytes, most significant byte first.</param>
public sealed record PairedIdentity(string IdentityAddress, string Name, byte[] Irk)
{
    /// <summary>Its device ID, from its identity address.</summary>
    public Guid Id => DeviceIdentity.IdFor(IdentityAddress.ToUpperInvariant());
}
