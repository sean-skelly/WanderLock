// Writes docs/images/menu.png, the README's picture of the tray menu: the app's real menu, with When Away open,
// for three made-up devices. Run it again when the menu looks different:
//
//     dotnet run tools/MakeMenuPicture.cs
//
// It locks nothing, and reads neither your settings nor your devices. The picture is drawn at this PC's display
// scale. Use 150% or more: the README shows it smaller than that, so that it is sharp on every display.
//
#:project ../src/WanderLock.Wpf/Lib/WanderLock.Wpf.csproj
#:package Moq@4.21.0
#:property TargetFramework=net11.0-windows10.0.19041.0
#:property UseWPF=true
#:property UseWindowsForms=true
#:property PublishAot=false

using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Moq;
using WanderLock;
using WanderLock.Bluetooth;
using WanderLock.Localization;
using WanderLock.Proximity;
using WanderLock.Services;
using WanderLock.ViewModel;
using WanderLock.Wpf.View;

internal static class Program
{
    private const string OpenSubmenu = "When Away";

    [STAThread]
    private static void Main(string[] args)
    {
        var path = Path.GetFullPath(args.Length > 0
            ? args[0]
            : Path.Combine(AppContext.GetData("EntryPointFileDirectoryPath") as string ?? "tools", "..", "docs", "images", "menu.png"));

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();

        var settingsFolder = Directory.CreateTempSubdirectory("WanderLock-menu-");
        try
        {
            using var picture = DrawMenu(MenuWithMadeUpDevices(Path.Combine(settingsFolder.FullName, "settings.json")));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            picture.Save(path, ImageFormat.Png);
            Console.WriteLine($"Wrote {path} ({picture.Width} x {picture.Height} px)");
        }
        finally
        {
            settingsFolder.Delete(recursive: true);
        }
    }

    /// <summary>The app's menu in English, once MyPhone is monitored and counts as present.</summary>
    private static IReadOnlyList<TrayMenuItem> MenuWithMadeUpDevices(string settingsFile)
    {
        var now = TimeSpan.Zero;
        var log = Mock.Of<ILog>();
        var toasts = Mock.Of<IToastNotifier>();
        var workstation = Mock.Of<IWorkstation>();
        var strings = new ResourceStrings(CultureInfo.GetCultureInfo("en"));

        var source = new MadeUpDevices();
        var ble = new BleService(source, log);
        ble.StartWatching();

        var settings = new SettingsService(new SettingsFile(settingsFile), log);
        var monitor = new ProximityMonitor(() => now, settings.Settings);
        var automation = new AutomationViewModel(workstation, ble, strings, () => DateTime.Today);
        var engine = new ProximityAutomationEngine(monitor, Mock.Of<IIdleTimeSource>(), workstation, settings.Settings, automation);
        using var binding = new SettingsBinding(settings, ble, engine);

        var host = Mock.Of<ITrayHost>();
        var updates = new UpdateChecker(Mock.Of<IReleaseSource>(), settings, "0.0.0", [".exe"], () => DateTimeOffset.Now, toasts, strings, log, false);
        var unlockSupport = Mock.Of<IUnlockSupport>(support => support.IsInstalled);
        var tray = new TrayMenuViewModel(ble, new DeviceViewModel(ble, strings, settings, toasts, log),
            new NearbyIdentifier(ble), settings, monitor, automation, Mock.Of<ILaunchAtLogin>(), host, strings,
            updates, new RequestedUpdateCheck(updates, host), new UnlockSupportUpdate(unlockSupport, settings, host, toasts, strings),
            unlockSupport, Mock.Of<IPasswordStore>(passwords => passwords.HasPassword));

        tray.BuildMenu().Single(item => item.Text == "Devices")
            .Children.Single(item => item.Text.StartsWith(MadeUpDevices.Phone)).Invoke();
        monitor.SetMonitoredDevices(ble.GetMonitoredUuids());

        using (ble.Listen(sample => monitor.OnSample(sample.Device, sample.Rssi), () => { }))
        {
            for (var second = 0; second < 12; second++)
            {
                now += TimeSpan.FromSeconds(1);
                source.SendAll();
                engine.Tick();
            }
        }
        return tray.BuildMenu();
    }

    /// <summary>The menu with one submenu open beside it, each with a soft shadow, on a transparent background.</summary>
    private static Bitmap DrawMenu(IReadOnlyList<TrayMenuItem> items)
    {
        const int Margin = 14;
        const int Overlap = 4;

        using var menu = new ContextMenuStrip();
        new TrayMenuBuilder(failure => throw failure, () => { }).Rebuild(menu.Items, items);
        var opened = menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == OpenSubmenu);

        LayOut(menu);
        opened.Select();
        using var main = Draw(menu);
        LayOut(opened.DropDown);
        using var submenu = Draw(opened.DropDown);
        var submenuAt = new Point(main.Width - Overlap, opened.Bounds.Top - 3);

        var picture = new Bitmap(submenuAt.X + submenu.Width + 2 * Margin,
            Math.Max(main.Height, submenuAt.Y + submenu.Height) + 2 * Margin, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(picture);
        graphics.TranslateTransform(Margin, Margin);
        DrawWithShadow(graphics, main, Point.Empty);
        DrawWithShadow(graphics, submenu, submenuAt);
        return picture;
    }

    private static void LayOut(ToolStripDropDown menu)
    {
        menu.CreateControl();
        menu.PerformLayout();
        menu.Size = menu.PreferredSize;
        menu.PerformLayout();
    }

    private static Bitmap Draw(ToolStripDropDown menu)
    {
        var picture = new Bitmap(menu.Width, menu.Height);
        menu.DrawToBitmap(picture, new Rectangle(Point.Empty, menu.Size));
        return picture;
    }

    private static void DrawWithShadow(Graphics graphics, Bitmap menu, Point at)
    {
        using var shadow = new SolidBrush(Color.FromArgb(9, Color.Black));
        for (var spread = 6; spread > 0; spread--)
            graphics.FillRectangle(shadow, at.X - spread + 1, at.Y - spread + 3, menu.Width + 2 * spread - 2, menu.Height + 2 * spread - 2);
        graphics.DrawImageUnscaled(menu, at);
    }

    /// <summary>Three devices that send only when told to.</summary>
    private sealed class MadeUpDevices : IAdvertisementSource
    {
        public const string Phone = "MyPhone";

        private static readonly (ulong Address, string Name, int Rssi)[] Devices =
            [(0x001122334455, Phone, -48), (0xAABBCCDDEEFF, "MyWatch", -57), (0x123456789ABC, "MyTag", -66)];

        private Action<BleAdvertisement> _received = _ => { };

        public IDisposable Listen(Action<BleAdvertisement> received, Action<string> failed)
        {
            _received = received;
            return Mock.Of<IDisposable>();
        }

        public void Start() => SendAll();

        public void Stop() { }

        public void SendAll()
        {
            foreach (var (address, name, rssi) in Devices)
                _received(new BleAdvertisement(BleSender.FromAddress(address, BleAddressType.Public), name, rssi));
        }
    }
}
