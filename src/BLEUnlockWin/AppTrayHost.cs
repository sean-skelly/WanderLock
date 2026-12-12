using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using BLEUnlockWin.ViewModel;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using System.Windows;

namespace BLEUnlockWin;

/// <summary>
/// The app-shell actions behind the tray menu. Services are resolved lazily, so the status window
/// isn't created until it is first opened.
/// </summary>
public sealed class AppTrayHost : ITrayHost
{
    private readonly IServiceProvider _services;

    public AppTrayHost(IServiceProvider services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    public void ShowStatusWindow()
    {
        var window = _services.GetRequiredService<MainWindow>();
        window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
    }

    /// <summary>
    /// An explicit request, so it always really locks, even while automation is a dry run. Uses the same
    /// options as automatic locks (screensaver, screen off), as macOS does.
    /// </summary>
    public void LockScreenNow()
    {
        LockScreen.Perform(_services.GetRequiredService<WindowsWorkstation>(),
            _services.GetRequiredService<SettingsService>().Settings);
        _services.GetRequiredService<MediaPauser>().PauseForLock();
    }

    public void ShowAbout()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
        MessageBox.Show(
            $"BLE Unlock Win {version}\n\nLocks this PC when your Bluetooth device moves away.\n" +
            "A Windows port of BLEUnlock for macOS by Takeshi Sone.",
            "About BLE Unlock Win", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public void OpenBluetoothSettings() =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true })
            ?.Dispose();

    public void Quit()
    {
        if (Application.Current is App app)
            app.Quit();
    }
}
