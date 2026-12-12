using BLEUnlockWin.ViewModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BLEUnlockWin;

/// <summary>
/// The notification-area icon and its menu (WinForms <see cref="NotifyIcon"/>, PLAN §4 Risk 2). A thin view:
/// all content comes from <see cref="TrayMenuViewModel"/>, and the menu is rebuilt each time it opens.
/// Left or right click opens the menu, as clicking the macOS menu bar item does.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly TrayMenuViewModel _viewModel;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Dictionary<TrayIconState, Icon> _icons;
    // Polls Shift while the menu is open: a menu gets no key events for a modifier key alone.
    private readonly System.Windows.Forms.Timer _shiftTimer = new() { Interval = 100 };
    private TrayIconState? _shownState;
    private bool _disposed;

    public TrayIcon(TrayMenuViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _icons = Enum.GetValues<TrayIconState>().ToDictionary(state => state, CreateIcon);

        _menu = new ContextMenuStrip { ShowItemToolTips = true };
        _menu.Items.Add("…"); // an empty menu never raises Opening
        _menu.Opening += (_, e) =>
        {
            _viewModel.ShowDeviceDetails = IsShiftDown;
            Rebuild();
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
            Reconcile(_menu.Items, _viewModel.BuildMenu());
        };

        _notifyIcon = new NotifyIcon { ContextMenuStrip = _menu };
        _notifyIcon.MouseUp += OnMouseUp;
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
            Reconcile(_menu.Items, _viewModel.BuildMenu());

        var state = _viewModel.IconState;
        if (state != _shownState)
        {
            _notifyIcon.Icon = _icons[state];
            _shownState = state;
        }

        var tip = _viewModel.ToolTip;
        if (_notifyIcon.Text != tip)
            _notifyIcon.Text = tip;
    }

    /// <summary>Show a notification from the icon, e.g. to point first-time users at the tray.</summary>
    public void ShowHint(string title, string text) =>
        _notifyIcon.ShowBalloonTip(5000, title, text, ToolTipIcon.Info);

    /// <summary>A balloon tip: the fallback when Windows toasts fail (a balloon can't be withdrawn).</summary>
    public void Notify(string title, string text)
    {
        if (!_disposed)
            _notifyIcon.ShowBalloonTip(5000, title, text, ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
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

    /// <summary>Build the menu afresh, in the view model's order. Called as the menu opens.</summary>
    private void Rebuild()
    {
        var old = _menu.Items.Cast<ToolStripItem>().ToList();
        _menu.Items.Clear();
        foreach (var item in old)
            item.Dispose();
        foreach (var item in _viewModel.BuildMenu())
            _menu.Items.Add(Create(item));
    }

    /// <summary>
    /// Bring an open menu level up to date without closing it: entries are matched by key and updated in
    /// place, keeping their positions (<see cref="TrayMenuReconciler"/>); submenus are updated recursively,
    /// so an open submenu stays open.
    /// </summary>
    private void Reconcile(ToolStripItemCollection target, IReadOnlyList<TrayMenuItem> desired)
    {
        var shown = target.Cast<ToolStripItem>().ToList();
        var order = TrayMenuReconciler.Order(shown.Select(KeyOf).ToList(), desired);
        var wanted = order.Select(item => item.Key).ToHashSet();

        foreach (var item in shown.Where(item => !wanted.Contains(KeyOf(item))))
        {
            target.Remove(item);
            item.Dispose();
        }

        var byKey = target.Cast<ToolStripItem>().ToDictionary(KeyOf);
        for (var index = 0; index < order.Count; index++)
        {
            var item = order[index];
            if (byKey.TryGetValue(item.Key, out var existing))
                Update(existing, item);
            else
                target.Insert(index, Create(item));
        }
    }

    private static string KeyOf(ToolStripItem item) => ((TrayMenuItem)item.Tag!).Key;

    private ToolStripItem Create(TrayMenuItem item)
    {
        if (item.IsSeparator)
            return new ToolStripSeparator { Tag = item };

        var menuItem = new ToolStripMenuItem();
        Update(menuItem, item);
        if (item.Children.Count == 0)
            menuItem.Click += (sender, _) => Run((TrayMenuItem)((ToolStripItem)sender!).Tag!);
        return menuItem;
    }

    private void Update(ToolStripItem target, TrayMenuItem item)
    {
        // The click handler reads the current entry from Tag, so it always runs the latest action.
        target.Tag = item;
        if (target is not ToolStripMenuItem menuItem)
            return;

        // '&' marks a keyboard mnemonic in menus; device names must show it literally.
        var text = item.Text.Replace("&", "&&");
        if (menuItem.Text != text)
            menuItem.Text = text;
        if (menuItem.Enabled != item.IsEnabled)
            menuItem.Enabled = item.IsEnabled;
        if (menuItem.Checked != item.IsChecked)
            menuItem.Checked = item.IsChecked;
        if (menuItem.ToolTipText != item.ToolTip)
            menuItem.ToolTipText = item.ToolTip;
        // Disabled entries are drawn grey by the menu itself; dimmed ones are grey but still selectable.
        var color = item.IsDimmed ? SystemColors.GrayText : SystemColors.MenuText;
        if (menuItem.ForeColor != color)
            menuItem.ForeColor = color;

        if (item.Children.Count > 0)
        {
            if (menuItem.DropDownItems.Count == 0)
            {
                foreach (var child in item.Children)
                    menuItem.DropDownItems.Add(Create(child));
            }
            else
            {
                Reconcile(menuItem.DropDownItems, item.Children);
            }
        }
    }

    private void Run(TrayMenuItem item)
    {
        try
        {
            item.Invoke();
        }
        catch (Exception ex)
        {
            // There's no WinForms message loop to catch this; keep the tray app alive and report it.
            System.Windows.MessageBox.Show(ex.Message, "BLE Unlock Win", System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
        }
        Refresh();
    }

    /// <summary>
    /// A simple drawn icon per state: green (present), orange (away), grey (idle), grey ring (paused).
    /// </summary>
    private static Icon CreateIcon(TrayIconState state)
    {
        var size = SystemInformation.SmallIconSize;
        using var bitmap = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var inset = Math.Max(1, size.Width / 8);
            var bounds = new Rectangle(inset, inset, size.Width - 2 * inset - 1, size.Height - 2 * inset - 1);
            var color = state switch
            {
                TrayIconState.Present => Color.FromArgb(46, 139, 87),
                TrayIconState.Away => Color.FromArgb(230, 126, 34),
                _ => Color.FromArgb(128, 128, 128),
            };

            if (state == TrayIconState.Paused)
            {
                using var pen = new Pen(color, Math.Max(2, size.Width / 8f));
                g.DrawEllipse(pen, bounds);
            }
            else
            {
                using var brush = new SolidBrush(color);
                g.FillEllipse(brush, bounds);
                var dot = bounds.Width / 3;
                using var white = new SolidBrush(Color.White);
                g.FillEllipse(white, bounds.X + (bounds.Width - dot) / 2, bounds.Y + (bounds.Height - dot) / 2, dot, dot);
            }
        }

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

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint handle);
}
