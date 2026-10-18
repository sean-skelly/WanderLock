# Architecture Document - BLEUnlock Windows Port

This document outlines the architecture for the Windows port of macOS BLEUnlock, built using .NET 10, WPF, and MVVM pattern.

**Platform:** Windows (.NET 10, WPF, WinForms integration)  
**Pattern:** MVVM (Model-View-ViewModel)  
**Test Framework:** xUnit v3 MTP with Microsoft Testing Platform  

---

## Overview

The application is a system tray app that monitors Bluetooth Low Energy (BLE) devices and triggers unlock/lock actions based on proximity detection. It follows a layered architecture with clear separation of concerns.

### Original macOS BLEUnlock Reference
- **Source:** `..\BLEUnlockMac\BLEUnlock`
- **Core Files:**
  - `BLE.swift` - Complete BLE scanning, GATT operations, RSSI monitoring, MAC correlation
  - `AppDelegate.swift` - System tray management, device menu with checkbox states, notifications
  - `LEDeviceInfo.swift` - Device information handling (UUIDs, services)
  - `checkUpdate.swift` - Update checking logic (not yet ported)

---

## Layer Architecture

### 1. Models Layer (Data)

Pure data classes with no dependencies or business logic.

| Class | File | Purpose |
|-------|------|---------|
| `Device` | `Models/Device.cs` | BLE device model (UUID, name, MAC address, RSSI) |
| `Settings` | `Models/Settings.cs` | Application configuration |

**Key Features:**
- Immutable where possible
- No framework dependencies
- Pure POCOs for serialization/persistence

### Cross-Cutting: Device Identity Management

The architecture uses **MAC address correlation** to handle UUID rotations:

```
macOS Original Flow:
1. BLE.swift maintains Set<UUID> monitoredUUIDs
2. On RSSI update, check if MAC correlates to known device
3. remapMonitoredUUID() handles UUID→newUUID mapping via IOBluetooth lookups
4. Caches MAC addresses in Settings (deviceMACs: [String: UUID])

Windows Port Flow:
1. Device.Id (Guid) ↔ macOS uuid: UUID ✅
2. Device.Address (string) ↔ macAddr: String ✅
3. Settings.DeviceMacMappings ↔ deviceMACs dictionary ✅
4. IBleService.GetUuidFromMac() ↔ remapMonitoredUUID logic ⚠️ Partial
```

---

### 2. Services Layer (Business Logic)

Business logic wrapped in interfaces for testability and dependency injection.

#### Service Interfaces

| Interface | File | Responsibilities |
|-----------|------|------------------|
| `IBleService` | `Services/Interfaces/IBleService.cs` | Bluetooth scanning, device monitoring, unlock/lock commands |
| `ITrayIconService` | `Services/Interfaces/ITrayIconService.cs` | System tray icon display and context menu management |
| `INotificationService` | `Services/Interfaces/INotificationService.cs` | Toast/notification delivery |
| `SettingsService` | `Services/SettingsService.cs` | Configuration persistence (singleton pattern) |

**Key Features:**
- All interfaces follow dependency inversion principle
- Concrete implementations in `Services/` folder
- Thread-safe operations for BLE scanning and notifications

---

### 3. Event System (Cross-Cutting Concern)

Pub/Sub event management using the EventManager pattern. See detailed usage below.

#### EventManager Interface

```csharp
public class EventManager : IDisposable
{
    // Subscribe to typed events
    void Subscribe<T>(Action<T> handler);
    
    // Subscribe to generic events  
    void Subscribe(Action<object?> handler);
    
    // Publish events
    void Publish(object? data);
    
    // Unsubscribe handlers
    void Unsubscribe<T>();
}
```

**Usage Pattern:**
```csharp
// Subscribe to device update events (typed)
_deviceEventMgr.Subscribe<int>(data => {
    var rssi = (int)data;
    UpdateUIWithRSSI(rssi);
});

// Subscribe to generic events
_eventMgr.Subscribe(obj => HandleGenericEvent(obj));

// Publish RSSI updates from BLE service
_bleService.Publish(scanResult.Rssi.Value);
```

**Benefits:**
- Loose coupling between services and ViewModels
- Easy to add new event subscribers without modifying publishers
- Supports both typed and generic event patterns

---

### 4. ViewModels Layer (UI State)

MVVM pattern for managing UI state and user interactions.

| ViewModel | File | Responsibilities |
|-----------|------|------------------|
| `DeviceViewModel` | `ViewModel/DeviceViewModel.cs` | Device selection, status display, unlock/lock commands |
| `SettingsViewModel` | `ViewModel/SettingsViewModel.cs` | Settings UI state, configuration management |

**DeviceViewModel Commands:**
- `UnlockCommand` - Send unlock command to device
- `LockCommand` - Send lock command to device  
- `ToggleMonitoringCommand` - Enable/disable device monitoring
- `ScanForDevicesCommand` - Trigger device scan

**SettingsViewModel Commands:**
- `SaveCommand` - Persist configuration changes
- `ResetToDefaultsCommand` - Reset to factory defaults
- `OpenDeviceViewCommand` - Navigate to device view

---

### 5. Views Layer (User Interface)

XAML-based WPF user interface components.

| View | File | Content |
|------|------|---------|
| `MainWindow` | `MainWindow.xaml`/`.cs` | Device picker, status display, control buttons, tray menu |

---

## Dependency Flow

```
┌─────────────────────────────────────┐
│           Views/WPF                 │
│  (XAML UI Components)               │
└───────────────┬─────────────────────┘
                │ uses/view binds to
                ▼
┌─────────────────────────────────────┐
│         ViewModels                  │
│  (UI State + Commands)              │
└───────────────┬─────────────────────┘
                │ depends on/IQueryable of
                ▼
┌─────────────────────────────────────┐
│       Services (Interfaces)         │
│  (Business Logic - Abstract)        │
└───────────────┬─────────────────────┘
                │ concrete implementations
                ▼
┌─────────────────────────────────────┐
│        Models / Data                │
│  (POCOs, No Dependencies)           │
└─────────────────────────────────────┘
```

### Cross-Cutting: Event Manager

All layers subscribe to events for decoupled communication:

```
Views ───┐
         ├──► EventManager ◄─── Services
ViewModels ─┘                     │
                                   ▼
                              Models
```

---

## Platform-Specific Interop Layer

Windows-specific implementations that bridge .NET APIs with platform features.

### 1. Bluetooth LE API Integration

**Namespace:** `Windows.Devices.Bluetooth`  
**Key Classes:**
- `BluetoothLEDevice` - Device abstraction
- `GattDeviceServices` - Service discovery
- `GattCharacteristic` - Characteristic read/write operations

**Scanning Operations:**
```csharp
// Find all BLE devices in range
var bleDevice = await BluetoothLEDevice.FindAllAsync(
    options: new BluetoothConnectionPreFilterOptions { 
        MaximumReportInterval = TimeSpan.FromSeconds(1)
    });
```

**Key Features:**
- GATT service/characteristic scanning for device identification
- MAC address resolution for persistent device tracking
- RSSI (signal strength) monitoring via advertisement data

### 2. System Tray Integration

**Implementation:** WPF with WinForms integration  
**Namespace:** `System.Windows.Forms`

**Key Components:**
- `TrayIcon` - Status icon in system tray
- `ContextMenuStrip` - Right-click menu for actions

**Features:**
- Left-click: Open main window
- Context menu: Unlock, Lock, Settings, Exit
- Tooltip display with status information

### 3. Notification System

**Primary:** Windows Toast Notifications  
**Namespace:** `Windows.UI.Notifications`  
**Fallback:** WPF `ToastNotificationManager`

**Supported Formats:**
- Toast notifications for unlock/lock events
- Scheduled/delayed notifications
- Persistent notification history in Settings

---

## Cross-Cutting Concerns

### Error Handling Strategies

The architecture implements several error handling patterns:

#### 1. BLE Operation Errors

| Scenario | Handler | Recovery Strategy |
|----------|---------|-------------------|
| Scanning disabled | `BluetoothLEDevice.ScanFailedEventArgs` | Retry with exponential backoff |
| GATT characteristic write failure | Try-catch in `Unlock()`/`Lock()` | Log error, notify user via toast |
| Device not found | Check `GetMonitoredUuids()` before operation | Re-scan to refresh device list |

#### 2. Network/Permission Errors

| Scenario | Handler | Recovery Strategy |
|----------|---------|-------------------|
| Bluetooth permission revoked | Monitor `CBCentralManager` state changes (macOS) / Windows event hooks | Notify user to re-enable Bluetooth permissions |
| Settings file read failure | Default to factory settings | Log warning, continue with defaults |

#### 3. Event System Error Handling

```csharp
// Thread-safe event publishing with null handler check
void Publish(object? data)
{
    if (_handlers == null || _handlers.Count == 0) return;
    
    try {
        foreach (var handler in _handlers) {
            handler(data); // Each handler is invoked on its own thread
        }
    } catch (Exception ex) {
        // Log error but don't crash the publisher
        ErrorLogger.Log("EventManager error: " + ex.Message);
    }
}
```

---

### Data Flow Examples

#### Unlock Trigger Flow

```
1. BLE Service detects RSSI > unlock threshold
   │
2. Publishes event via EventManager
   ▼
3. DeviceViewModel subscribes to RSSI events
   │
4. Updates UI with new RSSI value
   │
5. Checks if timeout has passed (Settings.SignalTimeout)
   │
6. If yes, calls UnlockCommand
   ▼
7. Calls IBleService.Unlock(deviceId)
   │
8. IBleService sends unlock command via GATT
   │
9. Displays toast notification "Device Unlocked"
```

#### Device Monitoring Flow

```
1. User selects device in MainWindow
   │
2. DeviceViewModel adds UUID to monitoring list
   │
3. Publishes event to EventManager
   ▼
4. IBleService subscribes and adds to monitored set
   │
5. BLE Service starts scanning for this device
   │
6. On device discovery:
   - Updates MAC→UUID mapping (SettingsService)
   - Shows in DeviceViewModel
   │
7. Displays device in UI with current RSSI
```

#### UUID Rotation Handling Flow

```
1. Device UUID changes (from A to B)
   │
2. BLE scans and discovers new UUID (B)
   │
3. Checks advertisement MAC address
   ▼
4. IBleService.GetUuidFromMac(macAddress) called
   │
5. Settings.DeviceMacMappings lookup performed
   - Returns old UUID (A) if MAC previously cached
   │
6. remapMonitoredUUID() equivalent logic executed
   - Updates monitoring list from A → B
   │
7. Persistent tracking maintained across sessions
```

---

### Lifecycle Management

#### Application Startup

```
1. Main app initializes
   │
2. Creates SettingsService (singleton)
   │
3. Loads saved settings from file
   │
4. Initializes EventManager
   │
5. Instantiates ViewModels (injected Services)
   │
6. Shows MainWindow
   │
7. Registers TrayIcon click handler → opens MainWindow
```

#### Application Shutdown

```
1. User closes app / Exit selected
   │
2. Saves settings to file
   │
3. Unsubscribes from all events (cleanup)
   │
4. Disposes ViewModels (disables commands)
   │
5. Stops BLE scanning
   │
6. Hides TrayIcon
   │
7. Exits process
```

---

### Event System - Detailed Architecture

The EventManager implements a simple pub/sub pattern with typed and generic subscriptions.

**Subscription Types:**

1. **Typed Subscriptions:**
   ```csharp
   _eventMgr.Subscribe<int>(rssi => { /* type-safe handling */ });
   ```

2. **Generic Subscriptions:**
   ```csharp
   _eventMgr.Subscribe(obj => { /* handle any object */ });
   ```

**Thread Safety:**
- Publishers can call `Publish()` from any thread (BLE scanning, UI events)
- Handlers are invoked on the thread that publishes
- ViewModels should use async/await or Dispatcher for UI updates if needed

**Memory Management:**
```csharp
// Proper disposal pattern
public class DeviceViewModel : IDisposable
{
    private readonly EventManager _deviceEventMgr;
    
    public void SubscribeToEvents(EventManager eventMgr)
    {
        _deviceEventMgr = eventMgr;
        // Register subscriptions
    }
    
    public void Dispose()
    {
        // Unsubscribe to prevent memory leaks
        _deviceEventMgr.Unsubscribe<int>();
    }
}
```

---

## Configuration & Persistence

### Settings Structure

| Setting | Property/Field | Type | Default |
|---------|----------------|------|---------|
| Unlock RSSI Threshold | `Settings.UnlockRSSIThreshold` | int | -60 dBm |
| Lock RSSI Threshold | `Settings.LockRSSIThreshold` | int | -80 dBm |
| Signal Timeout | `Settings.SignalTimeout` | double | 3.0 seconds |
| Proximity Timeout | `Settings.ProximityTimeout` | double | 5.0 seconds |
| Auto-check Updates | `SettingsViewModel.AutoCheckUpdates` | bool | true |
| Legacy Protocol | `SettingsViewModel.UseLegacyProtocol` | bool | false |

### Persistence Location

- **File:** `%APPDATA%\BLEUnlockWin\settings.json`
- **Format:** JSON via Newtonsoft.Json
- **Structure:** Preserves macOS compatibility where possible

---

## Testing Strategy

See [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) for complete testing and coverage setup details.

### Unit Tests (Testability Design)

- Model validation and business logic (no mocks needed)
- Service interface implementations (mocked with Moq)
- Configuration parsing and validation

**Test Files:**
- `src/BLEUnlockWin.Tests/DeviceTests.cs`
- `src/BLEUnlockWin.Tests/SettingsServiceTests.cs`

### Integration Tests

- Tray icon lifecycle (create/show/hide/dispose)
- Notification delivery (toast creation)
- Settings persistence (load/save cycles)

### Test Framework Configuration (xUnit v3 MTP on .NET 10)

**Key Features:**
- xUnit v3 v4.0.2 with Microsoft Testing Platform runner
- Mock framework: Moq v4.21.0
- Code coverage via `Microsoft.Testing.Extensions.CodeCoverage` v18.12.0

**Test Execution:**
```bash
# Run all tests (MTP runner on .NET 10)
dotnet test src\BLEUnlockWin.Tests\BLEUnlockWin.Tests.csproj --verbosity minimal

# Run with code coverage
dotnet test --coverage --coverage-output-format cobertura
```

**Test Count:** 72 tests total  
**Code Coverage Target:** 90% line coverage

### What We Skip

- Real BLE device testing (requires hardware)
- End-to-end user flow testing (UI automation complexity)

---

## Future Considerations

### Planned Features

- Support for multiple monitored devices simultaneously
- Automatic device re-discovery after UUID rotation (using MAC address correlation)
- Persistent MAC→UUID mapping via `SettingsService.DeviceMacMappings`
- Enhanced error handling and retry logic for BLE operations
- Cross-device synchronization (cloud backup for settings/monitored devices)

### Architecture Enhancements

- Event sourcing pattern for audit trail
- Async/await best practices across all layers
- Better separation of scanning vs. monitoring logic
- Platform abstraction layer for Bluetooth APIs

---

## Related Documentation

| Document | Focus |
|----------|-------|
| [`API-DESIGN.md`](./docs/API-DESIGN.md) | Detailed API mappings (macOS→Windows), interface signatures, property definitions |
| [`TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) | Testing setup, code coverage, execution commands |
| [`FEATURE_COMPARISON.md`](./docs/FEATURE_COMPARISON.md) | macOS vs. Windows feature parity |

---

Last updated: 2026-10-17
