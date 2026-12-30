namespace WanderLock.ViewModel.Test;

public class DeviceViewModelIntegrationTests
{
    // The simulated service: deterministic, so no mock is needed.
    private readonly BleService _ble = new(new SimulatedAdvertisementSource(), NoLog.Instance);

    private DeviceViewModel CreateViewModel() => new(_ble, TestStrings.English, Mock.Of<ISettingsService>(), Mock.Of<IToastNotifier>(), NoLog.Instance);

    [Fact]
    public void Constructor_CreatesViewModel_WithNoStatusYet()
    {
        var viewModel = CreateViewModel();

        Assert.NotNull(viewModel);
        Assert.Equal(string.Empty, viewModel.StatusText);
    }

    [Fact]
    public void Equals_ReturnsTrue_ForDevicesWithSameUuid()
    {
        var uuid = Guid.NewGuid();
        var device1 = new Device(uuid);
        var device2 = new Device(uuid);

        Assert.True(device1.Equals(device2));
    }

    [Fact]
    public void Equals_ReturnsFalse_ForDevicesWithDifferentUuid()
    {
        var uuid1 = Guid.NewGuid();
        var uuid2 = Guid.NewGuid();
        var device1 = new Device(uuid1);
        var device2 = new Device(uuid2);

        Assert.False(device1.Equals(device2));
    }

    [Fact]
    public void Equals_ReturnsFalse_ForNullOtherDevice()
    {
        var uuid = Guid.NewGuid();
        var device1 = new Device(uuid);
        var result = device1.Equals(null);

        Assert.False(result);
    }

    [Fact]
    public void GetHashCode_Consistent_AcrossMultipleCalls()
    {
        var uuid = Guid.NewGuid();
        var device = new Device(uuid);

        var hash1 = device.GetHashCode();
        var hash2 = device.GetHashCode();

        Assert.Equal(hash1, hash2);
    }
}
