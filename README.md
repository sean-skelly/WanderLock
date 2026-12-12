# BLEUnlock for Windows

A Windows port of the macOS menu bar app BLEUnlock (local source: `..\BLEUnlockMac`): lock (and optionally wake/unlock) your PC based on the proximity of a Bluetooth Low Energy (BLE) device, using RSSI signal strength as the distance proxy. Built with .NET 11 and WPF; the finished app will live in the Windows system tray.

## 📋 Overview

The plan for the port — feature parity matrix, design decisions and phased roadmap — is in [`docs/PLAN.md`](./docs/PLAN.md). This README describes what exists **today**.

### Current Status: Phases 1–4 and 6 complete, running in simulation mode (dry run)

- **Architecture:** MVVM; all services, view models and the main window are wired through a DI container (`DependencyInjection.cs`)
- **App:** A WPF window that scans for devices, lists them, and lets you start/stop monitoring a selected device. Monitored devices are saved and restored on restart. An Automation panel shows the presence state and the last lock action
- **Proximity automation (Phase 6):** a port of the macOS lock logic (median-smoothed RSSI, Delay to Lock, No-Signal Timeout, any/all device rules, idle check, lock or blank-screen strategy, suspend during system sleep). While Bluetooth is simulated it runs as a **dry run**: it reports "Would lock the PC" instead of locking
- **BLE:** Simulated. The scan returns three fixed devices ("Simulated Phone/Watch/Tag"); each monitored one sends its fixed RSSI once a second
- **Not built yet:** system tray icon and menu (Phase 7), real Bluetooth (Phase 5)
- **Tests:** 232 tests, all passing

## 🏗️ Architecture

```
┌─────────────────────────────────────┐
│           Views/WPF                 │
│  (XAML UI Components)               │
└───────────────┬─────────────────────┘
                │ data binding
                ▼
┌─────────────────────────────────────┐
│         ViewModels                  │
│  (UI State + Commands)              │
└───────────────┬─────────────────────┘
                │ constructor injection
                ▼
┌─────────────────────────────────────┐
│       Services                      │
│  (Business Logic)                   │
└───────────────┬─────────────────────┘
                │
                ▼
┌─────────────────────────────────────┐
│        Models / Data                │
│  (POCOs, No Dependencies)           │
└─────────────────────────────────────┘
```

### Key Components

| Layer | Files | Purpose |
|-------|-------|---------|
| **Composition root** | `App.xaml.cs`, `DependencyInjection.cs` | Builds the DI container and resolves `MainWindow` (there is no `StartupUri`) |
| **Models** | `Model/Device.cs`, `Model/Settings.cs`, `Model/RssiSignal.cs` | Plain data classes |
| **Services** | `Model/Services/BleService.cs`, `SettingsService.cs`, `NotificationService.cs`, `ProximityAutomationHost.cs` | BLE (simulated), settings persistence, notifications (stub), feeding RSSI samples to the proximity engine |
| **Proximity** | `Model/Proximity/ProximityEvidence.cs`, `AutomaticLockSafety.cs`, `ProximityMonitor.cs`, `ProximityAutomationEngine.cs`, `IWorkstation.cs` | Lock decision logic ported from macOS; pure and clock-injected, so fully unit-tested |
| **Platform** | `Platform/WindowsPlatform.cs`, `Platform/DryRunWorkstation.cs` | Win32: idle time, `LockWorkStation()`, display off/wake, session lock and sleep/wake events; dry-run stand-in |
| **ViewModels** | `ViewModel/DeviceViewModel.cs`, `SettingsViewModel.cs`, `AutomationViewModel.cs` | UI state and commands |
| **Views** | `MainWindow.xaml` | Device list, status, Start/Stop Monitoring and Scan buttons, Automation panel (bindings only, no click handlers) |

`BleService` and `SettingsService` are single shared instances. The `BleService` monitored-device set is the single source of truth for whether a device is monitored; `SettingsService` persists that set. `App` ticks `ProximityAutomationHost` once a second on the UI thread, so the monitor and engine are single-threaded.

## 🚀 Getting Started

### Prerequisites

1. **.NET 11 SDK** (required for the xUnit v3 MTP runner)
2. **Windows** (WPF application)
3. **Optional:** a BLE device (not used until Phase 5)

### Build

```bash
dotnet build src/BLEUnlockWin.slnx
```

### Running Tests

```bash
# Run all tests (minimal output, no artifacts)
dotnet test src\BLEUnlockWin.Tests\BLEUnlockWin.Tests.csproj --verbosity minimal

# Run with code coverage (writes TestResults/<uuid>.cobertura.xml)
dotnet test --coverage --coverage-output-format cobertura
```

**Expected result:** 232 tests, all passing.

> **Smart App Control:** If Windows Smart App Control is on, it can occasionally block a freshly built, unsigned `BLEUnlockWin.dll` from loading (Code Integrity event 3033/3077). Re-running usually succeeds once Defender has checked the new file.

### Running the Application

```bash
dotnet run --project src/BLEUnlockWin
```

The app currently opens a regular window (the tray icon arrives in Phase 7). On open it scans automatically; select a device and click **Start Monitoring** to add it to the monitored set. Monitoring **Simulated Tag** (−81 dBm, below the −80 dBm lock threshold) shows "Would lock the PC" in the Automation panel after about 5 seconds; the PC is never actually locked while Bluetooth is simulated.

### Settings File

Settings are stored as JSON at `%APPDATA%\BLEUnlockWin\settings.json` (created on first save). It holds the full `Settings` object, including the monitored device IDs. Missing or unreadable files fall back to defaults.

## 📊 Test Coverage

Measured 2026-12-12, before Phase 6, with `dotnet test --coverage --coverage-output-format cobertura`. The Phase 6 proximity classes (`ProximityEvidence`, `AutomaticLockSafety`, `ProximityMonitor`) measured 100% line coverage when added; the table has not been re-measured since.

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
| `Settings.cs` | 50% (`Validate()` untested) |
| `App.xaml.cs`, `MainWindow.xaml.cs` | 0% (WPF UI code, not unit-tested) |
| **Overall** | **76.9% line / 67.1% branch** |

See [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) for coverage workflow, the WPF STA limitation and artifact cleanup.

## 📚 Documentation

| Document | Description |
|----------|-------------|
| [`docs/PLAN.md`](./docs/PLAN.md) | Port plan: parity matrix, design decisions, phased roadmap |
| [`docs/ARCHITECTURE.md`](./docs/ARCHITECTURE.md) | System design, layer structure, data flow diagrams |
| [`docs/API-DESIGN.md`](./docs/API-DESIGN.md) | Interface definitions, service contracts, API mappings |
| [`docs/FEATURE_COMPARISON.md`](./docs/FEATURE_COMPARISON.md) | macOS vs. Windows feature parity, implementation status |
| [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) | Testing setup, coverage, execution commands |

## 🔄 Simulation Mode

Until Phase 5, `BleService` simulates Bluetooth:

- `ScanForDevices()` waits for a simulated scan duration (1.5 s by default; tests pass `TimeSpan.Zero`) and returns three fixed devices with static MAC addresses and fixed RSSI values. Device IDs are derived from the MAC (SHA-256), so they are stable across scans and restarts.
- `EmitSimulatedSamples()` sends each monitored simulated device's fixed RSSI (Phone −52, Watch −67, Tag −81 dBm) once a second through `RssiSampleReceived`, the same event the Phase 5 advertisement watcher will raise.
- The automation engine uses `DryRunWorkstation`, which reports actions instead of performing them, so fixed simulated values can never lock the real PC. `DependencyInjection.cs` switches to `WindowsWorkstation` together with real Bluetooth in Phase 5.

Per [`docs/PLAN.md`](./docs/PLAN.md) §4 Risk 1, the real "lock" is `LockWorkStation()` on the PC and "unlock" is a wake/screen-blank strategy — the BLE device is only an RSSI source, not something we send commands to.

## 🛠️ Development Guidelines

### Test-Driven Development (TDD)

All new code must have corresponding tests:
1. **Red:** Write failing test first
2. **Green:** Implement minimum code to pass
3. **Refactor:** Improve while maintaining green tests

See [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) for TDD workflow and coverage targets.

### Platform Constraints

| Constraint | Impact | Workaround |
|------------|--------|------------|
| WPF STA requirement | Windows can't be constructed in unit tests | Keep logic in ViewModels/services; tests check the DI registration of `MainWindow` without constructing it |
| No real BLE yet | Scan and RSSI are simulated | Services are injected, so logic is testable against simulated data |
| Windows-only | Some macOS features have no equivalent | See `docs/PLAN.md` §3 "Not portable" |

## 📦 Project Structure

```
BLEUnlockWin/
├── src/
│   ├── BLEUnlockWin.slnx             # Solution file
│   ├── BLEUnlockWin/                 # Main application
│   │   ├── App.xaml(.cs)             # Startup: builds DI container, shows MainWindow
│   │   ├── DependencyInjection.cs    # Service registrations (composition root)
│   │   ├── EventManager.cs           # Pub/sub helper (not yet used by the app)
│   │   ├── MainWindow.xaml(.cs)      # Main UI
│   │   ├── Model/                    # Device, Settings, RssiSignal
│   │   │   ├── Proximity/            # Proximity evidence, monitor, automation engine (Phase 6)
│   │   │   └── Services/             # BleService, SettingsService, NotificationService, ProximityAutomationHost
│   │   ├── Platform/                 # Win32 idle/lock/display/power, DryRunWorkstation
│   │   └── ViewModel/                # DeviceViewModel, SettingsViewModel, AutomationViewModel
│   └── BLEUnlockWin.Tests/           # Test project (232 tests)
│       ├── DependencyInjectionTests.cs
│       ├── EventManagerTests.cs
│       ├── Model/                    # Model tests
│       │   ├── Proximity/            # Proximity engine tests (fake clock)
│       │   └── Services/             # Service tests
│       ├── Platform/                 # Platform tests
│       └── ViewModel/                # ViewModel tests
├── docs/                             # Plan and technical documentation
├── global.json                       # Selects the Microsoft Testing Platform runner
├── .gitignore
└── README.md
```

## 🐛 Known Limitations

1. **BLE is simulated.** No real devices are discovered and RSSI values never change.
2. **Automation is a dry run** until real Bluetooth arrives (Phase 5), and there is **no tray icon** yet (Phase 7).
3. **Notifications are a stub.** `NotificationService.ShowAsync()` does nothing visible.
4. **Settings UI doesn't exist yet.** `SettingsViewModel` is registered and tested but has no view (Phase 8).
5. **The MAC→UUID map is in memory only** (not persisted); see `docs/PLAN.md` §4 Risk 4.
6. **`Newtonsoft.Json` is referenced but unused**: persistence uses `System.Text.Json`.

## 🎯 Next Steps

The roadmap in [`docs/PLAN.md`](./docs/PLAN.md) §5 replaces the earlier phase list in this README:

| Phase | Name |
|-------|------|
| 5 | Real BLE hardware integration (live device list and RSSI source) |
| 6 ✅ | Proximity automation engine (thresholds, Delay to Lock, No-Signal Timeout, idle check, `LockWorkStation()`) — dry run until Phase 5 |
| 7 | System tray experience parity |
| 8 | Settings & options UI |
| 9 | Advanced/optional features (scripts, pause media, screen off, wake) |
| 10 | Polish & release |

## 📄 License

MIT License - See LICENSE file for details.

## 🙏 Credits

- **Original macOS BLEUnlock:** Takeshi Sone / Skyearn
- **Windows Port:** .NET 11 + WPF + MVVM pattern
- **Test Framework:** xUnit v3 with Microsoft Testing Platform (MTP)

---

**Phase Status:** Phases 1–4 and 6 complete — simulation mode, automation dry run  
**Last Updated:** December 12, 2026
