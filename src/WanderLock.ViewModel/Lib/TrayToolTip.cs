namespace WanderLock.ViewModel;

/// <summary>
/// The tray icon's tooltip over time: <see cref="TrayStatus.ToolTip"/>, but while the PC is locked it stays as it was.
/// Nobody can see it then, and the signal in it would change every few seconds, each time with a message to the taskbar.
/// </summary>
public sealed class TrayToolTip(TrayStatus status, IWorkstation workstation)
{
    private readonly TrayStatus _status = status ?? throw new ArgumentNullException(nameof(status));
    private readonly IWorkstation _workstation = workstation ?? throw new ArgumentNullException(nameof(workstation));
    private string _text = "";

    /// <summary>The text to show now. Call it once a second.</summary>
    public string Refresh()
    {
        if (!_workstation.IsLocked || _text.Length == 0)
            _text = _status.ToolTip;
        return _text;
    }
}
