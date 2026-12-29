namespace BLEUnlock.Test.Services;

/// <summary>
/// Paired devices are saved with the settings, their Identity Resolving Key encrypted for the current user
/// (DPAPI in the app), and handed to <see cref="BleService"/> at startup (PLAN §4 Risk 4 step 3, fixes K2).
/// </summary>
public sealed class PairedDeviceStoreTests : IDisposable
{
    private static readonly byte[] Irk = Convert.FromHexString("ec0234a357c8ad05341010a60a397d9b");
    private const string Identity = "F0:99:B6:12:34:56";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private (SettingsService Settings, BleService Ble, FakeAdvertisementSource Source, List<RssiSample> Samples) Open(
        ISecretProtector? protector = null)
    {
        var source = new FakeAdvertisementSource();
        var ble = new BleService(source, NoLog.Instance);
        var samples = new List<RssiSample>();
        ble.Listen(samples.Add, () => { });
        ble.StartWatching();
        var settings = new SettingsService(SettingsPath, protector ?? new XorProtector(), NoLog.Instance);
        _ = new SettingsBinding(settings, ble, TestEngine.Create(settings.Settings)); // registers saved paired devices now and added ones later
        return (settings, ble, source, samples);
    }

    [Fact]
    public void AddPairedDevice_ResolvesItsAddresses_AndIsSaved()
    {
        var (settings, _, source, samples) = Open();

        settings.AddPairedDevice(Identity, "Alex's iPhone", Irk);
        source.Advertise(ResolvablePrivateAddress.Create(Irk, 0x111111), -60);

        Assert.Equal(BleService.CreateDeviceGuid(Identity), Assert.Single(samples).Device);
        var saved = Assert.Single(settings.Settings.PairedDevices);
        Assert.Equal(Identity, saved.IdentityAddress);
        Assert.Equal("Alex's iPhone", saved.Name);
    }

    [Fact]
    public void TheKey_IsStoredOnlyProtected()
    {
        var (settings, _, _, _) = Open();

        settings.AddPairedDevice(Identity, "Alex's iPhone", Irk);

        var json = File.ReadAllText(SettingsPath);
        Assert.DoesNotContain(Convert.ToBase64String(Irk), json);
        Assert.DoesNotContain(Convert.ToHexString(Irk), json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Convert.ToBase64String(new XorProtector().Protect(Irk)), json);
    }

    [Fact]
    public void PairedDevices_AreRestoredAtStartup()
    {
        var (first, _, _, _) = Open();
        first.AddPairedDevice(Identity, "Alex's iPhone", Irk);
        var (_, ble, source, samples) = Open();
        source.Advertise(ResolvablePrivateAddress.Create(Irk, 0x333333), -58);

        Assert.Equal(BleService.CreateDeviceGuid(Identity), Assert.Single(samples).Device);
        Assert.Equal("Alex's iPhone", ble.GetDeviceName(BleService.CreateDeviceGuid(Identity)));
    }

    [Fact]
    public void AKeyThatCannotBeDecrypted_IsSkipped()
    {
        var (first, _, _, _) = Open();
        first.AddPairedDevice(Identity, "Alex's iPhone", Irk);

        // For example, the settings file was copied from another Windows account.
        var (settings, ble, _, _) = Open(new XorProtector { Fail = true });

        Assert.False(ble.IsPaired(BleService.CreateDeviceGuid(Identity)));
        Assert.Single(settings.Settings.PairedDevices); // kept, in case the right account opens it again
    }

    [Fact]
    public void AKeyEditedByHand_SoItIsNotBase64_IsSkipped()
    {
        var (first, _, _, _) = Open();
        first.AddPairedDevice(Identity, "Alex's iPhone", Irk);
        var json = File.ReadAllText(SettingsPath);
        var key = first.Settings.PairedDevices.Single().ProtectedIrk;
        Assert.Contains(key, json);
        File.WriteAllText(SettingsPath, json.Replace(key, "not base64!"));

        var (settings, ble, _, _) = Open();

        Assert.False(ble.IsPaired(BleService.CreateDeviceGuid(Identity)));
        Assert.Single(settings.Settings.PairedDevices);
    }

    [Fact]
    public void AddingTheSameIdentityAgain_ReplacesIt()
    {
        var (settings, _, _, _) = Open();

        settings.AddPairedDevice(Identity, "Old name", Irk);
        settings.AddPairedDevice(Identity.ToLowerInvariant(), "Alex's iPhone", Irk);

        Assert.Equal("Alex's iPhone", Assert.Single(settings.Settings.PairedDevices).Name);
    }

    [Fact]
    public void RemovePairedDevice_StopsResolving_AndIsSaved()
    {
        var (settings, _, source, samples) = Open();
        settings.AddPairedDevice(Identity, "Alex's iPhone", Irk);

        settings.RemovePairedDevice(Identity);
        var address = ResolvablePrivateAddress.Create(Irk, 0x111111);
        source.Advertise(address, -60);

        Assert.Empty(settings.Settings.PairedDevices);
        Assert.Equal(BleService.CreateDeviceGuid(DeviceIdentity.FormatAddress(address)), Assert.Single(samples).Device);
    }

    [Theory]
    [InlineData("F0:99:B6:12:34")]
    [InlineData("not an address")]
    public void AddPairedDevice_RejectsABadIdentityAddress(string identity)
    {
        var (settings, _, _, _) = Open();

        Assert.Throws<ArgumentException>(() => settings.AddPairedDevice(identity, "Phone", Irk));
    }

    [Fact]
    public void AddPairedDevice_RejectsAKeyOfTheWrongLength()
    {
        var (settings, _, _, _) = Open();

        Assert.Throws<ArgumentException>(() => settings.AddPairedDevice(Identity, "Phone", new byte[8]));
    }
}

