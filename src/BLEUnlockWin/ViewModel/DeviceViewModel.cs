using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Windows.Input;
using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Services;

namespace BLEUnlockWin.ViewModel;

/// <summary>
/// View model for scanning, selecting and monitoring devices.
/// The BLE service's monitored set is the single source of truth for <see cref="IsMonitored"/>.
/// </summary>
public partial class DeviceViewModel : ObservableObject, IDisposable
{
    private readonly IBleService _bleService;
    private readonly ISettingsService? _settingsService;
    private Device? _device;
    private string _statusText = "Waiting for device...";
    private bool _isScanning;

    /// <summary>The name Bluetooth has heard for a device this session (else its address); null if never heard.</summary>
    public string? GetDeviceName(Guid id) => _bleService.GetDeviceName(id);

    /// <summary>
    /// Create the view model. When a settings service is supplied, monitoring changes are persisted through it.
    /// </summary>
    public DeviceViewModel(IBleService bleService, ISettingsService? settingsService = null)
    {
        _bleService = bleService ?? throw new ArgumentNullException(nameof(bleService));
        _settingsService = settingsService;

        ToggleMonitoringCommand = new RelayCommand(ToggleMonitoring);
        ScanForDevicesCommand = new AsyncRelayCommand(ScanAsync);
        _bleService.RssiSampleReceived += OnRssiSample;
    }

    /// <summary>
    /// Devices found by the most recent scan
    /// </summary>
    public ObservableCollection<Device> Devices { get; } = new();

    /// <summary>
    /// The selected device (or null if none). Selecting a device does not start monitoring it.
    /// </summary>
    public Device? Device
    {
        get => _device;
        set
        {
            // Compare by reference: Device.Equals compares by UUID, and a rescan
            // must replace the selected instance with the freshly scanned one.
            if (ReferenceEquals(_device, value))
                return;

            _device = value;

            if (value != null)
                StatusText = $"Found: {DisplayNameOf(value)}";

            OnPropertyChanged(nameof(Device));
            OnPropertyChanged(nameof(Rssi));
            OnMonitoringStateChanged();
        }
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set => SetProperty(ref _isScanning, value);
    }

    /// <summary>
    /// RSSI of the selected device (-90 when nothing is selected)
    /// </summary>
    public int Rssi => Device?.Rssi ?? -90;

    /// <summary>
    /// Whether the selected device is being monitored
    /// </summary>
    public bool IsMonitored => Device != null && _bleService.IsMonitoring(Device.Uuid);

    public string MonitoringStatusText => IsMonitored ? "Monitoring" : "Not monitoring";

    public string ToggleMonitoringText => IsMonitored ? "Stop Monitoring" : "Start Monitoring";

    // Commands for device management
    public ICommand ToggleMonitoringCommand { get; }
    public ICommand ScanForDevicesCommand { get; }

    public HashSet<Guid> GetMonitoredUuids()
    {
        return new HashSet<Guid>(_bleService.GetMonitoredUuids());
    }

    /// <summary>
    /// Select a device (same as setting <see cref="Device"/>)
    /// </summary>
    public void SetDevice(Device? device)
    {
        Device = device;
    }

    /// <summary>
    /// Scan for devices and replace the device list, keeping the current selection if it is found again
    /// </summary>
    public async Task ScanAsync()
    {
        IsScanning = true;
        StatusText = "Scanning for devices...";
        try
        {
            var found = await _bleService.ScanForDevices();

            var selectedUuid = Device?.Uuid;
            Devices.Clear();
            foreach (var device in found)
                Devices.Add(device);

            Device = selectedUuid is null ? null : Devices.FirstOrDefault(d => d.Uuid == selectedUuid);
            StatusText = $"Found {Devices.Count} device(s)";
        }
        catch (Exception ex)
        {
            StatusText = $"Scan failed: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    private void ToggleMonitoring()
    {
        var device = Device;
        if (device == null)
        {
            StatusText = "Select a device to monitor";
            return;
        }

        SetMonitoring(device.Uuid, !_bleService.IsMonitoring(device.Uuid));
    }

    /// <summary>
    /// Start or stop monitoring a device and save the change. The single path used by the status window
    /// and the tray menu. Returns the save error, or null.
    /// </summary>
    public string? SetMonitoring(Guid id, bool monitor)
    {
        if (monitor)
        {
            _bleService.AddMonitoredDevice(id);
            _settingsService?.AddMonitoredUuid(id);
        }
        else
        {
            _bleService.RemoveMonitoredDevice(id);
            _settingsService?.RemoveMonitoredUuid(id);
        }

        var listed = Devices.FirstOrDefault(d => d.Uuid == id);
        if (listed != null)
            listed.IsMonitored = monitor;
        var name = listed != null ? DisplayNameOf(listed) : id.ToString();
        StatusText = monitor ? $"Monitoring {name}" : $"Stopped monitoring {name}";

        string? error = null;
        try
        {
            _settingsService?.SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            StatusText = $"{StatusText} (could not save settings: {ex.Message})";
        }

        OnMonitoringStateChanged();
        return error;
    }

    private void OnMonitoringStateChanged()
    {
        OnPropertyChanged(nameof(IsMonitored));
        OnPropertyChanged(nameof(MonitoringStatusText));
        OnPropertyChanged(nameof(ToggleMonitoringText));
    }

    private static string DisplayNameOf(Device device) =>
        string.IsNullOrWhiteSpace(device.Name) ? device.Uuid.ToString() : device.Name;

    /// <summary>
    /// Show live readings: update the listed device's RSSI (raised on the UI thread by the advertisement source).
    /// </summary>
    private void OnRssiSample(object? sender, RssiSample sample)
    {
        var device = Devices.FirstOrDefault(d => d.Uuid == sample.Device);
        if (device is null)
            return;

        device.Rssi = sample.Rssi;
        if (ReferenceEquals(device, Device))
            OnPropertyChanged(nameof(Rssi));
    }

    public void Dispose()
    {
        _bleService.RssiSampleReceived -= OnRssiSample;
        GC.SuppressFinalize(this);
    }
}
