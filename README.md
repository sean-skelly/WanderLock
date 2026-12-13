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
- **Unlock, app side (Phase 11, partly):** Set Password… stores the Windows account password encrypted for the user (DPAPI); Wake on Proximity and Wake Settings › Wake without Unlocking; the macOS rules for when to unlock (stable close evidence, display on, not after Lock Screen Now until the device has gone away and come back, after Win+L or an idle lock only once the device has gone away and come back, unless Win+L and Idle Locks says otherwise); after one failed sign-in the plug-in refuses the stored password until the next lock; `unlocked` and `intruded` script events; a "Password is not set." notification. It sends the password only to the sign-in plug-in (below); in dry run the Status Window says "Would unlock the PC"
- **Sign-in plug-in (Phase 11, built, not yet tried on a lock screen):** `BLEUnlockWin.CredentialProvider`, a 2.3 MB Native AOT DLL. On the lock screen it opens a pipe for the locked user (owned by SYSTEM); when the app asks, it signs in once with the stored password. The tray installs or removes it (**Install Unlock Support…**, one UAC prompt). To be tried in a VM first (see Testing Unlock in a VM)
- **Release build (Phase 12):** one self-contained 86 MB `BLEUnlockWin.exe` that carries the sign-in plug-in (Release Build below); not code-signed yet
- **Not built yet:** the key import (Phase 10)
- **Tests:** 653 tests, all passing (the native plug-in check is skipped until it has been published)

## 🔒 Security Notice

As with the macOS app, BLE Unlock Win decides that you are near from the Bluetooth signal of your device. Bluetooth advertisements are unencrypted and public, so a nearby attacker could:

1. Record your device's address (or, for a paired device with a rotating address, relay its advertisements)
2. Send the same advertisements from a cheap Bluetooth development board
3. Bring that signal to your PC to trigger an automatic unlock

This is true of every signal-strength proximity tool: nothing in a Bluetooth advertisement proves who sent it. The app also can't tell whether your phone itself is locked, so someone who finds your phone can carry it to your PC to unlock it.

What the Windows version adds:

- **Your Windows password is stored on this PC** (Set Password…), encrypted for your account with Windows' DPAPI. Any program running as you can decrypt it, much as the macOS app's Keychain item is readable by the app once you choose *Always Allow*.
- **The sign-in plug-in runs on the lock screen as SYSTEM.** Installing or removing it needs administrator rights. It only accepts requests from the locked account, through a pipe that only SYSTEM can create; the app only sends the password to a pipe owned by SYSTEM. It never shows a tile of its own and does nothing without the app.
- **Without the plug-in nothing can unlock**: the app then only locks.
- **A phone left on your desk doesn't undo Win+L or Windows' idle lock** unless you choose so under Win+L and Idle Locks; by default you must walk away with it and come back. After one failed sign-in (for example, a changed Windows password) the plug-in refuses the stored password until the next lock, so it can't lock your account out.
- **Builds aren't code-signed yet**, so Windows SmartScreen and Smart App Control may warn about or block them (see Unsigned builds under Release Build). Only run builds from a source you trust.

**Recommendation:** if you have high security requirements, **disable unlocking** (*Unlock Settings* → *Disable*) and don't install the plug-in. Locking when you walk away is safe to use: it can only lock your PC, never give access. For unlocking, Windows Hello (face or fingerprint) is the secure built-in alternative; *Wake on Proximity* with *Wake without Unlocking* wakes the screen so Hello can recognise you as you sit down.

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
# The sign-in plug-in as a native DLL (needs the Visual Studio C++ build tools):
dotnet publish src/BLEUnlockWin.CredentialProvider -c Release -r win-x64
```

### Release Build (single exe)

```bash
dotnet publish src/BLEUnlockWin -c Release -r win-x64
```

This gives `src/BLEUnlockWin/bin/Release/net11.0-windows10.0.19041.0/win-x64/publish/BLEUnlockWin.exe` (about 86 MB): the whole app, the .NET runtime and the sign-in plug-in's native build in one file, with nothing to install (PLAN §6 decision 13). It runs from any folder without administrator rights; **Install Unlock Support…** writes the plug-in from inside the exe to `C:\Program Files\BLEUnlockWin\`. Building it needs the Visual Studio C++ build tools (for the plug-in's Native AOT build). On first run the exe unpacks itself to `%TEMP%\.net\BLEUnlockWin\` (WPF can't run from inside the bundle), so the first start takes a few seconds longer.

> **Unsigned builds.** Releases are not code-signed yet (nor are the macOS app's releases), so Windows treats a new `BLEUnlockWin.exe` as unknown:
>
> - **SmartScreen** shows "Windows protected your PC". Choose **More info**, then **Run anyway**.
> - **Smart App Control** (Windows 11, Settings › Privacy & security › Windows Security › App & browser control) blocks unsigned apps outright, with no option to run them. The only way round it is to turn Smart App Control off, and Windows can't turn it back on without a reset. If you rely on Smart App Control, wait for a signed release.
>
> Signing is planned for public releases, likely through Microsoft's Trusted Signing (Artifact Signing) service: a monthly subscription, needed only while new releases are being signed. Timestamped signatures stay valid after it ends.

### Running Tests

```bash
# Run all tests (minimal output, no artifacts)
dotnet test src\BLEUnlockWin.Tests\BLEUnlockWin.Tests.csproj --verbosity minimal

# Run with code coverage (writes TestResults/<uuid>.cobertura.xml)
dotnet test --coverage --coverage-output-format cobertura
```

**Expected result:** 653 tests, all passing (the native plug-in check is skipped until it has been published). If `dotnet test` reports "total: 0" with an "Application Control policy has blocked this file" error, Smart App Control blocked the new test `.exe`; `dotnet exec src\BLEUnlockWin.Tests\bin\Debug\net11.0-windows10.0.19041.0\BLEUnlockWin.Tests.dll` runs the same tests through the signed `dotnet` host.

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

### Testing Unlock in a VM

Real unlock goes through the sign-in plug-in on the lock screen, so try it in a virtual machine with a snapshot first (Smart App Control off there). In the VM:

1. Install the .NET 11 Desktop Runtime in the VM and copy in the **Debug** build folder (`src\BLEUnlockWin\bin\Debug\net11.0-windows10.0.19041.0\`), with the published plug-in (`dotnet publish src/BLEUnlockWin.CredentialProvider -c Release -r win-x64`) in a `native\` folder inside it. The release exe won't do: it ignores `--live` together with `--simulate`, since Simulated Phone is always close and would unlock the PC whenever it is locked.
2. Start it with `dotnet exec BLEUnlockWin.dll --simulate --live`. `--live` locks and unlocks for real for this run only; monitor **Simulated Phone**, never Simulated Tag (it is below the lock threshold and would lock again at once).
3. **Install Unlock Support…** (one UAC prompt), then **Set Password…** with the VM account's password.
4. Choose **Win+L and Idle Locks › Unlock After 30 Seconds**, then press Win+L. With Simulated Phone close, the PC should unlock about 30 seconds later. (By default these locks, like Lock Screen Now, wait for the device to go away and come back.)

To undo: **Remove Unlock Support…**, or `--uninstall-unlock-support` from an elevated prompt. The install switch takes no path: only the plug-in inside the exe (or, in a Debug build, the one in `native\`) can be installed.

### Event Script

If `%APPDATA%\BLEUnlockWin\event.ps1` exists, it runs (hidden, without waiting) on each event, with the macOS app's arguments: `$args[0]` the event (`away` or `lost` after an automatic lock, `unlocked` right after the app unlocked the PC, `intruded` when it was unlocked by hand while unlocking is on), `$args[1]` the strongest smoothed RSSI among monitored devices, `$args[2]` the device name, `$args[3]` its address, `$args[4]` its RSSI. Missing values are empty strings. The script doesn't run in dry run.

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

In both modes the automation engine uses `DryRunWorkstation` by default, which reports actions instead of performing them. `--live` uses `WindowsWorkstation` instead, for this run only (meant for the VM); while simulating, monitor Simulated Phone only, because Simulated Tag is below the lock threshold.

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
│   ├── BLEUnlockWin.CredentialProvider/  # Sign-in plug-in for the lock screen, a Native AOT DLL (Phase 11)
│   │   ├── Interop/                  # COM interfaces from credentialprovider.h, written by hand
│   │   ├── Protocol/                 # The pipe message shared with the tray app
│   │   ├── Exports.cs                # DllGetClassObject, DllCanUnloadNow, class factory
│   │   ├── BleUnlockCredentialProvider.cs  # The provider (no tile until the app asks to unlock)
│   │   └── KerbUnlockLogon.cs        # Packs the password for an unlock
│   └── BLEUnlockWin.Tests/           # Test project (653 tests)
│       ├── CredentialProvider/       # Protocol, packing, COM round trip, the native DLL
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
4. **Not code-signed.** SmartScreen and Smart App Control may warn about or block the exe until releases are signed.

## 🎯 Next Steps

The roadmap in [`docs/PLAN.md`](./docs/PLAN.md) §5 replaces the earlier phase list in this README:

| Phase | Name |
|-------|------|
| 5 ✅ | Real BLE hardware integration (live device list and RSSI source) |
| 6 ✅ | Proximity automation engine (thresholds, Delay to Lock, No-Signal Timeout, idle check, `LockWorkStation()`) — dry run |
| 7 ✅ | System tray experience parity (tray-first app) |
| 8 ✅ | Settings & options — in the tray menu |
| 9 ✅ | Lock-side options: notifications, screen off / screensaver on lock, pause media, event script, Minimum RSSI |
| 10 🟡 | Device identification (rotating addresses) — key import waits for the paired iPhone |
| 11 🧪 | Real unlock (credential provider) — built; VM test next |
| 12 🟡 | Polish & release — updates, About, icons, languages and the single-exe release build done; signing at public release, translations |

## 📄 License

MIT License - See LICENSE file for details.

## 🙏 Credits

- **Original macOS BLEUnlock:** Takeshi Sone / Skyearn
- **Windows Port:** .NET 11 + WPF + MVVM pattern
- **Test Framework:** xUnit v3 with Microsoft Testing Platform (MTP)

---

**Phase Status:** Phases 1–7 complete, 8 mostly — tray app, real Bluetooth, automation dry run  
**Last Updated:** December 12, 2026
