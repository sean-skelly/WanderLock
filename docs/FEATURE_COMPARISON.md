# Feature Comparison: macOS BLEUnlock → Windows Port

**Status:** Phases 1–4 complete — simulation mode. See [`PLAN.md`](./PLAN.md) for the full parity matrix and roadmap; this document tracks what the Windows code does **today**.

---

## Overview

### Original Platform
- **macOS BLEUnlock**: CoreBluetooth + IOBluetooth, Cocoa, menu bar app (NSStatusBar)
- **Source:** `..\BLEUnlockMac\BLEUnlock`

### Target Platform  
- **Windows BLEUnlock**: WinRT `Windows.Devices.Bluetooth` LE (Phase 5), WPF + MVVM, system tray via WinForms `NotifyIcon` (Phase 7)
- **Today:** a WPF window with simulated BLE
- **Source:** `src`

---

## Feature Mapping Matrix

| Feature Category | macOS Original | Windows Port Status | Notes |
|-----------------|----------------|---------------------|-------|
| **Core BLE Scanning** | ✅ CoreBluetooth CBCentralManager | ⚠️ Simulated | Returns three fixed devices; real discovery is Phase 5 |
| **GATT Service Discovery** | ✅ CBPeripheral discoverServices | ➖ Not needed | RSSI comes from advertisements, so no GATT connection is needed (PLAN §4 Risk 3) |
| **RSSI Monitoring** | ✅ CBPeripheral readRSSI | ⚠️ Simulated | Fixed per-device values, no live stream. Phase 5 reads per-advertisement RSSI (`RawSignalStrengthInDBm`); see PLAN §4 Risk 3 |
| **MAC Address Resolution** | ✅ IOBluetooth device lookup + LE DB | ⚠️ Hash-based | Device ID = SHA-256 of the MAC, so IDs are stable across scans and restarts |
| **UUID Rotation Handling** | ✅ MAC correlation → remapMonitoredUUID | ⚠️ Partial | In-memory `MAC→UUID` map in `BleService` (not persistent); no remapping logic yet |
| **Device Monitoring List** | ✅ Set<UUID> monitoredUUIDs | ✅ Implemented | Lock-protected `HashSet<Guid>` in `BleService`; saved as `Settings.MonitoringUuids` and restored at startup |
| **Lock / Unlock** | ✅ Locks the Mac; unlocks by entering the stored password via Accessibility | ❌ Not Started | Phase 6. Decided approach: `LockWorkStation()` plus a wake/screen-blank toggle (PLAN §4 Risk 1). `BleService.Unlock()/Lock()` are console-log stubs |
| **System Tray Status** | ✅ NSStatusBar statusItem | ❌ Not Started | Phase 7 — WinForms `NotifyIcon` hosted in WPF |
| **Toast Notifications** | ✅ UNUserNotificationCenter + NSUserNotification | ⚠️ Stub | `NotificationService.ShowAsync()` does nothing visible |
| **Settings Persistence** | ✅ UserDefaults.standard | ✅ Implemented | Full `Settings` object as JSON at `%APPDATA%\BLEUnlockWin\settings.json` |
| **Device Selection** | ✅ NSMenu with checkboxes | ⚠️ Adapted | WPF `ListBox` in `MainWindow` with Start/Stop Monitoring; tray Device submenu is Phase 7 |
| **Context Menu Actions** | ✅ NSMenuItem actions | ❌ Not Started | Phase 7 — tray context menu (Lock Screen Now, settings entries, About, Quit) |
| **Auto-Check Updates** | ✅ checkUpdate.swift (GitHub API) | ⚠️ Setting only | `AutoCheckUpdates` is saved; update check not ported (Phase 10) |
| **Bluetooth Permission Recovery** | ✅ CBCentralManager state monitoring | ❌ Not Started | No adapter-state handling yet (Phase 5) |

---

## Implementation Status by Component

Coverage figures are line coverage measured 2026-12-12 (`dotnet test --coverage --coverage-output-format cobertura`).

### Implemented Components

| Component | Line coverage | Status | Notes |
|-----------|---------------|--------|-------|
| **DependencyInjection** | 100% | ✅ Complete | Composition root: one shared `BleService` (also as `IDeviceService`), `SettingsService`, `NotificationService` (also as `INotificationService`), both view models and `MainWindow` |
| **SettingsService** | 88% | ✅ Complete | Loads/saves the full `Settings` object; corrupt or missing file → defaults; registers saved monitored devices with `BleService` |
| **Device Model** | 72% | ✅ Complete | UUID-based identity, MAC address, RSSI, monitored/visible flags |
| **NotificationService** | 92% | ⚠️ Stub | Interface + no-op implementation; no real toasts yet |
| **EventManager** | 69% | ⚠️ Unused | Pub/sub helper; not wired into the app yet |

### Simulated Components

| Component | Simulation | Replaced in |
|-----------|-----------|-------------|
| **BleService.ScanForDevices()** | Waits for the scan duration (default 1.5 s, configurable) and returns three fixed devices with fixed RSSI | Phase 5 |
| **BleService.StartScanningAsync()** | Calls `ScanForDevices()` and discards the result | Phase 5 |
| **BleService.StopScanning()** | No-op (it must never clear the monitored set) | Phase 5 |
| **BleService.Unlock(Guid)** | Logs, `Thread.Sleep(500)`, returns true | Phase 6 (PC-side action, not a BLE command) |
| **BleService.Lock(Guid)** | Logs, `Thread.Sleep(300)`, returns true | Phase 6 (`LockWorkStation()`) |

### ViewModels

| ViewModel | Line coverage | What works | Gaps |
|-----------|---------------|------------|------|
| **DeviceViewModel** | 88% | Observable device list, two-way selection, `ScanForDevicesCommand` (keeps the selection across rescans), `ToggleMonitoringCommand` (saved immediately), status texts | `UnlockCommand`/`LockCommand` call the stubs above |
| **SettingsViewModel** | 77% | Loads saved values; `SaveAsync` changes only the values it exposes; `ResetToDefaultsAsync` | Exposes only the unlock threshold, auto-update and legacy-protocol flags; no view yet (Phase 8); `OpenDeviceView()` is a placeholder |

---

## macOS-Specific Features Not Yet Ported

### 1. Apple System Automation ⚠️ Partial Equivalent (SMTC)

**macOS Original:** `ManagedMediaApp`, `pauseMediaApps`  
**Windows Alternative:** SMTC — `GlobalSystemMediaTransportControlsSession.GetDefault().Pause()`  

The macOS version can pause MediaRemote apps when monitoring is active. Windows has a real equivalent: the System Media Transport Controls (SMTC) API lets us send a Pause command to the default media session, covering any app that exposes transport controls (Spotify, Edge video, etc.). Coverage is narrower than MediaRemote (only SMTC-integrated apps), but it's functional. Planned for Phase 9 per `PLAN.md`.

---

### 2. NSMenu-Based Device Selection ⚠️ Simplified UI

**macOS Original:** Complex checkbox-based menu with:
- Monitored vs. unmonitored device groups
- Persistent separator items
- Option-key detail toggle
- Real-time RSSI display in menu titles

**Windows Port today:** WPF `MainWindow.xaml` with:
- Device list (`ListBox`) showing name, MAC address and RSSI
- Status text and a Monitoring / Not monitoring indicator
- Start/Stop Monitoring and Scan for Devices buttons

**Status:** Covers the select-and-monitor flow but not the menu's richer features. The tray Device submenu with monitored checkboxes and the resolved/unresolved styling are Phase 7 (PLAN §3 C2, O8).

---

### 3. IOBluetooth MAC Resolution ⚠️ Hash-Based Fallback

**macOS Original:** Uses system daemon `/Library/Preferences/com.apple.Bluetooth.plist` and `IOBluetoothDevice.pairedDevices()` for deep Bluetooth database lookups

**Windows Port:** Limited to:
- Advertisement data where available (Phase 5)
- SHA-256-based MAC→UUID hash mapping
- No direct equivalent to macOS Bluetooth plist cache access

**Current state:** `BleService._macToUuidMap` records MAC→UUID pairs seen during scans, but only in memory; it is lost on restart. A persistent cache is planned (PLAN §4 Risk 4).

---

### 4. Screen Sleep & Display Wake Detection ❌ Not Started

**macOS Original:** Comprehensive sleep/screenshot/screen saver state tracking via:
- `NSScreen` state changes
- `NSApplication.windowIsKeyWindow` events
- Custom timers for escape retries

**Windows Port:** Nothing implemented yet. Planned as best-effort display-off handling via power-event hooks in Phase 9 (PLAN §3 C9, §4 Risk 5); waking from full system sleep is out of scope.

---

## API Mapping Status

### Core BLE APIs

| macOS API | Windows Equivalent | Status | Notes |
|-----------|-------------------|--------|-------|
| `CBCentralManager.scanForPeripherals()` | `BluetoothLEAdvertisementWatcher` / `DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelector())` | ❌ Not used yet | Simulated scan in place (Phase 5) |
| `CBPeripheral.readRSSI()` | No equivalent for connected devices; use `BluetoothLEAdvertisementReceivedEventArgs.RawSignalStrengthInDBm` per advertisement | ❌ Not used yet | Verified 2026-12-12; see PLAN §4 Risk 3 |
| Lock the screen | `LockWorkStation()` (user32 P/Invoke) | ❌ Not used yet | Phase 6 |
| MAC address resolution | SHA-256 hash of the MAC | ⚠️ Workaround | Not a 1:1 replacement for IOBluetooth lookup |

---

## Current Code Quality Metrics

### Stub/Placeholder Analysis

- **0** methods throw `NotImplementedException`
- **Stubs that look implemented:** `NotificationService.ShowAsync()/RemoveNotification()` (no-ops), `BleService.Unlock()/Lock()` (log + sleep), `SettingsViewModel.OpenDeviceView()` (placeholder)

### Test Coverage Status

| File | Line coverage |
|------|---------------|
| `DependencyInjection.cs` | 100% |
| `NotificationService.cs` | 92% |
| `SettingsService.cs` | 88% |
| `DeviceViewModel.cs` | 88% |
| `SettingsViewModel.cs` | 77% |
| `BleService.cs` | 76% |
| `Device.cs` | 72% |
| `EventManager.cs` | 69% |
| `Settings.cs` | 50% |
| `App.xaml.cs`, `MainWindow.xaml.cs` | 0% (WPF UI code, not unit-tested) |
| **Overall** | **76.9% line / 67.1% branch** |

### Test Results Summary

```
Total Tests:     118
Succeeded:       118 ✅
Failed:            0
Skipped:           0
```

---

## Remaining Implementation Work

The ordered plan is [`PLAN.md`](./PLAN.md) §5. In short:

1. **Phase 5 — Real BLE:** real discovery and a live RSSI source behind `BleService`, Bluetooth adapter-state handling, real error codes and timeouts.
2. **Phase 6 — Proximity automation:** thresholds, Delay to Lock, No-Signal Timeout, idle check and `LockWorkStation()`. Can be built now against a simulated RSSI stream.
3. **Phase 7 — Tray:** `NotifyIcon`, icon states and a context menu matching the macOS menu bar.
4. **Phase 8 — Settings UI:** a view for `SettingsViewModel`, the remaining options, and `OpenDeviceView()` navigation.
5. **Phases 9–10:** optional features, polish and release.

---

## Known Limitations & Workarounds

### 1. MAC Address Resolution Gap

**Issue:** Windows lacks direct access to macOS's Bluetooth database

**Workaround:** 
- Use advertisement data where available
- Cache discovered MAC→UUID mappings (in memory today; persistent cache planned)
- Accept reduced correlation accuracy compared to macOS

**Impact:** Users may need to re-select a device after UUID rotation if its MAC was never cached

---

### 2. RSSI Source

**Issue:** Windows has no equivalent of CoreBluetooth's `readRSSI()` for a connected device. Instead, every received advertisement carries the sender's RSSI (`RawSignalStrengthInDBm`), verified on the dev machine on 2026-12-12. Readings are noisy (about ±10 dB), so the automation engine smooths them. macOS's Passive Mode toggle (scan-only vs. connect-and-read) is therefore dropped: Windows always scans. See PLAN §4 Risk 3.

**Today:** RSSI values are fixed simulated samples, so nothing that depends on changing RSSI can be exercised in the app yet.

---

### 3. Notification System Differences

**Issue:** macOS notifications support rich media and action buttons

**Windows Equivalent:** Toast notifications support:
- Title/message pairs
- Buttons (unlock/lock actions), with limits
- Images/icons
- Scheduled/delayed delivery

**Status:** Should be adequate for BLEUnlock; not implemented yet (the service is a stub)

---

## Current State Summary

### What's Done ✅

- MVVM structure with a working DI composition root; the app starts and runs
- Scan → select → Start/Stop Monitoring flow in the main window, against simulated devices
- Settings and monitored devices saved to `%APPDATA%\BLEUnlockWin\settings.json` and restored at startup
- 118 tests, all passing

### What's Not Done ❌

- Real Bluetooth discovery and a live RSSI source (Phase 5)
- Any automatic locking or unlocking (Phase 6)
- Tray icon and menu (Phase 7)
- Settings UI (Phase 8)
- Real toast notifications

---

**Last updated:** 2026-12-12  
**Phase Status:** Phases 1–4 complete — simulation mode  
**Next Phase:** Phase 5 (real BLE) and Phase 6 (automation engine, can start now) — see PLAN §5
