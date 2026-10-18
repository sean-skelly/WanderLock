using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Model;
using BLEUnlockWin.ViewModel;
using System.Windows;

namespace BLEUnlockWin;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    private readonly DeviceViewModel _deviceViewModel;
    private readonly SettingsViewModel _settingsViewModel;
    private readonly BleService _bleService;

    public MainWindow(BleService bleService)
    {
        InitializeComponent();
        
        _bleService = bleService ?? throw new ArgumentNullException(nameof(bleService));

        // Create and bind ViewModels with injected BleService
        _deviceViewModel = new DeviceViewModel(_bleService);
        _settingsViewModel = new SettingsViewModel();
        
        DataContext = _deviceViewModel;

        InitializeSampleDevices();
    }

    /// <summary>
    /// Add sample device options to the ListBox
    /// </summary>
    private void InitializeSampleDevices()
    {
        var sampleDevices = new[]
        {
            "00:11:22:33:44:55",
            "AA:BB:CC:DD:EE:FF",
            "12:34:56:78:9A:BC"
        };

        _deviceViewModel.DeviceOptions.Clear();
        
        foreach (var device in sampleDevices)
        {
            var guid = _bleService.CreateDeviceGuid(device);
            
            if (guid != Guid.Empty)
            {
                _deviceViewModel.DeviceOptions.Add(device);
            }
        }
        
        DeviceCountText.Text = $"Found {_deviceViewModel.DeviceOptions.Count} device(s)";
    }

    /// <summary>
    /// Handle Scan button click
    /// </summary>
    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _bleService.StartScanningAsync();
            DeviceCountText.Text = "Scanning for devices...";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Scan failed: {ex.Message}", "Scan Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Handle Connect button click
    /// </summary>
    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedDevice = _deviceViewModel.SelectedDevice;
        
        if (string.IsNullOrEmpty(selectedDevice))
        {
            MessageBox.Show("Please select a device to connect", "No Device Selected", 
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Create GUID from MAC address
        var deviceId = _bleService.CreateDeviceGuid(selectedDevice);
        
        // Add to monitored devices
        _bleService.AddMonitoredDevice(deviceId);
        
        // Update UI state
        ConnectionText.Text = "Connected";
        ConnectButton.Content = "Connect Again";

        DeviceCountText.Text = $"Monitoring: {deviceId}";
    }
}
