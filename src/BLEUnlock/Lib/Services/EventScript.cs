using System.ComponentModel;

namespace BLEUnlock.Services;

/// <summary>
/// Starts a process without waiting for it.
/// </summary>
public interface IProcessLauncher
{
    void Start(string fileName, IReadOnlyList<string> arguments);
}

/// <summary>
/// Runs the user's event script (macOS "Run script on lock/unlock", AppDelegate.runScript): a PowerShell
/// script at <see cref="DefaultPath"/> (PLAN §6 decision 2), called with the macOS event names
/// (<c>away</c>, <c>lost</c>, and from Phase 11 <c>unlocked</c> and <c>intruded</c>) and argument order.
/// </summary>
public sealed class EventScript(ProximityMonitor monitor, IDeviceDirectory devices, IProcessLauncher launcher, string scriptPath,
    ILog log) : IAutomationReaction
{
    /// <summary>Windows PowerShell by full path: a powershell.exe next to the app or in the current folder must never run instead.</summary>
    public static readonly string PowerShellPath =
        Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    private readonly ProximityMonitor _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
    private readonly IDeviceDirectory _devices = devices ?? throw new ArgumentNullException(nameof(devices));
    private readonly IProcessLauncher _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
    private readonly string _scriptPath = scriptPath ?? throw new ArgumentNullException(nameof(scriptPath));
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));

    /// <summary><c>%APPDATA%\BLEUnlockWin\event.ps1</c>, next to the settings file.</summary>
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BLEUnlockWin", "event.ps1");


    /// <summary>
    /// The script's arguments, as in the macOS README: <c>$1</c> event; <c>$2</c> the strongest smoothed RSSI
    /// among monitored devices; <c>$3</c> device name, <c>$4</c> its address (or ID), <c>$5</c> its RSSI.
    /// <c>$2</c> is an empty string when missing but a device follows, so positions stay fixed; <c>$3</c>–<c>$5</c>
    /// are left out when no device triggered the event.
    /// </summary>
    public static IReadOnlyList<string> BuildArguments(string eventName, int? aggregateRssi, string? deviceName,
        string? deviceId, int? deviceRssi)
    {
        var args = new List<string> { eventName };
        if (aggregateRssi is { } rssi)
            args.Add(rssi.ToString());
        if (deviceName is not null || deviceId is not null)
        {
            if (aggregateRssi is null)
                args.Add("");
            args.Add(deviceName ?? "");
            args.Add(deviceId ?? "");
            args.Add(deviceRssi?.ToString() ?? "");
        }
        return args;
    }

    /// <summary>
    /// Run the script for an event, if it exists. Failures are only logged: a script must never disturb locking.
    /// </summary>
    public void Run(string eventName, Guid? device = null, int? deviceRssi = null)
    {
        if (!File.Exists(_scriptPath))
            return;

        var name = device is { } id ? _devices.GetDeviceName(id) ?? id.ToString() : null;
        var address = device is { } id2 ? _devices.GetDeviceAddress(id2) ?? id2.ToString() : null;
        var args = new List<string>
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", _scriptPath,
        };
        args.AddRange(BuildArguments(eventName, _monitor.BestRssi, name, address, deviceRssi));

        try
        {
            _launcher.Start(PowerShellPath, args);
            _log.Info($"Started the event script: {eventName}");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            _log.Problem("The event script can't be started", ex);
        }
    }

    public void AutomaticallyLocked(AwayAction locked)
    {
        if (locked.IsSimulated)
            return;
        Run(locked.Reason == AwayReason.Away ? "away" : "lost", locked.Device, locked.Rssi);
    }

    public void Unlocked(UnlockRequest request)
    {
        if (!request.IsSimulated)
            Run("unlocked", request.Device, request.Rssi);
    }

    public void Intruded() => Run("intruded");
}
