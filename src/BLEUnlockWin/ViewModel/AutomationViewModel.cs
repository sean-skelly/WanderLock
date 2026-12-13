using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using CommunityToolkit.Mvvm.ComponentModel;
using BLEUnlockWin.Localization;

namespace BLEUnlockWin.ViewModel;

/// <summary>
/// Automation status for the main window: whether locking is real or a dry run,
/// the current presence state, and the last action the engine took.
/// </summary>
public sealed class AutomationViewModel : ObservableObject, IDisposable
{
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly DeviceViewModel _devices;
    private readonly IStrings _strings;
    private UnlockStrategy? _lastStrategy;
    private string _presenceText = "";
    private string _signalText = "";
    private string _lastActionText = "";
    private readonly Func<DateTime> _clock;
    private readonly IUnlockEvents? _unlock;
    private (DateTime At, string What, string Why)? _lastLock;
    private string _lastLockText = "";

    /// <param name="clock">Local wall-clock time, for the last lock's time (default <see cref="DateTime.Now"/>).</param>
    public AutomationViewModel(ProximityMonitor monitor, ProximityAutomationEngine engine, IWorkstation workstation,
        DeviceViewModel devices, IStrings strings, Func<DateTime>? clock = null, IUnlockEvents? unlock = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        ArgumentNullException.ThrowIfNull(workstation);
        _devices = devices ?? throw new ArgumentNullException(nameof(devices));
        _strings = strings ?? throw new ArgumentNullException(nameof(strings));
        _clock = clock ?? (() => DateTime.Now);

        IsDryRun = workstation.IsSimulated;
        _monitor.PresenceUpdated += OnPresenceUpdated;
        _engine.AutomaticallyLocked += OnAutomaticallyLocked;
        _engine.UserReturned += OnUserReturned;
        _unlock = unlock;
        if (_unlock != null)
            _unlock.UnlockRequested += OnUnlockRequested;
        Refresh();
    }

    /// <summary>True while Bluetooth is simulated: actions are reported, not performed.</summary>
    public bool IsDryRun { get; }

    public string ModeText => IsDryRun
        ? _strings.T("mode_dry_run")
        : _strings.T("mode_active");

    public string PresenceText
    {
        get => _presenceText;
        private set => SetProperty(ref _presenceText, value);
    }

    /// <summary>The strongest smoothed reading among monitored devices: what the thresholds compare against.</summary>
    public string SignalText
    {
        get => _signalText;
        private set => SetProperty(ref _signalText, value);
    }

    public string LastActionText
    {
        get => _lastActionText;
        private set => SetProperty(ref _lastActionText, value);
    }

    /// <summary>
    /// When and why the PC was last locked (or the display turned off), kept after the user returns, so an
    /// unexpected lock can be explained afterwards. Empty until the first automatic lock.
    /// </summary>
    public string LastLockText
    {
        get => _lastLockText;
        private set => SetProperty(ref _lastLockText, value);
    }

    /// <summary>
    /// Re-read the presence state. Changes to the monitored set don't always raise a presence update,
    /// so the app calls this on each tick.
    /// </summary>
    public void Refresh()
    {
        PresenceText = _monitor.MonitoredDevices.Count == 0 ? _strings.T("presence_none")
            : _monitor.IsSuspended ? _strings.T("presence_paused_detail")
            : _monitor.ShouldLock ? _strings.T("presence_away")
            : _monitor.Presence ? _strings.T("presence_present")
            : _strings.T("presence_not_all_devices");
        SignalText = _monitor.BestRssi is { } rssi ? _strings.T("signal_smoothed", rssi) : _strings.T("signal_none");
        if (_lastLock is { } last)
        {
            // The time alone while it is today, with the date once it isn't.
            var at = last.At.Date == _clock().Date ? last.At.ToString("t") : last.At.ToString("g");
            LastLockText = $"{last.What}: {at}, {last.Why}";
        }
    }

    public void Dispose()
    {
        _monitor.PresenceUpdated -= OnPresenceUpdated;
        _engine.AutomaticallyLocked -= OnAutomaticallyLocked;
        _engine.UserReturned -= OnUserReturned;
        if (_unlock != null)
            _unlock.UnlockRequested -= OnUnlockRequested;
    }

    private void OnPresenceUpdated(object? sender, PresenceUpdate update) => Refresh();

    private void OnUnlockRequested(object? sender, UnlockRequestEventArgs e) =>
        LastActionText = e.IsSimulated
            ? _strings.T("action_would_unlock", DeviceName(e.Device))
            : _strings.T("action_unlock_requested", DeviceName(e.Device));

    private void OnAutomaticallyLocked(object? sender, AutomaticLockEventArgs e)
    {
        _lastStrategy = e.Strategy;
        var action = (e.Strategy, IsDryRun) switch
        {
            (UnlockStrategy.BlankScreen, true) => _strings.T("action_would_turn_off_display"),
            (UnlockStrategy.BlankScreen, false) => _strings.T("action_turned_off_display"),
            (_, true) => _strings.T("action_would_lock"),
            _ => _strings.T("action_locked"),
        };
        var rssi = e.Rssi is { } value ? $", {value} dBm" : "";
        LastActionText = $"{action} ({ReasonText(e.Reason)}: {DeviceName(e.Device)}{rssi})";

        var what = e.Strategy == UnlockStrategy.BlankScreen ? _strings.T("display_last_turned_off") : _strings.T("last_lock");
        var dryRun = IsDryRun ? $" ({_strings.T("dry_run_tag")})" : "";
        // The time is added in Refresh, which also adds the date once the lock is from an earlier day.
        _lastLock = (_clock(), $"{what}{dryRun}", $"{ReasonText(e.Reason)} ({DeviceName(e.Device)}{rssi})");
        Refresh();
    }

    private void OnUserReturned(object? sender, PresenceUpdate update)
    {
        var device = DeviceName(update.Device);
        LastActionText = _lastStrategy == UnlockStrategy.BlankScreen
            ? (IsDryRun ? _strings.T("would_wake_display", device) : _strings.T("woke_display", device))
            : _strings.T("returned", device);
        _lastStrategy = null;
    }

    private string ReasonText(ProximityLockReason reason) =>
        reason == ProximityLockReason.Away ? _strings.T("reason_away") : _strings.T("reason_lost");

    // The status window's list, if it has scanned; otherwise the name Bluetooth has heard this session.
    private string DeviceName(Guid? id) =>
        id is not { } uuid ? _strings.T("unknown_device")
            : _devices.Devices.FirstOrDefault(d => d.Uuid == uuid) is { } device ? device.ToString()
            : _devices.GetDeviceName(uuid) ?? _strings.T("unknown_device");
}
