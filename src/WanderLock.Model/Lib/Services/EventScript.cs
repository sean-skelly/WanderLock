using System.ComponentModel;

namespace WanderLock.Services;

/// <summary>
/// Starts a process without waiting for it.
/// </summary>
public interface IProcessLauncher
{
    void Start(string fileName, IReadOnlyList<string> arguments);
}

/// <summary>
/// How to run the user's event script, which depends on the system (<c>WindowsEventScript</c>).
/// </summary>
/// <param name="ScriptPath">The script; nothing runs while there is no such file.</param>
/// <param name="Program">What to start, by its full path.</param>
/// <param name="Arguments">What it needs before the event's own arguments, the script included.</param>
public sealed record EventScriptCommand(string ScriptPath, string Program, IReadOnlyList<string> Arguments);

/// <summary>
/// Runs the user's event script (macOS "Run script on lock/unlock", AppDelegate.runScript), called with the macOS
/// argument order and event names (<c>away</c>, <c>lost</c>, <c>unlocked</c>), but <c>unlocked-manually</c> instead of
/// <c>intruded</c> (DECISIONS.md 2).
/// </summary>
public sealed class EventScript(ProximityMonitor monitor, IDeviceDirectory devices, IProcessLauncher launcher,
    EventScriptCommand command, ILog log) : IAutomationReaction
{
    private readonly ProximityMonitor _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
    private readonly IDeviceDirectory _devices = devices ?? throw new ArgumentNullException(nameof(devices));
    private readonly IProcessLauncher _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
    private readonly EventScriptCommand _command = command ?? throw new ArgumentNullException(nameof(command));
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));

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
        if (!File.Exists(_command.ScriptPath))
            return;

        var name = device is { } id ? _devices.GetDeviceName(id) ?? id.ToString() : null;
        var address = device is { } id2 ? _devices.GetDeviceAddress(id2) ?? id2.ToString() : null;
        IReadOnlyList<string> args = [.. _command.Arguments, .. BuildArguments(eventName, _monitor.BestRssi, name, address, deviceRssi)];

        try
        {
            _launcher.Start(_command.Program, args);
            _log.Info($"Started the event script: {eventName}");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            _log.Problem("The event script can't be started", ex);
        }
    }

    public void AutomaticallyLocked(AwayAction locked)
    {
        if (locked.IsSimulated || locked.IsRepeat) // the user left once, whatever Windows made of the first lock
            return;
        Run(locked.Reason == AwayReason.Away ? "away" : "lost", locked.Device, locked.Rssi);
    }

    public void Unlocked(UnlockRequest request)
    {
        if (!request.IsSimulated)
            Run("unlocked", request.Device, request.Rssi);
    }

    public void UnlockedManually() => Run("unlocked-manually");
}
