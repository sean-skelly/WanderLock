namespace BLEUnlock.Services;

/// <summary>
/// What devices are called: for the parts of the app that only describe a device to the user. Part of
/// <see cref="IBleService"/>.
/// </summary>
public interface IDeviceDirectory
{
    /// <summary>The name a device was heard under (else its address); null if never heard.</summary>
    string? GetDeviceName(Guid id);

    /// <summary>The address a device was heard from (a paired device's identity address); null if never heard.</summary>
    string? GetDeviceAddress(Guid id);
}
