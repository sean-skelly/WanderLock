using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BLEUnlock.Windows;

/// <summary>
/// Display on/off from Windows' console display state (<c>GUID_CONSOLE_DISPLAY_STATE</c>, delivered as
/// <c>WM_POWERBROADCAST</c> to a hidden message-only window on the creating thread, the UI thread in the app),
/// like the macOS displayDidSleep / displayDidWake notifications.
/// </summary>
public sealed partial class WindowsDisplayEvents : IDisplayEvents, IDisposable
{
    private const int WM_POWERBROADCAST = 0x0218;
    private const int PBT_POWERSETTINGCHANGE = 0x8013;
    private static Guid ConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

    private readonly ILog _log;
    private readonly SingleListener<Action> _listener = new();
    private readonly MessageWindow? _window;
    private readonly nint _registration;
    private bool _disposed;

    /// <param name="log">Told when the display goes off or comes on.</param>
    /// <param name="listen">False for tests: no window, states come only from <see cref="HandleDisplayState"/>.</param>
    public WindowsDisplayEvents(ILog log, bool listen = true)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        if (!listen)
            return;
        _window = new MessageWindow(this);
        // Windows sends the current state right away, then each change.
        _registration = RegisterPowerSettingNotification(_window.Handle, ref ConsoleDisplayState, 0);
    }

    public bool IsDisplayOn { get; private set; } = true;

    public IDisposable Listen(Action displayOn) => _listener.Listen(displayOn);

    /// <summary>Apply a console display state: 0 off, 1 on, 2 dimmed (on).</summary>
    public void HandleDisplayState(uint state)
    {
        var on = state != 0;
        if (on == IsDisplayOn)
            return;
        IsDisplayOn = on;
        _log.Info($"Windows reports the display {(on ? "on" : "off")}");
        if (on)
            _listener.Current?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_registration != 0)
            UnregisterPowerSettingNotification(_registration);
        _window?.DestroyHandle();
    }

    private sealed class MessageWindow : NativeWindow
    {
        private readonly WindowsDisplayEvents _owner;

        public MessageWindow(WindowsDisplayEvents owner)
        {
            _owner = owner;
            CreateHandle(new CreateParams { Caption = "BLEUnlockWin.Display", Parent = new nint(-3) }); // HWND_MESSAGE
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_POWERBROADCAST && m.WParam == PBT_POWERSETTINGCHANGE && m.LParam != 0)
            {
                var setting = Marshal.PtrToStructure<PowerBroadcastSetting>(m.LParam);
                if (setting.PowerSetting == ConsoleDisplayState && setting.DataLength >= 4)
                    _owner.HandleDisplayState(setting.Data);
            }
            base.WndProc(ref m);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerBroadcastSetting
    {
        public Guid PowerSetting;
        public uint DataLength;
        public uint Data; // the first DWORD of the data
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint RegisterPowerSettingNotification(nint hRecipient, ref Guid powerSettingGuid, int flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterPowerSettingNotification(nint handle);
}

