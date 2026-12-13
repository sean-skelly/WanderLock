using BLEUnlockWin.Model.Proximity;

using BLEUnlockWin.Localization;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Shows notifications that can be withdrawn again (in the app: Windows toasts).
/// </summary>
public interface IToastNotifier
{
    /// <summary>Show a notification, replacing any shown with the same tag.</summary>
    void Show(string tag, string title, string text);

    /// <summary>Remove the notification with this tag, if it is still shown or in Notification Center.</summary>
    void Remove(string tag);
}

/// <summary>
/// The macOS app's user notifications (AppDelegate.notifyUser, bluetoothPowerWarn): one after each automatic
/// lock, naming the reason and removed when the device returns (if Notify on Lock is on), and a warning the
/// first time Bluetooth becomes unavailable in a run, removed when it is back.
/// </summary>
public sealed class LockNotifier : IDisposable
{
    public const string LockTag = "lock";
    public const string BluetoothTag = "bluetooth";
    public const string PasswordTag = "password";

    private readonly ProximityAutomationEngine _engine;
    private readonly IBleService _ble;
    private readonly IToastNotifier _toasts;
    private readonly Func<Settings> _settings;
    private readonly IStrings _strings;
    private readonly IUnlockEvents? _unlock;
    private bool _warnedAboutBluetooth;
    private bool _disposed;

    /// <param name="settings">The current settings, read at each lock.</param>
    public LockNotifier(ProximityAutomationEngine engine, IBleService ble, IToastNotifier toasts,
        Func<Settings> settings, IStrings strings, IUnlockEvents? unlock = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _ble = ble ?? throw new ArgumentNullException(nameof(ble));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _strings = strings ?? throw new ArgumentNullException(nameof(strings));

        _engine.AutomaticallyLocked += OnAutomaticallyLocked;
        _engine.UserReturned += OnUserReturned;
        _ble.BluetoothAvailabilityChanged += OnBluetoothAvailabilityChanged;
        _unlock = unlock;
        if (_unlock != null)
        {
            _unlock.PasswordMissing += OnPasswordMissing;
            _unlock.PasswordRejected += OnPasswordRejected;
            _unlock.Unlocked += OnUnlocked;
            _unlock.Intruded += OnIntruded;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _engine.AutomaticallyLocked -= OnAutomaticallyLocked;
        _engine.UserReturned -= OnUserReturned;
        _ble.BluetoothAvailabilityChanged -= OnBluetoothAvailabilityChanged;
        if (_unlock != null)
        {
            _unlock.PasswordMissing -= OnPasswordMissing;
            _unlock.PasswordRejected -= OnPasswordRejected;
            _unlock.Unlocked -= OnUnlocked;
            _unlock.Intruded -= OnIntruded;
        }
    }

    private void OnAutomaticallyLocked(object? sender, AutomaticLockEventArgs e)
    {
        if (!_settings().NotifyOnLock)
            return;
        var title = e.Reason == ProximityLockReason.Away ? _strings.T("notification_device_away") : _strings.T("notification_lost_signal");
        var text = (e.IsSimulated, e.Strategy) switch
        {
            (true, UnlockStrategy.BlankScreen) => _strings.T("dry_run_display_off"),
            (true, _) => _strings.T("dry_run_locked"),
            (false, UnlockStrategy.BlankScreen) => _strings.T("notification_display_off"),
            _ => _strings.T("notification_locked"),
        };
        _toasts.Show(LockTag, title, text);
    }

    // As on macOS: the notification is only about the time away.
    private void OnUserReturned(object? sender, PresenceUpdate e) => _toasts.Remove(LockTag);

    private void OnBluetoothAvailabilityChanged(object? sender, EventArgs e)
    {
        if (_ble.IsBluetoothAvailable)
        {
            _toasts.Remove(BluetoothTag);
            return;
        }
        if (_warnedAboutBluetooth)
            return;
        _warnedAboutBluetooth = true;
        _toasts.Show(BluetoothTag, _strings.T("bluetooth_off_title"), _strings.T("bluetooth_power_warn"));
    }

    /// <summary>macOS <c>fetchPassword(warn: true)</c>: "Password is not set.", removed once the PC is unlocked.</summary>
    private void OnPasswordMissing(object? sender, EventArgs e) =>
        _toasts.Show(PasswordTag, AppInfo.Name, _strings.T("password_not_set"));

    private void OnPasswordRejected(object? sender, EventArgs e) =>
        _toasts.Show(PasswordTag, AppInfo.Name, _strings.T("password_rejected"));

    private void OnUnlocked(object? sender, UnlockRequestEventArgs e) => _toasts.Remove(PasswordTag);

    private void OnIntruded(object? sender, EventArgs e) => _toasts.Remove(PasswordTag);
}
