using System.Drawing;
using System.Windows.Forms;

namespace WanderLock.Wpf.Test;

/// <summary>
/// The tray menu's WinForms items, made from the view model's entries: what each entry looks like, what a
/// click does, and how an open menu is brought up to date without closing it.
/// </summary>
public sealed class TrayMenuBuilderTests
{
    private readonly List<Exception> _errors = [];
    private int _clicks;
    private readonly TrayMenuBuilder _builder;

    public TrayMenuBuilderTests()
    {
        _builder = new TrayMenuBuilder(_errors.Add, () => _clicks++);
    }

    private ToolStripMenuItem CreateMenuItem(TrayMenuItem item) => Assert.IsType<ToolStripMenuItem>(_builder.Create(item));

    [Fact]
    public void AnAmpersand_IsShownLiterally_NotAsAKeyboardShortcut()
    {
        var item = CreateMenuItem(new TrayMenuItem("Tom & Ann's iPhone"));

        Assert.Equal("Tom && Ann's iPhone", item.Text);
    }

    [Fact]
    public void TheEntrysStateAndToolTip_AreShown()
    {
        var item = CreateMenuItem(new TrayMenuItem("Lock", isEnabled: false, isChecked: true, toolTip: "Why"));

        Assert.False(item.Enabled);
        Assert.True(item.Checked);
        Assert.Equal("Why", item.ToolTipText);
    }

    [Fact]
    public void ADimmedEntry_IsGrey_ButStillClickable()
    {
        var dimmed = CreateMenuItem(new TrayMenuItem("Far away phone", isDimmed: true));
        var normal = CreateMenuItem(new TrayMenuItem("Close phone"));

        Assert.Equal(SystemColors.GrayText, dimmed.ForeColor);
        Assert.True(dimmed.Enabled);
        Assert.Equal(SystemColors.MenuText, normal.ForeColor);
    }

    [Fact]
    public void ASeparator_IsAMenuSeparator()
    {
        Assert.IsType<ToolStripSeparator>(_builder.Create(TrayMenuItem.Separator("s1")));
    }

    [Fact]
    public void ASubmenu_HasItsEntries()
    {
        var item = CreateMenuItem(new TrayMenuItem("When Away", children: [new("Lock"), new("Display")]));

        Assert.Equal(["Lock", "Display"], item.DropDownItems.Cast<ToolStripItem>().Select(child => child.Text));
    }

    [Fact]
    public void AClick_RunsTheEntrysAction_AndThenReportsTheClick()
    {
        var ran = 0;
        var item = CreateMenuItem(new TrayMenuItem("About", () => ran++));

        item.PerformClick();

        Assert.Equal(1, ran);
        Assert.Equal(1, _clicks);
        Assert.Empty(_errors);
    }

    [Fact]
    public void AnActionThatFails_IsReported_AndTheClickStillCounts()
    {
        var item = CreateMenuItem(new TrayMenuItem("Set Password…", () => throw new InvalidOperationException("No store")));

        item.PerformClick();

        Assert.Equal(["No store"], _errors.Select(e => e.Message));
        Assert.Equal(1, _clicks);
    }

    [Fact]
    public void AClick_RunsTheLatestAction_AfterTheMenuWasUpdated()
    {
        var ran = "";
        var strip = new ToolStrip();
        _builder.Rebuild(strip.Items, [new TrayMenuItem("Lock", () => ran = "old")]);

        _builder.Reconcile(strip.Items, [new TrayMenuItem("Lock", () => ran = "new")]);
        strip.Items[0].PerformClick();

        Assert.Equal("new", ran);
    }

    [Fact]
    public void Rebuild_ReplacesEveryItem_InTheViewModelsOrder()
    {
        var strip = new ToolStrip();
        strip.Items.Add("…");

        _builder.Rebuild(strip.Items, [new TrayMenuItem("A"), TrayMenuItem.Separator("s"), new TrayMenuItem("B")]);

        Assert.Equal(["A", "", "B"], strip.Items.Cast<ToolStripItem>().Select(item => item.Text));
        Assert.IsType<ToolStripSeparator>(strip.Items[1]);
    }

    [Fact]
    public void Reconcile_UpdatesEntriesInPlace_RemovesOldOnes_AndInsertsNewOnesWhereTheyBelong()
    {
        var strip = new ToolStrip();
        _builder.Rebuild(strip.Items, [new TrayMenuItem("Status", key: "status"), new TrayMenuItem("Gone"), new TrayMenuItem("Quit")]);
        var status = strip.Items[0];
        var quit = strip.Items[2];

        _builder.Reconcile(strip.Items,
            [new TrayMenuItem("Status: away", key: "status", isChecked: true), new TrayMenuItem("New"), new TrayMenuItem("Quit")]);

        Assert.Equal(["Status: away", "New", "Quit"], strip.Items.Cast<ToolStripItem>().Select(item => item.Text));
        Assert.Same(status, strip.Items[0]);
        Assert.Same(quit, strip.Items[2]);
        Assert.True(((ToolStripMenuItem)status).Checked);
    }

    [Fact]
    public void Reconcile_UpdatesAnOpenSubmenuInPlace()
    {
        var strip = new ToolStrip();
        _builder.Rebuild(strip.Items, [new TrayMenuItem("Devices", children: [new("Phone", key: "phone"), new("Watch")])]);
        var devices = (ToolStripMenuItem)strip.Items[0];
        var phone = devices.DropDownItems[0];

        _builder.Reconcile(strip.Items, [new TrayMenuItem("Devices", children: [new("Phone (-60 dBm)", key: "phone")])]);

        Assert.Same(devices, strip.Items[0]);
        Assert.Same(phone, devices.DropDownItems[0]);
        Assert.Equal(["Phone (-60 dBm)"], devices.DropDownItems.Cast<ToolStripItem>().Select(item => item.Text));
    }


    [Theory]
    [InlineData("Lock", true)] // a checkbox of When Away: several can be ticked in one go
    [InlineData("About", false)]
    [InlineData("Never", false)] // a choice in a submenu of its own closes the menu, next to boxes that don't
    public void AClick_ClosesTheMenu_UnlessTheEntryKeepsItOpen(string clicked, bool staysOpen)
    {
        var (menuOpen, groupOpen) = OnAnStaThread(() =>
        {
            using var menu = new ContextMenuStrip { Opacity = 0 }; // really shown, but not visible
            _builder.Rebuild(menu.Items,
            [
                new TrayMenuItem("When Away", children:
                [
                    new("Lock", staysOpen: true),
                    new("About"),
                    new("Other", children: [new("Never")]),
                ]),
            ]);
            var group = (ToolStripMenuItem)menu.Items[0];
            var other = (ToolStripMenuItem)group.DropDownItems[2];
            group.DropDown.Opacity = other.DropDown.Opacity = 0;
            menu.Show(0, 0);
            group.ShowDropDown();
            if (clicked == "Never")
                other.ShowDropDown();

            ((ToolStripMenuItem)group.DropDownItems[0]).PerformClick(); // an earlier tick must not keep it open later
            group.DropDownItems.Cast<ToolStripItem>().Concat(other.DropDownItems.Cast<ToolStripItem>())
                .Single(i => i.Text == clicked).PerformClick();

            var result = (menu.Visible, group.DropDown.Visible);
            menu.Close();
            return result;
        });

        Assert.Equal((staysOpen, staysOpen), (menuOpen, groupOpen));
        Assert.Equal(2, _clicks);
    }

    /// <summary>Menus are shown on an STA thread, as in the app.</summary>
    private static T OnAnStaThread<T>(Func<T> action)
    {
        var result = default(T);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return failure is null ? result! : throw new InvalidOperationException("Failed on the STA thread", failure);
    }
}
