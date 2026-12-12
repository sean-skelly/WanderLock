using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Platform;
using CommunityToolkit.Mvvm.ComponentModel;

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
    private UnlockStrategy? _lastStrategy;
    private string _presenceText = "";
    private string _signalText = "";
    private string _lastActionText = "";
    private readonly Func<DateTime> _clock;
    private (DateTime At, string What, string Why)? _lastLock;
    private string _lastLockText = "";

    /// <param name="clock">Local wall-clock time, for the last lock's time (default <see cref="DateTime.Now"/>).</param>
    public AutomationViewModel(ProximityMonitor monitor, ProximityAutomationEngine engine, IWorkstation workstation,
        DeviceViewModel devices, Func<DateTime>? clock = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        ArgumentNullException.ThrowIfNull(workstation);
        _devices = devices ?? throw new ArgumentNullException(nameof(devices));
        _clock = clock ?? (() => DateTime.Now);

        IsDryRun = workstation is DryRunWorkstation;
        _monitor.PresenceUpdated += OnPresenceUpdated;
        _engine.AutomaticallyLocked += OnAutomaticallyLocked;
        _engine.UserReturned += OnUserReturned;
        Refresh();
    }

    /// <summary>True while Bluetooth is simulated: actions are reported, not performed.</summary>
    public bool IsDryRun { get; }

    public string ModeText => IsDryRun
        ? "Dry run: lock actions are shown here; the PC is never actually locked"
        : "Active";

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
        PresenceText = _monitor.MonitoredDevices.Count == 0 ? "No devices monitored"
            : _monitor.IsSuspended ? "Paused (system asleep or Bluetooth off)"
            : _monitor.ShouldLock ? "Away"
            : _monitor.Presence ? "Present"
            : "Not all devices present";
        SignalText = _monitor.BestRssi is { } rssi ? $"Signal: {rssi} dBm (smoothed)" : "Signal: none";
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
    }

    private void OnPresenceUpdated(object? sender, PresenceUpdate update) => Refresh();

    private void OnAutomaticallyLocked(object? sender, AutomaticLockEventArgs e)
    {
        _lastStrategy = e.Strategy;
        var action = (e.Strategy, IsDryRun) switch
        {
            (UnlockStrategy.BlankScreen, true) => "Would turn the display off",
            (UnlockStrategy.BlankScreen, false) => "Turned the display off",
            (_, true) => "Would lock the PC",
            _ => "Locked the PC",
        };
        var rssi = e.Rssi is { } value ? $", {value} dBm" : "";
        LastActionText = $"{action} ({ReasonText(e.Reason)}: {DeviceName(e.Device)}{rssi})";

        var what = e.Strategy == UnlockStrategy.BlankScreen ? "Display last turned off" : "Last lock";
        var dryRun = IsDryRun ? " (dry run)" : "";
        // The time is added in Refresh, which also adds the date once the lock is from an earlier day.
        _lastLock = (_clock(), $"{what}{dryRun}", $"{ReasonText(e.Reason)} ({DeviceName(e.Device)}{rssi})");
        Refresh();
    }

    private void OnUserReturned(object? sender, PresenceUpdate update)
    {
        var device = DeviceName(update.Device);
        LastActionText = _lastStrategy == UnlockStrategy.BlankScreen
            ? $"{(IsDryRun ? "Would wake" : "Woke")} the display (returned: {device})"
            : $"Returned: {device}";
        _lastStrategy = null;
    }

    private static string ReasonText(ProximityLockReason reason) =>
        reason == ProximityLockReason.Away ? "away" : "lost";

    // The status window's list, if it has scanned; otherwise the name Bluetooth has heard this session.
    private string DeviceName(Guid? id) =>
        id is not { } uuid ? "unknown device"
            : _devices.Devices.FirstOrDefault(d => d.Uuid == uuid) is { } device ? device.ToString()
            : _devices.GetDeviceName(uuid) ?? "unknown device";
}
