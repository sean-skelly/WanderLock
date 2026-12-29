namespace BLEUnlock.ViewModel.Test;

/// <summary>
/// Ticking a device with a rotating address (listed in grey) follows it by the name it gives (PLAN §4 Risk 4
/// step 4): its name is read over a brief connection; a phone's own name is saved and monitored, a default name
/// ("iPhone") means the phone isn't paired with this PC, and the user is told so.
/// </summary>
public sealed class DeviceViewModelFollowByNameTests : IDisposable
{
    private const ulong PhoneA = 0x5A1122334401;
    private static readonly Guid PhoneAddressId = DeviceIdentity.IdFor("5A:11:22:33:44:01");
    private static readonly Guid PhoneId = DeviceIdentity.IdForName("MyPhone");

    private readonly string _path = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"), "settings.json");
    private readonly FakeAdvertisementSource _source = new();
    private readonly FakeNameReader _reader = new();
    private readonly BleService _ble;
    private readonly SettingsService _settings;
    private readonly SettingsBinding _binding;
    private readonly Mock<IToastNotifier> _toasts = new();
    private readonly Mock<ILog> _log = new();
    private readonly DeviceViewModel _vm;
    private readonly List<RssiSample> _samples = [];

    public DeviceViewModelFollowByNameTests()
    {
        _ble = new BleService(_source, NoLog.Instance, () => TimeSpan.FromSeconds(1000), _reader);
        _ble.Listen(_samples.Add, () => { });
        _ble.StartWatching();
        _settings = new SettingsService(_path, new XorProtector(), NoLog.Instance);
        _binding = new SettingsBinding(_settings, _ble, TestEngine.Create(_settings.Settings));
        _vm = new DeviceViewModel(_ble, TestStrings.English, _settings, _toasts.Object, _log.Object);
    }

    public void Dispose()
    {
        _binding.Dispose();
        _ble.Dispose();
        if (Directory.Exists(Path.GetDirectoryName(_path)))
            Directory.Delete(Path.GetDirectoryName(_path)!, recursive: true);
    }

    private void AdvertisePhone() =>
        _source.Advertise(PhoneA, -40,
            manufacturerData: new Dictionary<ushort, byte[]> { [DeviceNaming.AppleCompanyId] = [0x10, 0x05, 0x01] },
            addressType: BleAddressType.Random);

    private async Task TickPhoneAndAnswer(string? name, string model = "")
    {
        AdvertisePhone();
        Assert.True(_vm.SetMonitoring(PhoneAddressId, true, out _));
        Assert.Equal([PhoneA], _reader.Calls);
        _reader.Complete(PhoneA, name, model);
        await _vm.Following;
    }

    [Fact]
    public async Task TheModel_IsSaved_AndNamedInTheConfirmation()
    {
        await TickPhoneAndAnswer("MyPhone", "iPhone17,1");

        Assert.Equal("iPhone17,1", Assert.Single(_settings.Settings.FollowedDevices).Model);
        Assert.Equal("Monitoring MyPhone (iPhone 16 Pro)", _vm.StatusText);
        AdvertisePhone();
        Assert.Equal("iPhone17,1", Assert.Single(_ble.GetNearbyDevices()).Model);
    }

    [Theory]
    [InlineData("MyPhone", "Following a device by name: started")]
    [InlineData("iPhone", "Following a device by name: not possible, it only gives a default name")]
    [InlineData(null, "Following a device by name: not possible, its name couldn't be read")]
    public async Task WhatCameOfIt_IsLogged_WithoutTheName(string? name, string expected)
    {
        await TickPhoneAndAnswer(name);

        Assert.Equal([expected], _log.Invocations.Select(i => (string)i.Arguments[1]!));
    }

    [Fact]
    public async Task TickingARotatingDevice_FollowsItByItsName_AndMonitorsIt()
    {
        await TickPhoneAndAnswer("MyPhone");

        Assert.Equal(new FollowedDevice("MyPhone", DeviceNaming.AppleCompanyId),
            Assert.Single(_settings.Settings.FollowedDevices));
        Assert.True(_ble.IsMonitoring(PhoneId));
        Assert.False(_ble.IsMonitoring(PhoneAddressId));
        Assert.Equal([PhoneId], _settings.Settings.MonitoredDevices);
        Assert.Equal("Monitoring MyPhone", _vm.StatusText);
        _toasts.Verify(t => t.Show(DeviceViewModel.FollowTag, It.IsAny<string>(), "Monitoring MyPhone"));

        AdvertisePhone();
        Assert.Equal(PhoneId, _samples[^1].Device);
        Assert.Single(_reader.Calls); // the address that gave the name needs no second read
    }

    [Fact]
    public async Task ADefaultName_IsNotFollowed_AndTheUserIsAskedToPair()
    {
        await TickPhoneAndAnswer("iPhone");

        Assert.Empty(_settings.Settings.FollowedDevices);
        Assert.Empty(_ble.GetMonitoredUuids());
        var expected = TestStrings.English.Format(Text.DeviceNameDefault, "iPhone");
        Assert.Contains("iPhone", expected);
        Assert.Equal(expected, _vm.StatusText);
        _toasts.Verify(t => t.Show(DeviceViewModel.FollowTag, It.IsAny<string>(), expected));
    }

    [Fact]
    public async Task AnUnreadableName_IsReported_AndNothingIsMonitored()
    {
        await TickPhoneAndAnswer(null);

        Assert.Empty(_settings.Settings.FollowedDevices);
        Assert.Empty(_ble.GetMonitoredUuids());
        var expected = TestStrings.English.Format(Text.DeviceNameUnreadable, "5A:11:22:33:44:01");
        Assert.Equal(expected, _vm.StatusText);
        _toasts.Verify(t => t.Show(DeviceViewModel.FollowTag, It.IsAny<string>(), expected));
    }

    [Fact]
    public async Task ANameThatCantBeSaved_IsReported_AndNotFollowed()
    {
        Directory.CreateDirectory(_path); // a folder where the file should be: saving fails

        await TickPhoneAndAnswer("MyPhone");

        Assert.StartsWith("5A:11:22:33:44:01 (could not save settings: ", _vm.StatusText);
        _log.Verify(l => l.Write(LogDetail.Normal, "Following a device by name: not possible, the settings couldn't be saved"), Times.Once);
        _toasts.Verify(t => t.Show(DeviceViewModel.FollowTag, It.IsAny<string>(), _vm.StatusText));
        Assert.False(_ble.IsMonitoring(PhoneId));
        // Not followed for the rest of the session either: no name reads for a device nobody monitors, and a later
        // save that works doesn't write it to the file.
        Assert.Empty(_settings.Settings.FollowedDevices);
    }

    [Fact]
    public async Task ANameThatCantBeSaved_LeavesAnEarlierFollowOfItAsItWas()
    {
        _settings.Change(s => s.Follow("MyPhone", DeviceNaming.AppleCompanyId, "iPhone17,1"));
        var before = _settings.Settings.FollowedDevices.ToList();
        File.Delete(_path);
        Directory.CreateDirectory(_path); // saving fails from here on

        await TickPhoneAndAnswer("MyPhone", "iPhone19,3");

        Assert.Equal(before, _settings.Settings.FollowedDevices);
    }

    [Fact]
    public async Task UntickingAFollowedDevice_StopsFollowingIt()
    {
        await TickPhoneAndAnswer("MyPhone");

        _vm.SetMonitoring(PhoneId, false, out _);

        Assert.Empty(_settings.Settings.FollowedDevices);
        Assert.Empty(_ble.GetMonitoredUuids());
    }

    [Fact]
    public void AFixedAddressDevice_IsMonitoredAtOnce_WithoutReadingItsName()
    {
        _source.Advertise(0x001122334455, -50, addressType: BleAddressType.Public);
        var id = DeviceIdentity.IdFor("00:11:22:33:44:55");

        _vm.SetMonitoring(id, true, out _);

        Assert.True(_ble.IsMonitoring(id));
        Assert.Empty(_reader.Calls);
        Assert.Empty(_settings.Settings.FollowedDevices);
    }
}
