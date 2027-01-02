namespace WanderLock.Services;

/// <summary>
/// Shows notifications that can be withdrawn again (in the app: Windows toasts).
/// </summary>
public interface IToastNotifier
{
    /// <summary>Show a notification, replacing any shown with the same tag.</summary>
    /// <param name="clicked">What a click on it does, called on the UI thread, and only while the app runs; null for nothing.</param>
    void Show(string tag, string title, string text, Action? clicked = null);

    /// <summary>Remove the notification with this tag, if it is still shown or in Notification Center.</summary>
    void Remove(string tag);
}

/// <summary>
/// The macOS app's user notifications (AppDelegate.notifyUser, bluetoothPowerWarn): one after each automatic
/// lock, naming the reason and removed when the device returns (if Show a Notification is ticked), and a warning the
/// first time Bluetooth becomes unavailable in a run, removed when it is back.
/// </summary>
public sealed class LockNotifier : IAutomationReaction, IDisposable
{
    public const string LockTag = "lock";
    public const string BluetoothTag = "bluetooth";
    public const string PasswordTag = "password";

    private readonly IBluetoothStatus _bluetooth;
    private readonly IToastNotifier _toasts;
    private readonly Func<Settings> _settings;
    private readonly IStrings _strings;
    private bool _warnedAboutBluetooth;
    private bool _disposed;

    /// <param name="settings">The current settings, read at each lock.</param>
    public LockNotifier(IBluetoothStatus bluetooth, IToastNotifier toasts, Func<Settings> settings, IStrings strings)
    {
        _bluetooth = bluetooth ?? throw new ArgumentNullException(nameof(bluetooth));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _strings = strings ?? throw new ArgumentNullException(nameof(strings));

        _bluetooth.BluetoothAvailabilityChanged += OnBluetoothAvailabilityChanged;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _bluetooth.BluetoothAvailabilityChanged -= OnBluetoothAvailabilityChanged;
    }

    public void AutomaticallyLocked(AwayAction locked)
    {
        if (!_settings().NotifyOnLock)
            return;
        var title = locked.Reason == AwayReason.Away ? _strings[Text.NotificationDeviceAway] : _strings[Text.NotificationLostSignal];
#pragma warning disable IDE0055 // aligned by hand
        var text = (locked.IsSimulated, locked.Outcome) switch
        {
            (true,  AwayOutcome.DisplayOff) => _strings[Text.DryRunDisplayOff],
            (true,  _)                      => _strings[Text.DryRunLocked],
            (false, AwayOutcome.DisplayOff) => _strings[Text.NotificationDisplayOff],
            (false, _)                      => _strings[Text.NotificationLocked],
        };
#pragma warning restore IDE0055
        _toasts.Show(LockTag, title, text);
    }

    // It says that the PC has been locked, which turned out not to be so.
    public void LockDelayed(DelayedAwayAction delayed)
    {
        if (delayed.Cause == LockDelay.Unfinished)
            _toasts.Remove(LockTag);
    }

    // As on macOS: the notification is only about the time away.
    public void UserReturned(PresenceUpdate update, AwayAction left, bool wokeDisplay) => _toasts.Remove(LockTag);

    private void OnBluetoothAvailabilityChanged(object? sender, EventArgs e)
    {
        if (_bluetooth.IsBluetoothAvailable)
        {
            _toasts.Remove(BluetoothTag);
            return;
        }
        if (_warnedAboutBluetooth)
            return;
        _warnedAboutBluetooth = true;
        _toasts.Show(BluetoothTag, _strings[Text.BluetoothOffTitle], _strings[Text.BluetoothPowerWarn]);
    }

    /// <summary>macOS <c>fetchPassword(warn: true)</c>: "Password is not set.", removed once the PC is unlocked.</summary>
    public void PasswordMissing() =>
        _toasts.Show(PasswordTag, AppInfo.Name, _strings[Text.PasswordNotSet]);

    public void PasswordRejected(UnlockAnswer why) =>
        _toasts.Show(PasswordTag, AppInfo.Name, _strings[Text.PasswordRejected]);

    public void Unlocked(UnlockRequest request) => _toasts.Remove(PasswordTag);

    public void UnlockedManually() => _toasts.Remove(PasswordTag);
}
