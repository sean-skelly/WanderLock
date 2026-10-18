using BLEUnlockWin.Model.Services;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;

namespace BLEUnlockWin;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        
        // Set up DI container and get BleService instance
        var services = new ServiceCollection();
        services.AddSingleton<BleService, BleService>();
        var serviceProvider = services.BuildServiceProvider();
        
        var bleService = serviceProvider.GetRequiredService<BleService>();
        
        // Create MainWindow with injected BleService
        var mainWindow = new MainWindow(bleService);
        mainWindow.Show();
    }
}