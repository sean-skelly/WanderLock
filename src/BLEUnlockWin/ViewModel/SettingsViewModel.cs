using BLEUnlockWin.Model;
using System.Windows.Input;

namespace BLEUnlockWin.ViewModel;

/// <summary>
/// View model for application settings
/// </summary>
public class SettingsViewModel : IDisposable
{
    private readonly object _lock = new();

    /// <summary>
    /// Current RSSI threshold for device unlock
    /// </summary>
    public int CurrentUnlockRssiThreshold { get; set; } = -60;

    /// <summary>
    /// Whether to automatically check for updates
    /// </summary>
    public bool AutoCheckUpdates { get; set; } = true;

    public bool UseLegacyProtocol { get; set; } = false;

    /// <summary>
    /// Command to save settings - returns new RoutedCommand each time
    /// </summary>
    public ICommand SaveCommand { 
        get => _saveCommand ?? (_saveCommand = new RelayCommand(Save)); 
    }
    
    private ICommand? _saveCommand;

    /// <summary>
    /// Command to reset settings to defaults
    /// </summary>
    public ICommand ResetToDefaultsCommand { 
        get => _resetCommand ?? (_resetCommand = new RelayCommand(ResetToDefaults)); 
    }
    
    private ICommand? _resetCommand;

    /// <summary>
    /// Command to open device view
    /// </summary>
    public ICommand OpenDeviceViewCommand { 
        get => _openDeviceCommand ?? (_openDeviceCommand = new RelayCommand(OpenDeviceView)); 
    }
    
    private ICommand? _openDeviceCommand;

    public void Save()
    {
        // Save logic would persist settings here
    }

    public void ResetToDefaults()
    {
        CurrentUnlockRssiThreshold = -60;
        AutoCheckUpdates = true;
        UseLegacyProtocol = false;
    }

    public void OpenDeviceView()
    {
        // Navigate to device view logic would go here
    }

    /// <summary>
    /// Load settings from model into view model properties
    /// </summary>
    public void LoadSettings(Settings settings)
    {
        CurrentUnlockRssiThreshold = settings.UnlockRssiThreshold;
        AutoCheckUpdates = settings.AutoCheckUpdates;
        UseLegacyProtocol = settings.UseLegacyProtocol;
    }

    /// <summary>
    /// Save view model properties back to settings model
    /// </summary>
    public void SaveSettings()
    {
        // Save logic would persist settings here
    }

    private class RelayCommand : System.Windows.Input.ICommand
    {
        private readonly Action _action;
        private readonly Func<bool>? _canExecute;

        public RelayCommand(Action action, Func<bool>? canExecute = null)
        {
            _action = action ?? throw new ArgumentNullException(nameof(action));
            _canExecute = canExecute;
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

        public void Execute(object? parameter) => _action();

        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
    }
}
