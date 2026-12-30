using System.Drawing;
using System.Windows.Forms;

namespace WanderLock.Wpf.View;

/// <summary>
/// Turns the view model's menu entries (<see cref="TrayMenuItem"/>) into WinForms menu items, and brings an
/// open menu up to date in place, so it stays open while it changes (as the macOS menu updates live).
/// </summary>
/// <param name="failed">Reports an entry's action that failed: the tray has no message loop to catch it.</param>
/// <param name="clicked">Called after each entry's action, whether it worked or not.</param>
public sealed class TrayMenuBuilder(Action<Exception> failed, Action clicked)
{
    private readonly Action<Exception> _failed = failed ?? throw new ArgumentNullException(nameof(failed));
    private readonly Action _clicked = clicked ?? throw new ArgumentNullException(nameof(clicked));

    /// <summary>Build a menu level afresh, in the view model's order. Used as the menu opens.</summary>
    public void Rebuild(ToolStripItemCollection target, IReadOnlyList<TrayMenuItem> items)
    {
        var old = target.Cast<ToolStripItem>().ToList();
        target.Clear();
        foreach (var item in old)
            item.Dispose();
        foreach (var item in items)
            target.Add(Create(item));
    }

    /// <summary>
    /// Bring an open menu level up to date without closing it: entries are matched by key and updated in
    /// place, keeping their positions (<see cref="TrayMenuReconciler"/>); submenus are updated recursively,
    /// so an open submenu stays open.
    /// </summary>
    public void Reconcile(ToolStripItemCollection target, IReadOnlyList<TrayMenuItem> desired)
    {
        var shown = target.Cast<ToolStripItem>().ToList();
        var order = TrayMenuReconciler.Order([.. shown.Select(KeyOf)], desired);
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

    public ToolStripItem Create(TrayMenuItem item)
    {
        if (item.IsSeparator)
            return new ToolStripSeparator { Tag = item };

        var menuItem = new ToolStripMenuItem();
        Update(menuItem, item);
        if (item.Children.Count == 0)
            menuItem.Click += (sender, _) => Run((TrayMenuItem)((ToolStripItem)sender!).Tag!);
        else
            KeepOpenForCheckboxes(menuItem.DropDown);
        return menuItem;
    }

    /// <summary>Stay open after a click on an entry that asks for it (<see cref="TrayMenuItem.StaysOpen"/>).</summary>
    private static void KeepOpenForCheckboxes(ToolStripDropDown menu)
    {
        var staysOpen = false;
        // Raised just before the menu closes for that click.
        menu.ItemClicked += (_, e) => staysOpen = e.ClickedItem?.Tag is TrayMenuItem { StaysOpen: true };
        menu.Closing += (_, e) =>
        {
            if (staysOpen && e.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
                e.Cancel = true; // the menus above it stay open with it
        };
    }

    private static string KeyOf(ToolStripItem item) => ((TrayMenuItem)item.Tag!).Key;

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
            _failed(ex);
        }
        _clicked();
    }
}
