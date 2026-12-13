using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using BLEUnlockWin.Model.Proximity;

namespace BLEUnlockWin.Model.Services;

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
public sealed class EventScript : IDisposable
{
    /// <summary>Windows PowerShell by full path: a powershell.exe next to the app or in the current folder must never run instead.</summary>
    public static readonly string PowerShellPath =
        Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    private readonly ProximityAutomationEngine _engine;
    private readonly ProximityMonitor _monitor;
    private readonly IBleService _ble;
    private readonly IProcessLauncher _launcher;
    private readonly string _scriptPath;
    private readonly IUnlockEvents? _unlock;
    private bool _disposed;

    /// <summary><c>%APPDATA%\BLEUnlockWin\event.ps1</c>, next to the settings file.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BLEUnlockWin", "event.ps1");

    public EventScript(ProximityAutomationEngine engine, ProximityMonitor monitor, IBleService ble,
        IProcessLauncher launcher, string scriptPath, IUnlockEvents? unlock = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _ble = ble ?? throw new ArgumentNullException(nameof(ble));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _scriptPath = scriptPath ?? throw new ArgumentNullException(nameof(scriptPath));
        _engine.AutomaticallyLocked += OnAutomaticallyLocked;
        _unlock = unlock;
        if (_unlock != null)
        {
            _unlock.Unlocked += OnUnlocked;
            _unlock.Intruded += OnIntruded;
        }
    }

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
        if (deviceName != null || deviceId != null)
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

        var name = device is { } id ? _ble.GetDeviceName(id) ?? id.ToString() : null;
        var address = device is { } id2 ? _ble.GetDeviceAddress(id2) ?? id2.ToString() : null;
        var args = new List<string>
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", _scriptPath,
        };
        args.AddRange(BuildArguments(eventName, _monitor.BestRssi, name, address, deviceRssi));

        try
        {
            _launcher.Start(PowerShellPath, args);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            Debug.WriteLine($"[Script] Could not run {_scriptPath}: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _engine.AutomaticallyLocked -= OnAutomaticallyLocked;
        if (_unlock != null)
        {
            _unlock.Unlocked -= OnUnlocked;
            _unlock.Intruded -= OnIntruded;
        }
    }

    private void OnAutomaticallyLocked(object? sender, AutomaticLockEventArgs e)
    {
        if (e.IsSimulated)
            return;
        Run(e.Reason == ProximityLockReason.Away ? "away" : "lost", e.Device, e.Rssi);
    }

    private void OnUnlocked(object? sender, UnlockRequestEventArgs e)
    {
        if (!e.IsSimulated)
            Run("unlocked", e.Device, e.Rssi);
    }

    private void OnIntruded(object? sender, EventArgs e) => Run("intruded");
}
