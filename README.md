# BLEUnlock for Windows

A Windows port of the macOS menu bar app BLEUnlock (local source: `..\BLEUnlockMac`): lock (and optionally wake/unlock) your PC based on the proximity of a Bluetooth Low Energy (BLE) device, using RSSI signal strength as the distance proxy. Built with .NET 11 and WPF; like the Mac app lives in the menu bar, this one lives in the Windows notification area (system tray).

## 📋 Overview

The plan for the port — feature parity matrix, design decisions and phased roadmap — is in [`docs/PLAN.md`](./docs/PLAN.md). This README describes what exists **today**.

### Current Status: Phases 1–9 complete, 10 and 12 under way; real Bluetooth, automation in dry run

- **Architecture:** MVVM; all services, view models and the main window are wired through a DI container (`DependencyInjection.cs`)
- **App (Phase 7):** a tray app, run from its notification-area icon like the Mac's menu bar item. The menu shows the monitored device's signal and presence, lists nearby devices (click to monitor), and holds every setting (thresholds, any/all devices, Delay to Lock, No-Signal Timeout, prevent locking while in use, lock vs. display off, Launch at Login). An optional **Status Window…** shows the device list and the automation panel. Single instance; only **Quit** ends it
- **Proximity automation (Phase 6):** a port of the macOS lock logic (median-smoothed RSSI, Delay to Lock, No-Signal Timeout, any/all device rules, idle check, lock or blank-screen strategy, suspend during system sleep or while Bluetooth is off). It runs as a **dry run**: it reports "Would lock the PC" instead of locking, until real readings have been checked
- **BLE (Phase 5):** real. The WinRT advertisement watcher scans continuously; the device list shows devices heard in the last 30 s with live RSSI. Run with `--simulate` for the three fixed simulated devices
- **Around a lock (Phase 9):** a Windows notification after each automatic lock ("Device is away" / "Signal is lost"), withdrawn when the device returns (**Notify on Lock**, on by default), a "Last lock" line in the menu with the time and reason, and a one-time warning when Bluetooth is off; Turn Off Screen on Lock; Use Screensaver to Lock; Pause Media While Locked (System Media Transport Controls, resumed after unlock); a PowerShell event script at `%APPDATA%\BLEUnlockWin\event.ps1` run on `away` and `lost`; a Minimum RSSI filter for the device list. In dry run, notifications say what would have happened, and media and the script are left alone
- **Device identification (Phase 10, partly):** a paired device's rotating addresses are recognised once its key is known; devices with rotating addresses are listed in grey, Shift shows addresses and IDs, and names follow the Mac's rules. Importing the key after pairing waits for a paired iPhone
- **Updates (Phase 12):** the macOS update check (daily, at startup and after unlock; Updates submenu with Check for Updates…), built but switched off while the GitHub repository is private (`DependencyInjection.UpdateChecksEnabled`)
- **Languages (Phase 12):** all UI text in `Localization/Strings.resx`, translations in `Strings.<language>.resx`; the app follows the Windows display language. The macOS translations (Danish, German, Japanese, Norwegian, Swedish, Turkish, Simplified Chinese) are imported where the English matches; the rest shows in English. Scripts in `tools/` export and import CSV files for translators (see [`docs/LOCALIZATION.md`](./docs/LOCALIZATION.md))
- **About and icons (Phase 12):** an About window like the Mac's (version, credits with links to the macOS originals, the MIT licence, Visit Homepage / Release Notes); the Mac's padlock artwork for the tray icon (filled while the device is close, in the taskbar's colour) and the app icon (`Assets/BLEUnlockWin.ico`, made by `tools/MakeAppIcon.cs`)
- **Not built yet:** the key import (Phase 10), real unlock (Phase 11), packaging (Phase 12)
- **Tests:** 497 tests, all passing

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
| **Composition root** | `App.xaml.cs`, `DependencyInjection.cs` | Single-instance check, builds the DI container, creates the tray icon and starts the 1 Hz automation tick; no window at startup (no `StartupUri`) |
| **Models** | `Model/Device.cs`, `Model/Settings.cs` | Plain data classes |
| **Bluetooth** | `Model/Bluetooth/DeviceIdentity.cs`, `ResolvablePrivateAddress.cs`, `DeviceNaming.cs`, `SimulatedAdvertisementSource.cs` | Addresses and stable device IDs, paired-address resolution, macOS naming rules, the `--simulate` devices |
| **Services** | `Model/Services/BleService.cs`, `SettingsService.cs`, `SettingsBinding.cs`, `ProximityAutomationHost.cs`, `LockNotifier.cs` (Windows toasts), `MediaPauser.cs`, `EventScript.cs`, `UpdateChecker.cs`, `AutomaticUpdateChecks.cs` | BLE scanning and the monitored set (`IBleService`), settings persistence (`ISettingsService`) and applying them, feeding RSSI samples to the proximity engine; around a lock: notifications, pausing media, the event script; update checks against GitHub releases |
| **Localization** | `Localization/IStrings.cs`, `ResourceStrings.cs`, `TExtension.cs`, `Strings*.resx` | UI text by key, injected as `IStrings`; `{loc:T key}` in XAML |
| **Proximity** | `Model/Proximity/ProximityEvidence.cs`, `AutomaticLockSafety.cs`, `ProximityMonitor.cs`, `ProximityAutomationEngine.cs`, `IWorkstation.cs` | Lock decision logic ported from macOS; pure and clock-injected, so fully unit-tested |
| **Platform** | `Platform/WindowsPlatform.cs`, `Platform/WinRtAdvertisementSource.cs`, `Platform/SmtcMediaSessions.cs`, `Platform/WindowsToastNotifier.cs`, `Platform/DryRunWorkstation.cs`, `Platform/LaunchAtLogin.cs` | Win32: idle time, `LockWorkStation()`, screensaver, display off/wake, session lock/unlock and sleep/wake events; WinRT BLE advertisement watcher; media sessions (SMTC) and the script launcher; Windows toasts (app ID registered under `HKCU\Software\Classes\AppUserModelId`); dry-run stand-in; HKCU Run key |
| **ViewModels** | `ViewModel/TrayMenuViewModel.cs`, `TrayMenuReconciler.cs`, `DeviceViewModel.cs`, `AutomationViewModel.cs`, `AboutViewModel.cs` | UI state and commands. `TrayMenuViewModel` builds the whole tray menu, tooltip and icon state, framework-neutral and fully tested |
| **Views** | `TrayIcon.cs`, `AppTrayHost.cs`, `MainWindow.xaml` | WinForms `NotifyIcon` rendering the tray menu (built fresh when it opens, then updated in place every second while open, like the Mac menu); shell actions (status window, Lock Screen Now, About, Quit); the optional status window, which hides instead of closing |

`BleService` and `SettingsService` are single shared instances, used through `IBleService` and `ISettingsService`. The `BleService` monitored-device set is the single source of truth for whether a device is monitored; `SettingsService` persists that set, and every settings change goes through `ISettingsService.Change`. Model and ViewModel code never refers to `Platform`; see [`docs/ARCHITECTURE.md`](./docs/ARCHITECTURE.md), which also maps the macOS source to these classes. `App` ticks `ProximityAutomationHost` once a second on the UI thread, so the monitor and engine are single-threaded.

## 🚀 Getting Started

### Prerequisites

1. **.NET 11 SDK** (required for the xUnit v3 MTP runner)
2. **Windows** (WPF application)
3. **A Bluetooth LE adapter** and a BLE device to monitor (or run with `--simulate`)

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

**Expected result:** 497 tests, all passing. If `dotnet test` reports "total: 0" with an "Application Control policy has blocked this file" error, Smart App Control blocked the new test `.exe`; `dotnet exec src\BLEUnlockWin.Tests\bin\Debug\net11.0-windows10.0.19041.0\BLEUnlockWin.Tests.dll` runs the same tests through the signed `dotnet` host.

> **Smart App Control:** If Windows Smart App Control is on, it can occasionally block a freshly built, unsigned `BLEUnlockWin.dll` from loading (Code Integrity event 3033/3077). Re-running usually succeeds once Defender has checked the new file.

### Running the Application

```bash
dotnet run --project src/BLEUnlockWin
```

The app opens no window: its icon appears in the notification area (Windows 11 first puts new icons behind the **^** overflow arrow; drag it onto the taskbar, or turn it on under Settings › Personalization › Taskbar › Other system tray icons). Left- or right-click the icon for the menu, open **Devices** and click your device to monitor it. The first menu line then shows its signal and presence; walking away with the device should show "Would lock the PC" there. The PC is never actually locked by automation while it is a dry run, but **Lock Screen Now** always locks. **Status Window…** opens the device list and the smoothed signal the thresholds compare against (lock below −80 dBm by default).

```bash
dotnet run --project src/BLEUnlockWin -- --simulate
```

With `--simulate`, monitoring **Simulated Tag** (−81 dBm) shows "Would lock the PC" after about 5 seconds. The tag is weaker than the default Minimum RSSI (−70 dBm), so first choose **Minimum RSSI › No Minimum** to list it.

### Event Script

If `%APPDATA%\BLEUnlockWin\event.ps1` exists, it runs (hidden, without waiting) after each automatic lock, with the macOS app's arguments: `$args[0]` the event (`away` or `lost`; `unlocked` and `intruded` come with real unlock in Phase 11), `$args[1]` the strongest smoothed RSSI among monitored devices, `$args[2]` the device name, `$args[3]` its address, `$args[4]` its RSSI. Missing values are empty strings. The script doesn't run in dry run.

### Settings File

Settings are stored as JSON at `%APPDATA%\BLEUnlockWin\settings.json` (created on first save). It holds the full `Settings` object, including the monitored device IDs and paired devices (their keys encrypted for the current Windows user). Missing or unreadable files fall back to defaults; invalid values fall back to their defaults, keeping the devices.

## 📊 Test Coverage

Measured 2026-12-12 (414 tests, before the update check and languages) with `dotnet test --coverage --coverage-output-format cobertura`: **81.2% line coverage** overall.

| Area | Line coverage |
|------|---------------|
| `Model/` (Bluetooth, Proximity, Services) | 92–100% per file; most at 100% |
| `ViewModel/` | 92–99% per file |
| `DependencyInjection.cs` | 95% |
| `Platform/` | 100% for the registry, DPAPI and dry-run classes; 70–86% for the Win32 and Bluetooth watcher classes; 30% for toasts; 0% for media sessions (needs real media playing) |
| `App.xaml.cs`, `TrayIcon.cs`, `MainWindow.xaml.cs`, `AppTrayHost.cs` | 0–15% (WPF shell, checked by running the app) |

See [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) for coverage workflow, the WPF STA limitation and artifact cleanup.

## 📚 Documentation

| Document | Description |
|----------|-------------|
| [`docs/PLAN.md`](./docs/PLAN.md) | Port plan: parity matrix, design decisions, phased roadmap |
| [`docs/ARCHITECTURE.md`](./docs/ARCHITECTURE.md) | System design, layer structure, data flow diagrams |
| [`docs/API-DESIGN.md`](./docs/API-DESIGN.md) | Interface definitions, service contracts, API mappings |
| [`docs/FEATURE_COMPARISON.md`](./docs/FEATURE_COMPARISON.md) | macOS vs. Windows feature parity, implementation status |
| [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) | Testing setup, coverage, execution commands |
| [`docs/LOCALIZATION.md`](./docs/LOCALIZATION.md) | Languages: how the text is organised, adding or updating a translation |

## 📡 Bluetooth and Simulation Mode

By default `BleService` uses real Bluetooth through `WinRtAdvertisementSource`:

- Scanning starts at launch and runs continuously. Each advertisement raises `RssiSampleReceived` with its `RawSignalStrengthInDBm`, marshalled to the UI thread. Device IDs are derived from the MAC (SHA-256), so they are stable across scans and restarts, but devices with rotating random addresses get a new ID when their address changes (`docs/PLAN.md` §4 Risk 4).
- `ScanForDevices()` waits 4 s and returns devices heard in the last 30 s, strongest first.
- If scanning stops with an error (for example, Bluetooth turned off), monitoring is suspended and scanning is retried every 5 s.

With `--simulate` (and in most tests), `SimulatedAdvertisementSource` takes the watcher's place: it advertises three fixed devices (Phone −52, Watch −67, Tag −81 dBm, static addresses) when scanning starts and on every 1-second tick, through the same path as real advertisements.

In both modes the automation engine uses `DryRunWorkstation`, which reports actions instead of performing them. Switching to `WindowsWorkstation` in `DependencyInjection.cs` makes locking real; never do that while simulating, because Simulated Tag is below the lock threshold.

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
| WPF STA requirement | Windows and the tray icon can't be constructed in unit tests | Keep logic in ViewModels/services (the tray menu is built by `TrayMenuViewModel`); `TrayIcon` and `MainWindow` are thin views, checked by running the app |
| BLE needs hardware | The WinRT watcher can't run in unit tests | `IAdvertisementSource` is faked in tests; the watcher itself is checked by running the app |
| Windows-only | Some macOS features have no equivalent | See `docs/PLAN.md` §3 "Not portable" |

## 📦 Project Structure

```
BLEUnlockWin/
├── src/
│   ├── BLEUnlockWin.slnx             # Solution file
│   ├── BLEUnlockWin/                 # Main application
│   │   ├── App.xaml(.cs)             # Startup: single instance, DI container, tray icon, 1 Hz tick
│   │   ├── AboutWindow.xaml(.cs)     # About window (macOS AboutBox)
│   │   ├── AppTrayHost.cs            # Tray menu shell actions (status window, lock, about, quit)
│   │   ├── Assets/BLEUnlockWin.ico   # App icon (tools/MakeAppIcon.cs)
│   │   ├── Icons/AppIcons.cs         # Tray and app icons drawn from the macOS SVG artwork
│   │   ├── DependencyInjection.cs    # Service registrations (composition root)
│   │   ├── Localization/             # IStrings, Strings.resx (English) and Strings.<language>.resx
│   │   ├── MainWindow.xaml(.cs)      # Optional status window
│   │   ├── TrayIcon.cs               # NotifyIcon + menu (the app's main UI)
│   │   ├── Model/                    # Device, Settings
│   │   │   ├── Bluetooth/            # Addresses, device IDs, paired-address resolution, naming, simulated devices
│   │   │   ├── Proximity/            # Proximity evidence, monitor, automation engine (Phase 6)
│   │   │   └── Services/             # BleService, SettingsService, SettingsBinding, ProximityAutomationHost, notifier, media, script
│   │   ├── Platform/                 # Win32 idle/lock/display/power, BLE watcher, Launch at Login, DryRunWorkstation
│   │   └── ViewModel/                # TrayMenuViewModel, TrayMenuReconciler, DeviceViewModel, AutomationViewModel
│   └── BLEUnlockWin.Tests/           # Test project (497 tests)
│       ├── DependencyInjectionTests.cs
│       ├── Localization/             # String files kept in step with the code
│       ├── TestDoubles.cs            # Shared hand-written fakes (Moq for the rest)
│       ├── Model/                    # Model tests
│       │   ├── Bluetooth/            # Address, identity and simulated-source tests
│       │   ├── Proximity/            # Proximity engine tests (fake clock)
│       │   └── Services/             # Service tests
│       ├── Platform/                 # Platform tests
│       └── ViewModel/                # ViewModel tests
├── docs/                             # Plan and technical documentation
├── tools/                            # Export-Strings.ps1 / Import-Strings.ps1 (translations as CSV); MakeAppIcon.cs (the .ico)
├── global.json                       # Selects the Microsoft Testing Platform runner
├── .gitignore
└── README.md
```

## 🐛 Known Limitations

1. **Rotating addresses.** Most phones advertise with random addresses that change over time. A paired device's addresses can be recognised once its key is known, but importing the key after pairing isn't built yet (Phase 10), so until then only fixed-address devices can be monitored reliably. Devices with rotating addresses are listed in grey; hold Shift while the menu is open to see addresses and IDs.
2. **Automation is a dry run** until real readings have been checked.
3. **The tray icon starts hidden.** Windows 11 puts new notification-area icons behind the **^** overflow arrow until the user pins them.

## 🎯 Next Steps

The roadmap in [`docs/PLAN.md`](./docs/PLAN.md) §5 replaces the earlier phase list in this README:

| Phase | Name |
|-------|------|
| 5 ✅ | Real BLE hardware integration (live device list and RSSI source) |
| 6 ✅ | Proximity automation engine (thresholds, Delay to Lock, No-Signal Timeout, idle check, `LockWorkStation()`) — dry run |
| 7 ✅ | System tray experience parity (tray-first app) |
| 8 ✅ | Settings & options — in the tray menu |
| 9 ✅ | Lock-side options: notifications, screen off / screensaver on lock, pause media, event script, Minimum RSSI |
| 10 | Device identification (rotating addresses) |
| 11 | Real unlock (credential provider) |
| 12 | Polish & release |

## 📄 License

MIT License - See LICENSE file for details.

## 🙏 Credits

- **Original macOS BLEUnlock:** Takeshi Sone / Skyearn
- **Windows Port:** .NET 11 + WPF + MVVM pattern
- **Test Framework:** xUnit v3 with Microsoft Testing Platform (MTP)

---

**Phase Status:** Phases 1–7 complete, 8 mostly — tray app, real Bluetooth, automation dry run  
**Last Updated:** December 12, 2026
