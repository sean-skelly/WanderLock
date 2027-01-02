using Microsoft.Win32;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WanderLock.Wpf.View;

/// <summary>
/// The notification-area icon and its menu (WinForms <see cref="NotifyIcon"/>, DECISIONS.md 7). A thin view:
/// all content comes from <see cref="TrayMenuViewModel"/>, turned into menu items by <see cref="TrayMenuBuilder"/>,
/// and the menu is rebuilt each time it opens. Left or right click opens the menu, as clicking the macOS menu
/// bar item does.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "The real notification-area icon, its images and the Shift-key timer; the menu items come from TrayMenuBuilder, which is tested")]
public sealed partial class TrayIcon : IDisposable
{
    private readonly TrayMenuViewModel _viewModel;
    private readonly TrayToolTip _toolTip;
    private readonly ILog _log;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly TrayMenuBuilder _builder;
    private Dictionary<TrayIconState, Icon> _icons;
    private bool _lightTaskbar;
    // Polls Shift while the menu is open: a menu gets no key events for a modifier key alone.
    private readonly System.Windows.Forms.Timer _shiftTimer = new() { Interval = 100 };
    private TrayIconState? _shownState;
    private Action? _balloonClicked;
    private bool _disposed;

    public TrayIcon(TrayMenuViewModel viewModel, TrayToolTip toolTip, ILog log)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _toolTip = toolTip ?? throw new ArgumentNullException(nameof(toolTip));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _lightTaskbar = IsLightTaskbar();
        _icons = CreateIcons(_lightTaskbar);
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _builder = new TrayMenuBuilder(OnFailed, Refresh);
        _menu = new ContextMenuStrip { ShowItemToolTips = true };
        _menu.Items.Add("…"); // an empty menu never raises Opening
        _menu.Opening += (_, e) =>
        {
            _viewModel.ShowDeviceDetails = IsShiftDown;
            _builder.Rebuild(_menu.Items, _viewModel.BuildMenu());
            e.Cancel = false;
        };
        _menu.Opened += (_, _) => _shiftTimer.Start();
        _menu.Closed += (_, _) => _shiftTimer.Stop();
        _shiftTimer.Tick += (_, _) =>
        {
            // As holding the option key does on macOS: show device addresses and IDs while Shift is down.
            if (_viewModel.ShowDeviceDetails == IsShiftDown)
                return;
            _viewModel.ShowDeviceDetails = IsShiftDown;
            _builder.Reconcile(_menu.Items, _viewModel.BuildMenu());
        };

        _notifyIcon = new NotifyIcon { ContextMenuStrip = _menu };
        _notifyIcon.MouseUp += OnMouseUp;
        _notifyIcon.BalloonTipClicked += (_, _) => _balloonClicked?.Invoke();
        Refresh();
        _notifyIcon.Visible = true;
    }

    /// <summary>
    /// Update the icon and tooltip, and the menu in place while it is open (as the macOS menu updates live).
    /// Called once a second.
    /// </summary>
    public void Refresh()
    {
        if (_disposed)
            return;

        if (_menu.Visible)
            _builder.Reconcile(_menu.Items, _viewModel.BuildMenu());

        var state = _viewModel.Status.IconState;
        if (state != _shownState)
        {
            _notifyIcon.Icon = _icons[state];
            _shownState = state;
        }

        var tip = _toolTip.Refresh();
        if (_notifyIcon.Text != tip)
            _notifyIcon.Text = tip;
    }

    /// <summary>Show a notification from the icon, e.g. to point first-time users at the tray.</summary>
    public void ShowHint(string title, string text) => Notify(title, text, clicked: null);

    /// <summary>A balloon tip: the fallback when Windows toasts fail (a balloon can't be withdrawn).</summary>
    /// <param name="clicked">Called when it is clicked; null to do nothing then.</param>
    public void Notify(string title, string text, Action? clicked)
    {
        if (_disposed)
            return;
        _balloonClicked = clicked;
        _notifyIcon.ShowBalloonTip(5000, title, text, ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _shiftTimer.Dispose();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        foreach (var icon in _icons.Values)
            icon.Dispose();
    }

    private void OnMouseUp(object? sender, MouseEventArgs e)
    {
        // Right click opens the menu by itself. For left click, NotifyIcon's own (non-public) ShowContextMenu
        // positions the menu and makes it close properly when clicking elsewhere.
        if (e.Button == MouseButtons.Left)
        {
            typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.Invoke(_notifyIcon, null);
        }
    }

    private static bool IsShiftDown => (Control.ModifierKeys & Keys.Shift) != 0;

    // There's no WinForms message loop to catch a failed menu action; keep the tray app alive and report it.
    private void OnFailed(Exception error)
    {
        _log.UnexpectedError("A menu entry failed", error);
        System.Windows.MessageBox.Show(error.Message, AppInfo.Name, System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Error);
    }

    /// <summary>The macOS padlocks (filled while the device is close), in the taskbar's colour.</summary>
    private static Dictionary<TrayIconState, Icon> CreateIcons(bool lightTaskbar) =>
        Enum.GetValues<TrayIconState>().ToDictionary(state => state, state => CreateIcon(state, lightTaskbar));

    private static Icon CreateIcon(TrayIconState state, bool lightTaskbar)
    {
        using var bitmap = AppIcons.RenderTray(state, SystemInformation.SmallIconSize.Width, lightTaskbar);
        var handle = bitmap.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static bool IsLightTaskbar()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return AppIcons.IsLightTaskbar(key?.GetValue("SystemUsesLightTheme"));
    }

    /// <summary>Redraw the icons when the taskbar switches between light and dark.</summary>
    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        var light = IsLightTaskbar();
        if (_disposed || light == _lightTaskbar)
            return;
        var old = _icons;
        _lightTaskbar = light;
        _icons = CreateIcons(light);
        _shownState = null;
        Refresh();
        foreach (var icon in old.Values)
            icon.Dispose();
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint handle);
}
