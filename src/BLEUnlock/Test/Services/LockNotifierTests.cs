namespace BLEUnlock.Test.Services;

/// <summary>
/// User notifications from the macOS app (AppDelegate.notifyUser, bluetoothPowerWarn): a notification after
/// each automatic lock, naming the reason and removed when the device returns, and a warning when Bluetooth
/// is unavailable, removed when it is back.
/// </summary>
public class LockNotifierTests
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly RecordingToasts _toasts = new();
    private readonly Settings _settings = new() { DelayToLock = 2000, SignalTimeout = 30_000 };
    private readonly ProximityMonitor _monitor;
    private ProximityAutomationEngine _engine = null!;
    private BleService _ble = new(new SimulatedAdvertisementSource());

    public LockNotifierTests()
    {
        _monitor = new ProximityMonitor(() => _now, _settings);
        _monitor.SetMonitoredDevices([Phone]);
    }

    /// <summary>Keeps the toasts currently shown, by tag, like Notification Center.</summary>
    private sealed class RecordingToasts : IToastNotifier
    {
        public readonly Dictionary<string, (string Title, string Text)> Shown = [];
        public int ShowCount;
        public void Show(string tag, string title, string text) { Shown[tag] = (title, text); ShowCount++; }
        public void Remove(string tag) => Shown.Remove(tag);
    }

    /// <summary>The notifier, with an engine that reports its locks and returns to it.</summary>
    private LockNotifier Create(bool isDryRun = false)
    {
        var notifier = new LockNotifier(_ble, _toasts, () => _settings, TestStrings.English);
        _engine = new ProximityAutomationEngine(_monitor,
            Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)),
            Mock.Of<IWorkstation>(w => w.IsSimulated == isDryRun && w.Lock() && w.StartScreensaver()), _settings, notifier);
        return notifier;
    }

    private void Samples(int rssi, int seconds)
    {
        for (var t = 0; t < seconds; t++)
        {
            _now += TimeSpan.FromSeconds(1);
            _monitor.OnSample(Phone, rssi);
        }
    }

    private void LoseSignal()
    {
        _monitor.OnSample(Phone, -60);
        _now += TimeSpan.FromSeconds(31);
        _engine.Tick();
    }

    [Fact]
    public void AutomaticLock_Away_SaysTheDeviceIsAway()
    {
        using var notifier = Create();

        Samples(-90, 10);

        Assert.Equal(("Device is away", "This computer has been locked by BLE Unlock Win"),
            Assert.Single(_toasts.Shown).Value);
        Assert.Equal(LockNotifier.LockTag, Assert.Single(_toasts.Shown).Key);
    }

    [Fact]
    public void AutomaticLock_Lost_SaysTheSignalIsLost()
    {
        using var notifier = Create();

        LoseSignal();

        Assert.Equal(("Signal is lost", "This computer has been locked by BLE Unlock Win"),
            Assert.Single(_toasts.Shown).Value);
    }

    [Fact]
    public void Return_RemovesTheLockNotification()
    {
        using var notifier = Create();
        Samples(-90, 10);

        Samples(-50, 10);

        Assert.Empty(_toasts.Shown);
    }

    [Fact]
    public void NotifyOnLockOff_ShowsNothing()
    {
        _settings.NotifyOnLock = false;
        using var notifier = Create();

        Samples(-90, 10);

        Assert.Equal(0, _toasts.ShowCount);
    }

    [Fact]
    public void DryRun_SaysItWouldHaveLocked()
    {
        using var notifier = Create(isDryRun: true);

        Samples(-90, 10);

        Assert.Equal(("Device is away", "Dry run: this computer would have been locked."),
            Assert.Single(_toasts.Shown).Value);
    }

    [Fact]
    public void DryRun_BlankScreen_SaysTheDisplayWouldHaveBeenTurnedOff()
    {
        _settings.UnlockStrategy = UnlockStrategy.BlankScreen;
        using var notifier = Create(isDryRun: true);

        Samples(-90, 10);

        Assert.Equal(("Device is away", "Dry run: the display would have been turned off."),
            Assert.Single(_toasts.Shown).Value);
    }

    [Theory]
    [InlineData(false, "The screensaver has been started by BLE Unlock Win.")]
    [InlineData(true, "Dry run: the screensaver would have been started.")]
    public void Screensaver_IsNotCalledALock(bool isDryRun, string expected)
    {
        // Whether Windows locks the session with it depends on Windows' own setting.
        _settings.UseScreensaverToLock = true;
        using var notifier = Create(isDryRun);

        Samples(-90, 10);

        Assert.Equal(("Device is away", expected), Assert.Single(_toasts.Shown).Value);
    }

    [Fact]
    public void BlankScreen_SaysTheDisplayWasTurnedOff()
    {
        _settings.UnlockStrategy = UnlockStrategy.BlankScreen;
        using var notifier = Create();

        Samples(-90, 10);

        Assert.Equal(("Device is away", "The display has been turned off by BLE Unlock Win."),
            Assert.Single(_toasts.Shown).Value);
    }

    [Fact]
    public void BluetoothUnavailable_WarnsOncePerRun_AndTheWarningGoesWhenItIsBack()
    {
        var source = new FakeAdvertisementSource { StartException = new InvalidOperationException("RadioNotAvailable") };
        _ble = new BleService(source, () => _now);
        _settings.NotifyOnLock = false; // the Bluetooth warning doesn't depend on it
        using var notifier = Create();

        _ble.StartWatching();
        Assert.Equal(("Bluetooth is off", "Bluetooth is turned off. For BLE Unlock Win to work, turn it on."),
            _toasts.Shown[LockNotifier.BluetoothTag]);

        source.StartException = null;
        _now += TimeSpan.FromSeconds(10);
        _ble.Tick(); // available again
        Assert.True(_ble.IsBluetoothAvailable);
        Assert.Empty(_toasts.Shown);

        source.Fail("RadioNotAvailable"); // and gone again: not repeated
        Assert.Equal(1, _toasts.ShowCount);
    }

    [Fact]
    public void Dispose_StopsWatchingBluetooth()
    {
        var source = new FakeAdvertisementSource { StartException = new InvalidOperationException("RadioNotAvailable") };
        _ble = new BleService(source, () => _now);
        var notifier = Create();
        notifier.Dispose();

        _ble.StartWatching();

        Assert.Equal(0, _toasts.ShowCount);
    }

    [Fact]
    public void PasswordMissing_ShowsANotification_UntilTheNextUnlock()
    {
        using var notifier = Create();

        notifier.PasswordMissing();
        Assert.Equal(("BLE Unlock Win", "Password is not set."), _toasts.Shown[LockNotifier.PasswordTag]);

        notifier.Intruded(); // unlocked by hand
        Assert.False(_toasts.Shown.ContainsKey(LockNotifier.PasswordTag));
    }

    [Fact]
    public void PasswordRejected_SaysToSetTheNewPassword_UntilTheNextUnlock()
    {
        using var notifier = Create();

        notifier.PasswordRejected();
        Assert.Equal(("BLE Unlock Win", "The stored password didn't work. If your Windows password changed, use Set Password…"),
            _toasts.Shown[LockNotifier.PasswordTag]);

        notifier.Intruded();
        Assert.False(_toasts.Shown.ContainsKey(LockNotifier.PasswordTag));
    }

    [Fact]
    public void AnUnlockByTheApp_RemovesThePasswordNotification()
    {
        using var notifier = Create();
        notifier.PasswordRejected();

        notifier.Unlocked(new UnlockRequest(Phone, -55, IsSimulated: false));

        Assert.False(_toasts.Shown.ContainsKey(LockNotifier.PasswordTag));
    }
}
