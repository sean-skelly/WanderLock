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
public class Device : IEquatable<Device>
{
    // Core Identity
    public Guid Id { get; set; }
    public string? Name { get; set; }
    public string Address { get; set; } = null!;  // MAC address
    
    // Signal Quality
    public int? Rssi { get; set; }
    
    // Monitoring State
    public bool IsMonitored { get; set; }
    public bool IsVisible { get; set; }
    
    // Historical Tracking (UUID rotation handling)
    public List<Guid> HistoricalUuids { get; } = new();
}

// Equality implementation for device matching by MAC
public bool Equals(Device? other) => Address == other?.Address;
```

### Device Identification Strategy

The app uses MAC address correlation when UUIDs rotate:

1. **Cache MAC addresses** for monitored devices in `SettingsService.DeviceMacMappings`
2. **On new device discovery**, check if MAC matches any cached monitored device
3. **If match found**, update the monitored UUID to current UUID (UUID may change)
4. **Persist mappings** via Settings persistence

### Device Factory Methods

```csharp
// Create from BLE advertisement data
Device CreateDeviceFromAdvertisement(AdvertisementData data);

// Create from scanning result
Device CreateDeviceFromScanResult(BluetoothLEConnectionStatus status, ScanResult result);

// Update existing device with new RSSI
void UpdateRssi(Guid deviceId, int newRssi);
```

---

## Settings Model

### Configuration Properties (macOS → Windows)

| macOS Key | Swift Type | Windows Property/Value | Type | Description |
|----------|------------|----------------------|------|-------------|
| `unlockRSSI` | Int | `Settings.UnlockRSSIThreshold` | int | RSSI threshold for unlock trigger (e.g., -60) |
| `lockRSSI` | Int | `Settings.LockRSSIThreshold` | int | RSSI threshold for lock trigger (e.g., -80) |
| `device` | UUID? | `Settings.MonitoringUUIDs` | HashSet<Guid> | Legacy: single device → Multiple devices |
| `devices` | [UUID] | `Settings.MonitoringUUIDs` | HashSet<Guid> | Array/set of monitored UUIDs |
| `signalTimeout` | Double | `Settings.SignalTimeout` | double | Seconds before unlock trigger after threshold |
| `proximityTimeout` | Double | `Settings.ProximityTimeout` | double | Seconds before lock trigger on re-entry |
| `deviceMACs` | [String: UUID] | `Settings.DeviceMacMappings` | Dictionary<string, Guid> | MAC address → UUID mapping for tracking |

### Settings Class Structure

```csharp
public class Settings : IEquatable<Settings>
{
    // Thresholds
    public int UnlockRSSIThreshold { get; set; } = -60;
    public int LockRSSIThreshold { get; set; } = -80;
    
    // Timeouts (in seconds)
    public double SignalTimeout { get; set; } = 3.0;
    public double ProximityTimeout { get; set; } = 5.0;
    
    // Monitoring
    public HashSet<Guid> MonitoringUUIDs { get; set; } = new();
    public Dictionary<string, Guid> DeviceMacMappings { get; set; } = new();
}

// JSON Serialization
public static class SettingsSerialization
{
    JsonSerializerSettings CreateSettings();
    string Serialize(Settings settings);
    Settings Deserialize(string json);
}
```

### Persistence Location

- **File:** `%APPDATA%\BLEUnlockWin\settings.json`
- **Format:** JSON via Newtonsoft.Json
- **Auto-save:** On property changes in SettingsViewModel

---

## IBleService Interface

Bluetooth Low Energy operations interface.

```csharp
public interface IBleService : IDisposable
{
    // Device Management
    
    // Add device to monitoring list (triggers scanning)
    void AddMonitoredDevice(Guid deviceId);
    
    // Remove from monitoring (stops tracking)
    void RemoveMonitoredDevice(Guid deviceId);
    
    // Check if device is currently being monitored
    bool IsMonitoring(Guid deviceId);
    
    // Get all currently monitored UUIDs
    HashSet<Guid> GetMonitoredUuids();
    
    // Scanning Operations
    
    // Start BLE scanning for devices
    Task StartScanningAsync();
    
    // Stop active scanning
    void StopScanning();
    
    // Manual scan for nearby devices
    Task ScanForDevices();
    
    // Device Control Commands
    
    // Send unlock command to device via GATT characteristic
    void Unlock(Guid deviceId);
    
    // Send lock command to device
    void Lock(Guid deviceId);
    
    // Toggle monitoring state (add/remove based on current state)
    void ToggleMonitoring(Guid deviceId);
    
    // Device Identification
    
    // Create GUID from MAC address
    Guid CreateDeviceGuid(string macAddress);
    
    // Update cached MAC→UUID mapping
    void UpdateMacToUuidMapping(string macAddress, Guid guid);
    
    // Retrieve UUID by MAC address
    Guid? GetUuidFromMac(string macAddress);
}
```

### IBleService Implementation Details

**Concrete Class:** `Services/BleService.cs`

**Key Methods:**
- `StartScanningAsync()`: Uses `BluetoothLEDevice.FindAllAsync()`
- `Unlock(deviceId)`: Writes to device-specific GATT characteristic
- `Lock(deviceId)`: Writes unlock character with "lock" value

---

## INotificationService Interface

Toast/notification delivery interface.

```csharp
public interface INotificationService : IDisposable
{
    // Immediate Toast Notifications
    
    // Generic toast notification
    void ShowToast(string title, string message);
    
    // Context-specific unlock notification
    void ShowUnlockToast(string deviceName);
    
    // Context-specific lock notification
    void ShowLockToast(string deviceName);
    
    // Scheduled/Delayed notifications
    Task ScheduleToastAsync(string title, string message, TimeSpan delay);
    
    // Notification Management
    
    // Remove specific notification by ID (for scheduled notifications)
    void RemoveNotificationById(string notificationId);
}
```

### INotificationService Implementation Details

**Concrete Class:** `Services/NotificationService.cs`

**Toast Content:**
- **Unlock:** "Device Unlocked: {deviceName}" with green icon
- **Lock:** "Device Locked: {deviceName}" with red icon
- **Error:** Red notification for connection failures

---

## ITrayIconService Interface

System tray management interface.

```csharp
public interface ITrayIconService : IDisposable
{
    // Lifecycle Management
    
    // Show app in system tray (called at startup)
    void Show();
    
    // Hide from system tray
    void Hide();
    
    // Click Actions
    event EventHandler? Clicked;
    
    // Menu Management
    
    // Create context menu with actions
    ContextMenuStrip CreateMenu();
}
```

### ITrayIconService Implementation Details

**Concrete Class:** `Services/TrayIconService.cs`

**Context Menu Structure:**
```
BLEUnlock Win
├── Unlock Device      → Calls IBleService.Unlock()
├── Lock Device        → Calls IBleService.Lock()
├── Settings           → Opens SettingsViewModel
├── Exit               → Closes application
```

**Left-click Behavior:** Opens MainWindow (if not already visible)

---

## EventManager API (Pub/Sub Pattern)

Event system for decoupled communication.

### Interface

```csharp
public class EventManager : IDisposable
{
    // Subscribe to typed events with direct action
    void Subscribe<T>(Action<T> handler);
    
    // Subscribe to generic object events
    void Subscribe(Action<object?> handler);
    
    // Unsubscribe specific handlers by type
    void Unsubscribe<T>();
    
    // Generic unsubscribe (all subscriptions)
    void UnsubscribeAll();
}
```

### Event Usage Patterns

#### Service Publishing RSSI Events

```csharp
// In BleService - publish RSSI updates
public event EventHandler<int>? RssiChanged;

void OnRssiChanged(Guid deviceId, int rssi)
{
    _eventMgr.Publish(rssi);
}

// Trigger from scan result
scanResult.Rssi.HasValue = 
    RssiChanged?.Invoke(this, scanResult.Rssi.Value);
```

#### ViewModel Subscribing to Events

```csharp
// In DeviceViewModel - subscribe to RSSI events
private readonly EventManager _deviceEventMgr;

public void SubscribeToEvents(EventManager eventMgr)
{
    // Type-safe subscription for RSSI updates
    _eventMgr.Subscribe<int>(rssi => 
    {
        Rssi = rssi;
        OnPropertyChanged(nameof(Rssi));
        CheckUnlockThreshold(rssi);
    });
}
```

#### Typed vs Generic Subscriptions

**Typed Subscription (Recommended for known types):**
```csharp
_eventMgr.Subscribe<int>(data => 
{
    var rssi = data;
    UpdateStatusText($"RSSI: {rssi}");
});
```

**Generic Subscription (For unknown event objects):**
```csharp
_eventMgr.Subscribe<object?>(@event => 
{
    if (@event is int rssiValue)
        Console.WriteLine($"Received RSSI: {rssiValue}");
    
    // Handle other event types if needed
});
```

---

## DeviceViewModel API

UI state management for device view.

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `StatusText` | string | Current status message ("Waiting for device...") |
| `Device` | Device? | Currently selected device |
| `Rssi` | int? | Signal strength (-90 to -30) |
| `IsMonitored` | bool | Whether device is in monitoring list |

### Commands (ICommand)

| Command | Action |
|---------|--------|
| `UnlockCommand` | Send unlock command via IBleService |
| `LockCommand` | Send lock command via IBleService |
| `ToggleMonitoringCommand` | Add/remove from monitored UUIDs |
| `ScanForDevicesCommand` | Trigger BLE scanning operation |

### ViewModel Methods

```csharp
public partial class DeviceViewModel : INotifyPropertyChanged, IDisposable
{
    // Device Selection
    public List<string> DeviceOptions { get; }  // Available device names
    public int SelectedDeviceOptionIndex { get; set; }
    
    // Helper Methods
    void SetDevice(Device? device);  // Bind device to UI
    HashSet<Guid> GetMonitoredUuids();  // Get current monitoring list
    
    // Lifecycle Management
    public void SubscribeToEvents(EventManager eventMgr);
    public void Dispose();
}
```

---

## SettingsViewModel API

Configuration management UI.

### Properties

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `CurrentUnlockRssiThreshold` | int | -60 | Unlock trigger RSSI value |
| `CurrentLockRssiTimeout` | double | 3.0 | Time before unlock after threshold |
| `AutoCheckUpdates` | bool | true | Auto-check for updates on startup |
| `UseLegacyProtocol` | bool | false | Use old BLE protocol (compatibility) |

### Commands

| Command | Action |
|---------|--------|
| `SaveCommand` | Save settings to file |
| `ResetToDefaultsCommand` | Restore factory defaults |
| `OpenDeviceViewCommand` | Navigate to device view window |

### Settings Persistence Methods

```csharp
public class SettingsViewModel : IDisposable
{
    // Load saved settings from disk
    void LoadSettings(Settings settings);
    
    // Save current settings to file
    void SaveSettings();
}
```

---

## Platform-Specific API Mappings

### macOS CoreBluetooth → Windows Bluetooth APIs

| macOS API | Swift | Windows Equivalent | .NET Namespace | Notes |
|-----------|-------|-------------------|----------------|-------|
| Find BLE devices | `CBCentralManager.ScanForPeripherals()` | `BluetoothLEDevice.FindAllAsync()` | `Windows.Devices.Bluetooth` | ✅ 100% equivalent |
| Read RSSI | `CBPeripheral.readRSSI()` | N/A (advertisement data only) | Computed from adv data | ⚠️ Partial - no per-device RSSI in Windows |
| Get device UUID | `CBPeripheral.identifier` | `BluetoothLEDevice.Guid` | ✅ 100% equivalent |
| Read service | `GattService.read()` | `GattDeviceServices.GetGattsAsync()` | ✅ Full support |
| Write characteristic | `GattCharacteristic.writeValue()` | `GattCharacteristic.WriteGattValue()` | ✅ 100% equivalent |

### macOS IOBluetooth → Windows Bluetooth APIs

| macOS API | Swift | Windows Equivalent | Notes |
|-----------|-------|-------------------|-------|
| Get device MAC | `IOBluetoothDevice.addressString` | `BluetoothDeviceInfo.DeviceAddress` | ⚠️ Limited - not all devices advertise MAC |
| Paired devices list | `IOBluetoothDevice.pairedDevices()` | N/A (Windows has no exposed pairing list) | ❌ Not available on Windows |

### macOS Notifications → Windows Toast Notifications

| macOS API | Swift | Windows Equivalent | Notes |
|-----------|-------|-------------------|-------|
| Add notification | `UNUserNotificationCenter.addRequest()` | `ToastNotificationManager.CreateToastNotification()` | ✅ 90% equivalent |
| Remove delivered | `center.removeDeliveredNotifications()` | N/A (Windows doesn't expose history) | ⚠️ Partial - cannot view past toasts |

---

## Related Documentation

| Document | Focus |
|----------|-------|
| [`ARCHITECTURE.md`](./docs/ARCHITECTURE.md) | Layer structure, data flow, platform interop details |
| [`TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) | Testing setup and execution |
| [`FEATURE_COMPARISON.md`](./docs/FEATURE_COMPARISON.md) | macOS vs. Windows feature parity |

---

Last updated: 2026-10-17
