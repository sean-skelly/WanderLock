namespace WanderLock.Services;

/// <summary>
/// What devices are called: for the parts of the app that only describe a device to the user. Part of
/// <see cref="IBleService"/>.
/// </summary>
public interface IDeviceDirectory
{
    /// <summary>The name a device was heard under (else its address); null if never heard, or if it has neither.</summary>
    string? GetDeviceName(Guid id);

    /// <summary>The address a device was heard from; null if never heard, or hidden by the system (macOS).</summary>
    string? GetDeviceAddress(Guid id);
}
