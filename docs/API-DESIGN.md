# API Design Document - macOS BLEUnlock to Windows Port

This document maps macOS BLEUnlock APIs to their Windows .NET/WPF equivalents. Focuses on field-to-field mapping, interface signatures, and property definitions.

---

## Device Model

### Core Properties (macOS → Windows)

| macOS Property | Swift Type | Windows Equivalent | Notes |
|----------------|------------|-------------------|-------|
| `uuid` | UUID | `Device.Id` / `Device.Uuid` | Primary identifier (GUID), immutable |
| `name` | String? | `Device.Name` | Optional device name from GATT advertisement |
| `macAddr` | String | `Device.Address` | Bluetooth MAC address (e.g., "00:11:22:33:44:55") |
| `rssi` | Int? | `Device.Rssi` | Signal strength indicator in dBm (e.g., -60) |
| `isMonitored` | Bool | `Device.IsMonitored` | Flag indicating device is being monitored |
| `isVisible` | Bool | `Device.IsVisible` | Visibility state in UI list |

### Device Class Structure

```csharp
public class Device : IEqualityComparer<object>   // Equals/GetHashCode compare by Uuid
{
    // Core Identity
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    
    // Signal Quality
    public int Rssi { get; set; }
    
    // Monitoring State
    public bool IsMonitored { get; set; }
    public bool IsVisible { get; set; }
    
    // Historical Tracking (UUID rotation handling)
    public List<Guid> HistoricalUuids { get; } = new();
    
    // Properties
    public Guid Uuid => Id;
}
```

### Device Identification Strategy

The planned approach uses MAC address correlation when UUIDs rotate:

1. **Cache MAC addresses** in `BleService._macToUuidMap` ✅ (the simulated scan records every device it returns)
2. **On new device discovery**, check if MAC matches any cached monitored device ❌ not yet
3. **If match found**, update the monitored UUID to current UUID (UUID may change) ❌ not yet
4. **Persist mappings** ❌ the map is in memory only today (PLAN §4 Risk 4)

Device IDs are currently derived from the MAC with `BleService.CreateDeviceGuid(mac)` (SHA-256), so a given MAC always maps to the same `Guid`.

### Device Factory Methods

```csharp
// Create from BLE advertisement data
Device(Guid uuid, string? additionalInfo);

// Generate MAC-like address from UUID for devices without real MAC
string GenerateAddressFromUuid(Guid uuid);
```

---

## Settings Model

### Configuration Properties (macOS → Windows)

| macOS Key | Swift Type | Windows Property/Value | Type | Description |
|----------|------------|----------------------|------|-------------|
| `unlockRSSI` | Int | `Settings.UnlockRssiThreshold` | int | RSSI threshold for unlock trigger (e.g., -60) |
| `lockRSSI` | Int | `Settings.LockRssiThreshold` | int | RSSI threshold for lock trigger (e.g., -70) |
| `devices` | [UUID] | `Settings.MonitoringUuids` | HashSet<Guid> | Array/set of monitored UUIDs |
| `signalTimeout` | Int | `Settings.SignalTimeout` | int | Timeout in milliseconds before unlock trigger |
| `autoCheckUpdates` | Bool | `Settings.AutoCheckUpdates` | bool | Whether to auto-check for updates |
| `useLegacyProtocol` | Bool | `Settings.UseLegacyProtocol` | bool | Legacy protocol mode flag |

### Settings Class Structure

```csharp
public class Settings
{
    // Thresholds
    public int UnlockRssiThreshold { get; set; } = -60;
    public int LockRssiThreshold { get; set; } = -70;
    
    // Timeouts (in milliseconds)
    public int SignalTimeout { get; set; } = 5000;
    
    // Monitoring
    public HashSet<Guid> MonitoringUuids { get; set; } = new();
    
    // Flags
    public bool AutoCheckUpdates { get; set; } = true;
    public bool UseLegacyProtocol { get; set; } = false;
    public string SelectedMode { get; set; } = "Default";
    public bool AutoConnectEnabled { get; set; } = true;
}

// Validation
public void Validate(); // Throws if settings out of range
```

---

## IDeviceService Interface ⚠️ Primary BLE Service

Bluetooth Low Energy operations interface (renamed from `IBleService` in the implementation). `BleService` is its only implementation. In the DI container one `BleService` singleton is registered both as `BleService` and as `IDeviceService`. The app's classes currently depend on `BleService` directly, because several members they use exist only on the class.

```csharp
public interface IDeviceService : IDisposable
{
    // Legacy static instance; the app uses the DI-registered singleton instead
    static readonly IDeviceService Instance = new BleService();
    
    // Scanning
    Task StartScanningAsync();
    void StopScanning();
    
    // Device Management
    void AddMonitoredDevice(Guid deviceId);
    void RemoveMonitoredDevice(Guid deviceId);
    bool IsMonitoring(Guid deviceId);
    HashSet<Guid> GetMonitoredUuids();         // Returns a copy
    
    // Device Identification
    Guid CreateDeviceGuid(string macAddress);  // SHA-256-based, deterministic
    void UpdateMacToUuidMapping(string mac, Guid guid);
    Guid? GetUuidFromMac(string macAddress);   // Lookup in in-memory cache
    bool UuidExistsInMacMappings(Guid guid);   // Check if GUID mapped to any MAC
}

// Additional members on BleService only
public class BleService : IDeviceService
{
    public BleService();                                 // 1.5 s simulated scan
    public BleService(TimeSpan simulatedScanDuration);   // TimeSpan.Zero in tests
    
    Task<List<Device>> ScanForDevices();  // Simulated: three fixed devices; IsMonitored set from the monitored set
    void ToggleMonitoring(Guid deviceId);
    bool Unlock(Guid deviceId);           // Stub: logs, Thread.Sleep(500), returns true if monitored
    bool Lock(Guid deviceId);             // Stub: logs, Thread.Sleep(300), returns true if monitored
}
```

The monitored-device set in `BleService` is the single source of truth for "is this device monitored". `StopScanning()` must never clear it.

### ⚠️ SIMULATION MODE NOTICE

All BLE operations are currently **simulated**. In later phases:

- **Phase 5:** `ScanForDevices()`/`StartScanningAsync()` use WinRT discovery (`BluetoothLEAdvertisementWatcher` or `DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelector())`) and provide a live RSSI source.
- **Phase 6:** `Unlock()`/`Lock()` are replaced by the proximity automation engine. Locking is `LockWorkStation()` on the PC, not a command sent to the BLE device (PLAN §4 Risk 1).

---

## INotificationService Interface ⚠️ Notification Handling

Toast/notification delivery interface with different API than documented in feature parity docs.

```csharp
public interface INotificationService : IDisposable
{
    // Async toast notification with type enum
    Task ShowAsync(string title, string message, NotificationType type);
    
    void RemoveNotification(string id);
}

public enum NotificationType
{
    Info,    Success, Warning, Error
}
```

### Current Implementation Status: ⚠️ Stub
- `NotificationService.ShowAsync()` waits 10 ms and shows nothing; `RemoveNotification()` is empty
- Registered in DI as a singleton under both `NotificationService` and `INotificationService`
- Real toast notifications are not implemented yet

---

## SettingsService (DI Singleton)

Settings persistence. Registered in DI as a singleton that shares the app's `BleService`.

```csharp
public class SettingsService : IDisposable
{
    // %APPDATA%\BLEUnlockWin\settings.json
    public static string DefaultFilePath { get; }
    
    // Lazily created instance with the default path, for callers outside DI (the app doesn't use it)
    public static SettingsService Instance { get; }
    
    // filePath defaults to DefaultFilePath. If bleService is given it is shared (not disposed by
    // this service); otherwise a private BleService is created and owned. Saved monitored devices
    // are registered with the BleService on load.
    public SettingsService(string? filePath = null, BleService? bleService = null);
    
    // Monitored devices: update both Settings.MonitoringUuids and the BleService
    void AddMonitoredUuid(Guid uuid);
    void RemoveMonitoredUuid(Guid uuid);
    
    // Persistence
    void SaveSettings();                   // Serializes the full Settings object; creates the folder if needed
    Settings LoadSettings();               // Same object as the Settings property
    void LoadFromFile();                   // Reloads from file (defaults if missing/unreadable), discarding unsaved changes
    
    // Reset & Update
    void ResetToDefaults();                // Restores defaults and saves; keeps monitored devices
    void UpdateSettings(Settings newSettings); // Copies every field except MonitoringUuids
    
    // Getters
    Settings Settings { get; }             // Live current settings (loaded values + unsaved changes)
    BleService GetBleService();
}
```

### File Format:
- **Default location:** `%APPDATA%\BLEUnlockWin\settings.json`; custom path via the constructor or `DependencyInjection.ConfigureServices(settingsFilePath)`
- **Format:** the `Settings` object serialized with `System.Text.Json`. Property names are matched case-insensitively and missing properties keep their defaults. An unreadable or corrupt file falls back to defaults.

---

## EventManager (Pub/Sub Pattern)

Event system for decoupled communication.

```csharp
public class EventManager : IDisposable
{
    // Subscribe to typed events
    void Subscribe<T>(Action<T> handler);
    
    // Subscribe to generic events
    void Subscribe(Action<object?> handler);
    
    // Publish to every subscriber (typed handlers whose type doesn't match are skipped)
    void Publish(object? data);
    
    // NOTE: currently removes ALL handlers, regardless of T
    void Unsubscribe<T>();
}
```

`EventManager` is implemented and tested but not yet used by the app.

### Usage Pattern:
```csharp
// Publish event
_eventMgr.Publish(rssiValue);

// Subscribe to typed RSSI events
_eventMgr.Subscribe<int>(rssi => 
{
    Rssi = rssi;
    OnPropertyChanged(nameof(Rssi));
});
```

---

## ViewModel Commands

### DeviceViewModel

Constructor: `DeviceViewModel(BleService bleService, SettingsService? settingsService = null)`. When a settings service is given (as it is under DI), monitoring changes are saved through it.

| Member | Behavior |
|--------|----------|
| `Devices` | `ObservableCollection<Device>` from the latest scan |
| `Device` | Selected device (two-way bound to the list). Selecting does **not** start monitoring |
| `IsMonitored` | `true` if the selected device is in `BleService`'s monitored set |
| `Rssi`, `StatusText`, `MonitoringStatusText`, `ToggleMonitoringText`, `IsScanning` | Bindable display state |
| `ScanAsync()` | Scans, replaces `Devices`, keeps the selection (matched by UUID), reports the device count |

| Command | Implementation | Notes |
|---------|----------------|-------|
| `ScanForDevicesCommand` | `AsyncRelayCommand` → `ScanAsync()` | Scan errors are shown in `StatusText` |
| `ToggleMonitoringCommand` | Adds/removes the selected device from the monitored set and saves | With no selection it prompts in `StatusText` |
| `UnlockCommand` | Calls `BleService.Unlock()` | Stub |
| `LockCommand` | Calls `BleService.Lock()` | Stub |

### SettingsViewModel

Constructor: `SettingsViewModel(SettingsService settingsService)` (required). The view model does not dispose the shared service. It exposes `CurrentUnlockRssiThreshold`, `AutoCheckUpdates` and `UseLegacyProtocol`; there is no view for it yet (Phase 8).

| Command | Implementation | Notes |
|---------|----------------|-------|
| `SaveCommand` | `SaveAsync()`: writes the exposed values into the live settings and saves | Other settings and monitored devices are left untouched |
| `ResetToDefaultsCommand` | `ResetToDefaultsAsync()`: resets values and saves | Monitored devices are kept |
| `OpenDeviceViewCommand` | Placeholder (no-op) | ⚠️ Navigation not implemented |

---

## Platform-Specific API Mappings

### Core Bluetooth LE APIs

| macOS API | Swift | Windows Equivalent | .NET Namespace | Status |
|-----------|-------|-------------------|----------------|--------|
| Find BLE devices | `CBCentralManager.scanForPeripherals()` | `BluetoothLEAdvertisementWatcher` / `DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelector())` | `Windows.Devices.Bluetooth` | ⚠️ Simulated (Phase 5) |
| Device identifier | `CBPeripheral.identifier` | `BluetoothLEDevice.DeviceId` / `BluetoothAddress` | `Windows.Devices.Bluetooth` | ❌ Not used yet (today: `Guid` derived from the MAC) |
| GATT Services | `CBPeripheral.discoverServices()` | `BluetoothLEDevice.GetGattServicesAsync()` | `Windows.Devices.Bluetooth.GenericAttributeProfile` | ❌ Not used yet |

### Notification APIs

| macOS API | Swift | Windows Equivalent | Status |
|-----------|-------|-------------------|--------|
| Add notification | `UNUserNotificationCenter.addRequest()` | Windows toast notifications via `INotificationService` | ❌ Not implemented (stub) |

---

## Current Implementation Limitations ⚠️

### 1. **BLE Operations are Simulated**

All BLE command operations use delays and return hardcoded success:

```csharp
// BleService.Unlock() - SIMULATED
public bool Unlock(Guid deviceId)
{
    Console.WriteLine($"[BLE] Sending UNLOCK command to device: {deviceId}");
    Thread.Sleep(500); // Simulate operation time
    return true; // Always succeeds (no real hardware)
}
```

### 2. **Device Discovery Returns Fixed Simulated Devices**

```csharp
// BleService.ScanForDevices() - SIMULATED
// Waits for the simulated scan duration (default 1.5 s), then returns
// "Simulated Phone" (00:11:22:33:44:55, -52 dBm), "Simulated Watch" (AA:BB:CC:DD:EE:FF, -67 dBm)
// and "Simulated Tag" (12:34:56:78:9A:BC, -81 dBm). IDs come from CreateDeviceGuid(mac).
```

RSSI values are fixed; there is no live RSSI stream until Phase 5.

### 3. **MAC Address Resolution is Hash-Based**

Windows doesn't have direct access to macOS Bluetooth database, so SHA256 hash is used for UUID generation from MAC addresses.

---

## Related Documentation

| Document | Focus |
|----------|-------|
| [`ARCHITECTURE.md`](./docs/ARCHITECTURE.md) | Layer structure, data flow, platform interop details |
| [`TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) | Testing setup and execution with coverage |
| [`FEATURE_COMPARISON.md`](./docs/FEATURE_COMPARISON.md) | macOS vs. Windows feature parity |

---

**Last updated:** 2026-12-12  
**Status:** Phases 1–4 complete — simulation mode
