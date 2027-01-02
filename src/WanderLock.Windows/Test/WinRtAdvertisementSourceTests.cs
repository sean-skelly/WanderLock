using System.Runtime.InteropServices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;

namespace WanderLock.Windows.Test;

/// <summary>
/// What <see cref="WinRtAdvertisementSource"/> makes of the watcher's events. The watcher itself needs a real
/// Bluetooth radio, so these test the conversion it applies to each event.
/// </summary>
public class WinRtAdvertisementSourceTests
{
    private static readonly Guid Battery = Guid.Parse("0000180f-0000-1000-8000-00805f9b34fb");

    [Fact]
    public void AnAdvertisement_KeepsItsAddressNameSignalAndServices()
    {
        var advertisement = WinRtAdvertisementSource.ToAdvertisement(0x5A1122334401, "Watch", -61, [Battery], [],
            BluetoothAddressType.Random, isConnectable: true);

        Assert.Equal("5A:11:22:33:44:01", advertisement.Sender.Address);
        Assert.Equal("Watch", advertisement.LocalName);
        Assert.Equal(-61, advertisement.Rssi);
        Assert.Equal([Battery], advertisement.ServiceUuids);
        Assert.Equal(BleAddressType.Random, advertisement.Sender.AddressType);
    }

    [Fact]
    public void ForOneMaker_TheFilterAsksForItsCompanyId_AndElseForNothing()
    {
        var section = Assert.Single(WinRtAdvertisementSource.FilterFor(0x004C).Advertisement.ManufacturerData);
        Assert.Equal(0x004C, section.CompanyId);
        Assert.Equal(0u, section.Data?.Length ?? 0); // whatever it sends

        Assert.Empty(WinRtAdvertisementSource.FilterFor(null).Advertisement.ManufacturerData);
    }

    [Fact]
    public void BeforeScanning_ThereIsNothingToChange()
    {
        using var source = new WinRtAdvertisementSource(null);

        Assert.False(source.ListenOnlyTo(0x004C));
    }

    [Theory]
    [InlineData(BluetoothAddressType.Public, BleAddressType.Public)]
    [InlineData(BluetoothAddressType.Random, BleAddressType.Random)]
    [InlineData(BluetoothAddressType.Unspecified, BleAddressType.Unspecified)]
    public void TheAddressType_IsMapped(BluetoothAddressType windows, BleAddressType expected)
    {
        Assert.Equal(expected, WinRtAdvertisementSource.ToAdvertisement(1, "", -50, [], [], windows, isConnectable: true).Sender.AddressType);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhetherItAcceptsConnections_IsKept(bool isConnectable)
    {
        Assert.Equal(isConnectable,
            WinRtAdvertisementSource.ToAdvertisement(1, "", -50, [], [], BluetoothAddressType.Random, isConnectable).IsConnectable);
    }

    [Fact]
    public void ManufacturerData_IsKeptPerMaker_TheFirstSectionWinning()
    {
        // Several sections from one maker are rare; the first is the one kept.
        var advertisement = WinRtAdvertisementSource.ToAdvertisement(1, "", -50, [],
            [(0x004C, [0x10, 0x05]), (0x0006, [0x01]), (0x004C, [0x12, 0x02])], BluetoothAddressType.Public, isConnectable: true);

        Assert.Equal(2, advertisement.ManufacturerData!.Count);
        Assert.Equal([0x10, 0x05], advertisement.ManufacturerData[0x004C]);
        Assert.Equal([0x01], advertisement.ManufacturerData[0x0006]);
    }

    [Fact]
    public void StoppingOnPurpose_IsNoFailure()
    {
        Assert.Equal("", WinRtAdvertisementSource.FailureOf(BluetoothError.Success, BluetoothLEAdvertisementWatcherStatus.Stopped));
    }

    [Fact]
    public void AnAbortedScan_IsAFailure_AlthoughTheErrorSaysSuccess() // LOCK-24, LOCK-25
    {
        // What Windows reports when Bluetooth is turned off while scanning.
        Assert.Equal("RadioNotAvailable",
            WinRtAdvertisementSource.FailureOf(BluetoothError.Success, BluetoothLEAdvertisementWatcherStatus.Aborted));
    }

    [Fact]
    public void StartingWithBluetoothOff_IsNamedLikeBluetoothGoingOff() // LOCK-25
    {
        var notReady = new COMException("The device is not ready for use.", unchecked((int)0x800710DF));

        Assert.Equal("RadioNotAvailable", WinRtAdvertisementSource.FailureOf(notReady));
    }

    [Fact]
    public void AnyOtherFailedStart_KeepsItsMessage()
    {
        Assert.Equal("Access is denied.", WinRtAdvertisementSource.FailureOf(new UnauthorizedAccessException("Access is denied.")));
    }

    [Theory]
    [InlineData(BluetoothError.RadioNotAvailable)]
    [InlineData(BluetoothError.DisabledByUser)]
    [InlineData(BluetoothError.OtherError)]
    public void AnyOtherStop_IsAFailure_NamedByItsError(BluetoothError error)
    {
        Assert.Equal(error.ToString(), WinRtAdvertisementSource.FailureOf(error, BluetoothLEAdvertisementWatcherStatus.Aborted));
    }
}
