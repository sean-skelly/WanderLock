using BLEUnlockWin.Model.Services;
using BLEUnlockWin.ViewModel;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;
using System.Windows.Threading;

namespace BLEUnlockWin;

/// <summary>
/// Interaction logic for App.xaml.
/// There is deliberately no StartupUri: MainWindow needs constructor injection,
/// so it is resolved from the DI container here.
/// </summary>
public partial class App : Application
{
    private ServiceProvider? _services;
    private DispatcherTimer? _automationTimer;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _services = DependencyInjection.ConfigureServices();

        StartAutomation(_services);

        var mainWindow = _services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    /// <summary>
    /// Start the proximity automation and its 1 Hz tick on the UI thread, which keeps the
    /// monitor, engine and view models single-threaded.
    /// </summary>
    private void StartAutomation(IServiceProvider services)
    {
        var host = services.GetRequiredService<ProximityAutomationHost>();
        var status = services.GetRequiredService<AutomationViewModel>();
        host.Start();

        _automationTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _automationTimer.Tick += (_, _) =>
        {
            host.Tick();
            status.Refresh();
        };
        _automationTimer.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _automationTimer?.Stop();
        _services?.Dispose();
        base.OnExit(e);
    }
}
