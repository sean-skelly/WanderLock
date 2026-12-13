using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using Moq;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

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
    private BleService _ble = new(TimeSpan.Zero);

    public LockNotifierTests()
    {
        _monitor = new ProximityMonitor(() => _now, _settings);
        _monitor.SetMonitoredDevices([Phone]);
    }

    /// <summary>Keeps the toasts currently shown, by tag, like Notification Center.</summary>
    private readonly Mock<IUnlockEvents> _unlock = new();

    private sealed class RecordingToasts : IToastNotifier
    {
        public readonly Dictionary<string, (string Title, string Text)> Shown = new();
        public int ShowCount;
        public void Show(string tag, string title, string text) { Shown[tag] = (title, text); ShowCount++; }
        public void Remove(string tag) => Shown.Remove(tag);
    }

    private LockNotifier Create(bool isDryRun = false)
    {
        _engine = new ProximityAutomationEngine(_monitor,
            Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)),
            Mock.Of<IWorkstation>(w => w.IsSimulated == isDryRun), _settings);
        return new LockNotifier(_engine, _ble, _toasts, () => _settings, TestStrings.English, _unlock.Object);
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
        _ble = new BleService(TimeSpan.Zero, source, () => _now);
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
    public void Dispose_StopsNotifying()
    {
        var notifier = Create();
        notifier.Dispose();

        Samples(-90, 10);

        Assert.Equal(0, _toasts.ShowCount);
    }

    [Fact]
    public void PasswordMissing_ShowsANotification_UntilTheNextUnlock()
    {
        using var notifier = Create();

        _unlock.Raise(u => u.PasswordMissing += null, _unlock.Object, EventArgs.Empty);
        Assert.Equal(("BLE Unlock Win", "Password is not set."), _toasts.Shown[LockNotifier.PasswordTag]);

        _unlock.Raise(u => u.Intruded += null, _unlock.Object, EventArgs.Empty); // unlocked by hand
        Assert.False(_toasts.Shown.ContainsKey(LockNotifier.PasswordTag));
    }

    [Fact]
    public void PasswordRejected_SaysToSetTheNewPassword_UntilTheNextUnlock()
    {
        using var notifier = Create();

        _unlock.Raise(u => u.PasswordRejected += null, _unlock.Object, EventArgs.Empty);
        Assert.Equal(("BLE Unlock Win", "The stored password didn't work. If your Windows password changed, use Set Password…"),
            _toasts.Shown[LockNotifier.PasswordTag]);

        _unlock.Raise(u => u.Intruded += null, _unlock.Object, EventArgs.Empty);
        Assert.False(_toasts.Shown.ContainsKey(LockNotifier.PasswordTag));
    }
}
