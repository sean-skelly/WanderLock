namespace WanderLock.Services;

/// <summary>
/// What the app does once a second, in this order: Bluetooth and the locking (<see cref="ProximityAutomationHost"/>),
/// the unlocking, and last what the user sees. A step that fails doesn't keep the others from running
/// (<see cref="StepRunner"/>).
/// </summary>
/// <remarks>The front end calls <see cref="Tick"/> from a timer on its UI thread, as everything here is single-threaded.</remarks>
/// <param name="refreshStatus">Updates the texts about the last lock and unlock. Before the icon, whose menu shows them.</param>
/// <param name="refreshIcon">Updates the icon, its tooltip and the open menu.</param>
/// <param name="log">Told about a step that failed.</param>
public sealed class AutomationTick(ProximityAutomationHost host, IdentifyLog identifyLog, ProximityUnlocker unlocker,
    Action refreshStatus, Action refreshIcon, ILog log)
{
    private readonly ProximityAutomationHost _host = host ?? throw new ArgumentNullException(nameof(host));
    private readonly IdentifyLog _identifyLog = identifyLog ?? throw new ArgumentNullException(nameof(identifyLog));
    private readonly ProximityUnlocker _unlocker = unlocker ?? throw new ArgumentNullException(nameof(unlocker));
    private readonly Action _refreshStatus = refreshStatus ?? throw new ArgumentNullException(nameof(refreshStatus));
    private readonly Action _refreshIcon = refreshIcon ?? throw new ArgumentNullException(nameof(refreshIcon));
    private readonly StepRunner _steps = new(log);

    /// <summary>Once a second.</summary>
    public void Tick()
    {
        _host.Tick();
        _steps.Run("Logging whether Identify is available", _identifyLog.Tick);
        _steps.Run("Unlocking", _unlocker.Tick);
        _steps.Run("Updating the status", _refreshStatus);
        _steps.Run("Updating the icon", _refreshIcon);
    }
}
