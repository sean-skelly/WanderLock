using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Services;
using CommunityToolkit.Mvvm.Input;
using System.Windows.Input;

namespace BLEUnlockWin.ViewModel;

/// <summary>
/// View model for application settings
/// </summary>
public class SettingsViewModel : IDisposable
{
    private readonly SettingsService _settingsService;

    /// <summary>
    /// Create settings view model over the (shared) settings service.
    /// The view model does not own the service and does not dispose it.
    /// </summary>
    public SettingsViewModel(SettingsService settingsService)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        LoadSettings();
    }

    /// <summary>
    /// Current RSSI threshold for device unlock
    /// </summary>
    public int CurrentUnlockRssiThreshold { get; set; }

    /// <summary>
    /// Whether to automatically check for updates
    /// </summary>
    public bool AutoCheckUpdates { get; set; }

    public bool UseLegacyProtocol { get; set; }

    /// <summary>
    /// Command to save settings - returns new RoutedCommand each time
    /// </summary>
    public ICommand SaveCommand { 
        get => _saveCommand ?? (_saveCommand = new RelayCommand(async () => await SaveAsync())); 
    }
    
    private ICommand? _saveCommand;

    /// <summary>
    /// Command to reset settings to defaults
    /// </summary>
    public ICommand ResetToDefaultsCommand { 
        get => _resetCommand ?? (_resetCommand = new RelayCommand(async () => await ResetToDefaultsAsync())); 
    }
    
    private ICommand? _resetCommand;

    /// <summary>
    /// Command to open device view
    /// </summary>
    public ICommand OpenDeviceViewCommand { 
        get => _openDeviceCommand ?? (_openDeviceCommand = new RelayCommand(OpenDeviceView)); 
    }
    
    private ICommand? _openDeviceCommand;

    /// <summary>
    /// Load settings from the settings service into view model properties
    /// </summary>
    public void LoadSettings()
    {
        var settings = _settingsService.Settings;
        CurrentUnlockRssiThreshold = settings.UnlockRssiThreshold;
        AutoCheckUpdates = settings.AutoCheckUpdates;
        UseLegacyProtocol = settings.UseLegacyProtocol;
    }

    /// <summary>
    /// Load settings from a Settings object (legacy method for tests)
    /// </summary>
    public void LoadSettings(Settings settings)
    {
        CurrentUnlockRssiThreshold = settings.UnlockRssiThreshold;
        AutoCheckUpdates = settings.AutoCheckUpdates;
        UseLegacyProtocol = settings.UseLegacyProtocol;
    }

    /// <summary>
    /// Save view model properties back to settings and persist to file
    /// </summary>
    public async Task SaveAsync()
    {
        // Only change the values this view model exposes; everything else
        // (lock threshold, timeouts, monitored devices, ...) is left as loaded.
        var settings = _settingsService.Settings;
        settings.UnlockRssiThreshold = CurrentUnlockRssiThreshold;
        settings.AutoCheckUpdates = AutoCheckUpdates;
        settings.UseLegacyProtocol = UseLegacyProtocol;

        await Task.Run(() => _settingsService.SaveSettings());
    }

    /// <summary>
    /// Synchronous wrapper for SaveAsync
    /// </summary>
    public void Save()
    {
        System.Threading.Tasks.Task.Run(async () => await SaveAsync());
    }

    /// <summary>
    /// Reset settings to defaults and persist
    /// </summary>
    public async Task ResetToDefaultsAsync()
    {
        var defaultSettings = SettingsService.GetDefaultSettings();
        CurrentUnlockRssiThreshold = defaultSettings.UnlockRssiThreshold;
        AutoCheckUpdates = defaultSettings.AutoCheckUpdates;
        UseLegacyProtocol = defaultSettings.UseLegacyProtocol;

        await Task.Run(() => _settingsService.ResetToDefaults());
    }

    /// <summary>
    /// Synchronous wrapper for ResetToDefaultsAsync
    /// </summary>
    public void ResetToDefaults()
    {
        System.Threading.Tasks.Task.Run(async () => await ResetToDefaultsAsync());
    }

    /// <summary>
    /// Open device view (placeholder - navigate to device settings)
    /// </summary>
    public void OpenDeviceView()
    {
        // TODO: Navigate to device settings view
        // For now, just log the action
    }

    /// <summary>
    /// Save settings to file directly from view model
    /// </summary>
    public void SaveSettings()
    {
        Task.Run(async () => SaveAsync());
    }

    public void Dispose()
    {
        // The settings service is shared (owned by the DI container), so it is not disposed here.
        GC.SuppressFinalize(this);
    }
}
