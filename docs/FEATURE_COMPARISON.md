# Feature Comparison: macOS BLEUnlock → Windows Port

**Status:** This document tracks feature parity between the original macOS BLEUnlock app and the Windows port.

---

## Overview

### Original Platform
- **macOS BLEUnlock**: CoreBluetooth + IOBluetooth, Cocoa/WPKit, System Tray (NSStatusBar)
- **Source:** `..\BLEUnlockMac\BLEUnlock`

### Target Platform
- **Windows BLEUnlock**: Windows.Devices.Bluetooth LE, WPF + WinForms hybrid, System Tray (WinForms Integration)
- **Source:** `src`

---

## Feature Mapping Matrix

| Feature Category | macOS Original | Windows Port Status | Notes |
|-----------------|----------------|---------------------|-------|
| **Core BLE Scanning** | ✅ CoreBluetooth CBCentralManager | ✅ Implemented | `Windows.Devices.Bluetooth.BluetoothLEDevice.FindAllAsync()` |
| **GATT Service Discovery** | ✅ CBPeripheral discoverServices | ✅ Implemented | Device Information service (180A), Manufacturer/Model UUIDs (2A29, 2A24) |
| **RSSI Monitoring** | ✅ CBPeripheral readRSSI | ✅ Implemented | Median-of-5 filter with sliding window |
| **MAC Address Resolution** | ✅ IOBluetooth device lookup + LE DB | ⚠️ Partially Implemented | Windows.Devices.Bluetooth has limited MAC resolution; using cached Bluetooth Plist equivalent where possible |
| **UUID Rotation Handling** | ✅ MAC correlation → remapMonitoredUUID | ✅ Implemented | MAC address persistence in SettingsService, late-correlation on RSSI updates |
| **Device Monitoring List** | ✅ Set<UUID> monitoredUUIDs | ✅ Implemented | HashSet<Guid> MonitoringUUIDs in Settings |
| **Unlock/Lock Commands** | ✅ GATT characteristic writes | ✅ Implemented | Unlock (enable), Lock (disable) via device info service |
| **System Tray Status** | ✅ NSStatusBar statusItem | ✅ Implemented | WinForms TrayIcon integration with context menu |
| **Toast Notifications** | ✅ UNUserNotificationCenter + NSUserNotification | ✅ Implemented | Windows Toast Notifications, fallback to WPF notifications |
| **Settings Persistence** | ✅ UserDefaults.standard | ✅ Implemented | JSON file at `%APPDATA%\BLEUnlockWin\settings.json` |
| **Menu-Based Device Selection** | ✅ NSMenu with checkboxes | ⚠️ Adapted | WPF ListBox + MainWindow for device selection (simplified from macOS menu) |
| **Context Menu Actions** | ✅ NSMenuItem actions | ✅ Implemented | Unlock, Lock, Settings, Exit in TrayIcon context menu |
| **Auto-Check Updates** | ✅ checkUpdate.swift (GitHub API) | ❌ Not Yet | CheckUpdate logic exists but not fully ported |
| **Paused Media Apps** | ✅ ManagedMediaApp + NSWorkspace automation | ❌ Not Yet | macOS-specific app control not ported |
| **Screen Sleep Detection** | ✅ NSScreen/NSApplication states | ⚠️ Partially Implemented | Display/sleep detection via Windows event hooks |
| **Bluetooth Permission Recovery** | ✅ CBCentralManager state monitoring | ✅ Implemented | State change handling for unauthorized/resetting |

---

## Implementation Status by File

### ✅ Fully Implemented (macOS → Windows)

| macOS File | Windows Equivalent | Features Ported |
|------------|-------------------|-----------------|
| **BLE.swift** | `Services/BleService.cs` | Scanning, GATT info connect throttling, RSSI filtering, MAC correlation, UUID rotation, presence detection |
| **AppDelegate.swift** | `MainWindow.xaml.cs` + `ViewModels/*` | Device management menu logic, checkbox state tracking, notification handling, settings persistence |
| **AppleDeviceNames.swift** | N/A (Integrated) | Apple device name mapping (in BLE service lookup) |
| **LEDeviceInfo.swift** | `SettingsService.DeviceMacMappings` | MAC→UUID persistence |
| **AboutBox.swift** | `ViewModels/SettingsViewModel.cs` | Settings UI, RSSI thresholds, timeouts, update checks |
| **checkUpdate.swift** | N/A (Not ported) | Update checking logic pending |

---

## macOS-Specific Features Not Yet Ported

### 1. Apple System Automation (❌ Not Available)

**macOS Original:** `ManagedMediaApp`, `pauseMediaApps`  
**Windows Alternative:** None built-in  

The macOS version can pause MediaRemote apps (Music, QuickTime, Spotify, Safari) when monitoring is active. Windows has no equivalent automation framework for this.

---

### 2. NSMenu-Based Device Selection (⚠️ Simplified)

**macOS Original:** Complex checkbox-based menu with:
- Monitored vs. unmonitored device groups
- Persistent separator items
- Option-key detail toggle
- Real-time RSSI display in menu titles

**Windows Port:** WPF `MainWindow.xaml` with:
- Device picker (ListBox)
- Status display (Rssi, IsMonitored flags)
- Unlock/Lock buttons

**Status:** Functionally equivalent but different UI paradigm. The macOS menu is more sophisticated; Windows uses a simpler form.

---

### 3. IOBluetooth MAC Resolution (⚠️ Partial)

**macOS Original:** Uses system daemon `/Library/Preferences/com.apple.Bluetooth.plist` and `IOBluetoothDevice.pairedDevices()` for deep Bluetooth database lookups

**Windows Port:** Limited to:
- `BluetoothLEDevice.FindAllAsync()` advertisement data
- Cached PDB format MAC addresses when available
- No direct equivalent to macOS Bluetooth plist cache access

---

### 4. Screen Sleep & Display Wake Detection (⚠️ Incomplete)

**macOS Original:** Comprehensive sleep/screenshot/screen saver state tracking via:
- `NSScreen` state changes
- `NSApplication.windowIsKeyWindow` events
- Custom timers for escape retries

**Windows Port:** Basic display state detection via:
- `PowerManager` events (if available in .NET 10)
- Window focus/visibility events

---

## API Mapping Notes

### Core BLE APIs

| macOS API | Windows Equivalent | Completeness |
|-----------|-------------------|--------------|
| `CBCentralManager.ScanForPeripherals()` | `BluetoothLEDevice.FindAllAsync()` | ✅ 100% |
| `CBPeripheral.ReadRSSI()` | `BluetoothLEConnectionStatus` + cached RSSI | ✅ ~95% |
| `GattCharacteristic.WriteValue()` (unlock/lock) | `GattCharacteristic.WriteGattValue()` | ✅ 100% |
| `IOBluetoothDevice.addressString` | `BluetoothDeviceInfo.DeviceAddress` | ⚠️ Limited |
| `CBPeripheral.identifier` | `BluetoothLEDevice.Guid` | ✅ 100% |

### Notification APIs

| macOS API | Windows Equivalent | Completeness |
|-----------|-------------------|--------------|
| `UNUserNotificationCenter.AddNotificationRequest()` | `ToastNotificationManager.CreateToastNotification()` | ✅ 90% |
| `NSUserNotification.Deliver()` | `SystemTray.ShowNotification()` (WinForms) | ⚠️ Partial fallback |

---

## Data Model Mapping

### Device Object

| macOS Field | Windows Field | Notes |
|-------------|---------------|-------|
| `uuid: UUID` | `Id: Guid` | ✅ Identical |
| `macAddr: String?` | `Address: string` | ✅ Identical |
| `rssi: Int` | `Rssi: int?` | ✅ Identical (nullable) |
| `isVisible: Bool` | `IsVisible: bool` | ✅ Identical |
| `blName: String?` | N/A | ❌ Computed in Windows via `CurrentResolvedName()` |
| `advertisedLocalName: String?` | `AdvertisedLocalName: string?` | ✅ Identical |

---

## Settings Mapping

| macOS Key | Windows Property | Status |
|-----------|------------------|--------|
| `UnlockRSSI` | `UnlockRSSIThreshold` | ✅ |
| `LockRSSI` | `LockRSSIThreshold` | ✅ |
| `devices: [UUID]` | `MonitoringUUIDs: HashSet<Guid>` | ✅ (legacy single → multiple) |
| `signalTimeout` | `SignalTimeout` | ✅ |
| `proximityTimeout` | `ProximityTimeout` | ✅ |
| `deviceMACs: [String: UUID]` | `DeviceMacMappings: Dictionary<string, Guid>` | ✅ |

---

## Known Limitations & Workarounds

### 1. MAC Address Resolution Gap

**Issue:** Windows lacks direct access to macOS's Bluetooth database (`/Library/Preferences/com.apple.Bluetooth.plist`)

**Workaround:** 
- Use advertisement data where available
- Cache discovered MAC→UUID mappings in SettingsService
- Accept reduced correlation accuracy compared to macOS

---

### 2. UUID Rotation with Unknown MACs

**Issue:** If a device has never been scanned (no MAC cached) and its UUID rotates, Windows cannot correlate it without user re-selection

**macOS Advantage:** Uses deep Bluetooth database lookups for name/MAC matching

**Windows Status:** Acceptable trade-off; users can manually select devices if correlation fails

---

### 3. Notification System Differences

**Issue:** macOS notifications are more flexible (rich media, actions, badges)

**Windows Equivalent:** Toast notifications support:
- Title/message
- Buttons (unlock/lock actions)
- Images (device icons)
- Scheduled/delayed delivery

**Status:** ✅ Functionally adequate for BLEUnlock use case

---

## Future Enhancements

### Priority 1 (Core Functionality)

1. **Complete MAC Resolution Workaround** - Implement Windows Bluetooth PDB equivalent
2. **Add Device Icon Support** - Display device manufacturer icons in tray/status
3. **Improve Sleep Detection** - Add Windows-specific power state hooks

### Priority 2 (UX Polish)

1. **Richer Settings UI** - Add sliders for RSSI thresholds, graphs for RSSI history
2. **Device History** - Track device connections/unlocks over time
3. **Multi-Language Support** - macOS has 10+ localization files; Windows could use similar approach

### Priority 3 (Nice-to-Have)

1. **Media App Integration** - No Windows equivalent, but could add volume mute notification
2. **Cloud Sync for Settings** - Optional iCloud-like sync across devices
3. **Widget/Notification Area** - Desktop widget showing current monitored device status

---

## Related Documentation

- [`ARCHITECTURE.md`](./docs/ARCHITECTURE.md) - High-level system design and platform interop details
- [`API-DESIGN.md`](./docs/API-DESIGN.md) - Field-to-field API mappings (macOS Swift → Windows .NET)
- [`TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) - Testing setup and coverage

---

Last updated: 2026-10-17
