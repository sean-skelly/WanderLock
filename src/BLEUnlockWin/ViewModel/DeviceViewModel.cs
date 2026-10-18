using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Windows.Input;
using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Services;

namespace BLEUnlockWin.ViewModel;

/// <summary>
/// View model for device selection in the UI
/// </summary>
public partial class DeviceViewModel : INotifyPropertyChanged, IDisposable
{
    private Device? _device;
    private readonly BleService _bleService;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string StatusText { get; set; } = "Waiting for device...";

    /// <summary>
    /// Gets the current device (or null if none)
    /// </summary>
    public Device? Device 
    { 
        get => _device; 
        private set
        {
            var oldDevice = _device;
            _device = value;
            
            OnPropertyChanged("Device");
            OnPropertyChanged("StatusText");
            
            if (value != null)
            {
                StatusText = $"Found: {value.Name ?? value.Uuid.ToString()}";
                
                // Add to monitored devices if not already
                if (!_bleService.IsMonitoring(value.Uuid))
                {
                    _bleService.AddMonitoredDevice(value.Uuid);
                }
            }
            
            OnPropertyChanged("IsMonitored");
        } 
    }

    public int Rssi { get; set; } = -90;

    public bool IsMonitored { get; set; }

    /// <summary>
    /// Gets the currently selected device (alias for Device)
    /// </summary>
    public string? SelectedDevice => Device?.Address;

    public List<string> DeviceOptions { get; } = new();

    public int SelectedDeviceOptionIndex { get; set; } = -1;

    // Commands for device management
    public ICommand UnlockCommand { get; }
    public ICommand LockCommand { get; }
    public ICommand ToggleMonitoringCommand { get; }
    public ICommand ScanForDevicesCommand { get; }

    public DeviceViewModel(BleService bleService)
    {
        _bleService = bleService ?? throw new ArgumentNullException(nameof(bleService));

        var unlockAction = new Action(() =>
        {
            if (Device != null)
            {
                _bleService.Unlock(Device.Uuid);
            }
        });
        
        var lockAction = new Action(() =>
        {
            if (Device != null)
            {
                _bleService.Lock(Device.Uuid);
            }
        });
        
        var toggleAction = new Action(() =>
        {
            if (Device != null)
            {
                _bleService.ToggleMonitoring(Device.Uuid);
            }
        });

        // ScanForDevices is async but we don't await here since RelayCommand handles background execution
        var scanAction = new Action(() => _ = _bleService.ScanForDevices());
        
        UnlockCommand = new RelayCommand(unlockAction);
        LockCommand = new RelayCommand(lockAction);
        ToggleMonitoringCommand = new RelayCommand(toggleAction);
        ScanForDevicesCommand = new RelayCommand(scanAction);
    }

    public HashSet<Guid> GetMonitoredUuids()
    {
        return new HashSet<Guid>(_bleService.GetMonitoredUuids());
    }

    /// <summary>
    /// Set device and update status text and other properties
    /// </summary>
    public void SetDevice(Device? device)
    {
        Device = device;
        
        if (device != null)
        {
            Rssi = device.Rssi;
            IsMonitored = device.IsMonitored;
        }
    }

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
    }
}
