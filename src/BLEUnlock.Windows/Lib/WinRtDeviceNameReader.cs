using System.Diagnostics.CodeAnalysis;
using System.Text;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace BLEUnlock.Windows;

/// <summary>
/// Reads the GATT Device Name (<c>0x2A00</c>) of a device, over a brief LE
/// connection that is dropped again (PLAN §2 Phase 10 name probe: 3–8 s, advertisements pause for a few seconds
/// meanwhile). Uncached, so Windows' copy of an earlier read isn't returned.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Connects to real Bluetooth devices; NameFollower decides what to read, and is tested")]
public sealed class WinRtDeviceNameReader(ILog log) : IDeviceNameReader
{
    /// <summary>A read that hasn't finished by then is given up (distant devices often never answer).</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));

    public async Task<DeviceNameRead?> ReadNameAsync(BleSender sender, bool includeModel, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(Timeout);
        BluetoothLEDevice? device = null;
        GattDeviceServicesResult? services = null;
        try
        {
            device = await BluetoothLEDevice.FromBluetoothAddressAsync(DeviceIdentity.ParseAddress(sender.Address),
                sender.AddressType == BleAddressType.Public ? BluetoothAddressType.Public : BluetoothAddressType.Random)
                .AsTask(timeout.Token);
            if (device is null)
                return null;

            services = await device.GetGattServicesForUuidAsync(GattServiceUuids.GenericAccess, BluetoothCacheMode.Uncached)
                .AsTask(timeout.Token);
            if (services.Status != GattCommunicationStatus.Success || services.Services.Count == 0)
                return null;

            var name = await ReadStringAsync(services.Services[0], GattCharacteristicUuids.GapDeviceName, timeout.Token);
            if (name is null)
                return null;
            var model = includeModel ? await ReadModelAsync(device, timeout.Token) : "";
            return new DeviceNameRead(name, model);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException)
        {
            _log.Detail($"Connecting to a nearby device failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
        finally
        {
            if (services is not null)
                foreach (var service in services.Services)
                    service.Dispose();
            device?.Dispose();
        }
    }

    /// <summary>
    /// The Model Number String of the Device Information service (<c>0x180A</c>/<c>0x2A24</c>); empty if not
    /// offered or not read in time. A failure here never loses the name already read.
    /// </summary>
    private static async Task<string> ReadModelAsync(BluetoothLEDevice device, CancellationToken token)
    {
        GattDeviceServicesResult? services = null;
        try
        {
            services = await device.GetGattServicesForUuidAsync(GattServiceUuids.DeviceInformation, BluetoothCacheMode.Uncached)
                .AsTask(token);
            if (services.Status != GattCommunicationStatus.Success || services.Services.Count == 0)
                return "";
            return await ReadStringAsync(services.Services[0], GattCharacteristicUuids.ModelNumberString, token) ?? "";
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.Runtime.InteropServices.COMException
            or UnauthorizedAccessException or InvalidOperationException)
        {
            return "";
        }
        finally
        {
            if (services is not null)
                foreach (var service in services.Services)
                    service.Dispose();
        }
    }

    /// <summary>A UTF-8 characteristic's value, read uncached; null if it can't be read.</summary>
    private static async Task<string?> ReadStringAsync(GattDeviceService service, Guid characteristic, CancellationToken token)
    {
        var characteristics = await service.GetCharacteristicsForUuidAsync(characteristic, BluetoothCacheMode.Uncached)
            .AsTask(token);
        if (characteristics.Status != GattCommunicationStatus.Success || characteristics.Characteristics.Count == 0)
            return null;

        var read = await characteristics.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
        if (read.Status != GattCommunicationStatus.Success)
            return null;

        var bytes = new byte[read.Value.Length];
        using (var reader = DataReader.FromBuffer(read.Value))
            reader.ReadBytes(bytes);
        return Encoding.UTF8.GetString(bytes).TrimEnd('\0');
    }
}
