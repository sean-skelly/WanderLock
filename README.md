# BLEUnlock for Windows

A Windows port of the macOS menu bar app BLEUnlock (local source: `..\BLEUnlockMac`): lock (and optionally wake/unlock) your PC based on the proximity of a Bluetooth Low Energy (BLE) device, using RSSI signal strength as the distance proxy. Built with .NET 11 and WPF; like the Mac app lives in the menu bar, this one lives in the Windows notification area (system tray).

## 📋 Overview

The plan for the port — feature parity matrix, design decisions and phased roadmap — is in [`docs/PLAN.md`](./docs/PLAN.md). This README describes what exists **today**.

### Current Status: Phases 1–9 complete, 10–12 under way; real Bluetooth, locking for real

- **Architecture:** MVVM with constructor injection, in separate projects so other front ends can share the model: `BLEUnlock` (the model, plain .NET), `BLEUnlock.ViewModel`, `BLEUnlock.Windows` (the Windows implementations) and `BLEUnlock.Wpf` (the tray app). All services and view models are created in one class, `AppServices.cs` (no DI container)
- **App (Phase 7):** a tray app, run from its notification-area icon like the Mac's menu bar item. The menu shows the monitored device's signal and presence, lists nearby devices (click to monitor), and holds every setting (thresholds, any/all devices, how long away, what to do **When Away** and **When Back**), with what is done once under **Setup**. A setting with one short value shows it on its line ("Away Below: -70 dBm"), and the menu stays open while boxes are ticked under When Away and When Back. Under **Setup**, below Log Detail, it shows when and why it last locked and when it last unlocked. Single instance; only **Quit** ends it
- **Proximity automation (Phase 6):** a port of the macOS lock logic, corrected for a distant phone heard only now and then (median-smoothed RSSI, Away After, No-Signal Timeout, any/all device rules, idle check, locking, turning the display off or both, suspend during system sleep or while Bluetooth is off). It locks for real; `--dry-run` only reports what it would do ("Would lock the PC")
- **BLE (Phase 5):** real. The WinRT advertisement watcher scans continuously; the device list shows devices heard in the last 30 s with live RSSI. Run with `--simulate` for the three fixed simulated devices
- **Around a lock (Phase 9):** a Windows notification after each automatic lock ("Device is away" / "Signal is lost"), withdrawn when the device returns (**Show a Notification**, on by default), a "Last lock" line under Setup with the time and reason, and one for the last unlock, and a one-time warning when Bluetooth is off; Turn Off the Display; Pause Media While Locked (System Media Transport Controls, resumed after unlock); a PowerShell event script at `%APPDATA%\BLEUnlockWin\event.ps1` run on `away` and `lost`; a Minimum RSSI filter for the device list. In dry run, notifications say what would have happened, and media and the script are left alone
- **Device identification (Phase 10, partly):** devices with rotating addresses are listed in grey with "· changing address", Shift shows addresses and IDs, and names follow the Mac's rules. Devices without a name are described from their advertisements ("Apple iPhone, iPad or Mac (…44:01)"). Once Windows has a Bluetooth LE pairing with a phone, it reports the phone under its fixed address, and the app monitors it like any other device, listed under the name Windows keeps (seen with an iPhone, 2026-12-28; still to be checked over time). Add device sometimes makes only a classic pairing (2026-12-13); such a phone stays grey, and ticking it follows it by the name it reveals to the PC: its name and model are read over a brief connection, and a name of its own is saved and followed as its address changes. Since anyone can give a device the same name, a device followed by name only locks the PC unless *When Back* → *Unlock with Devices Recognised by Name* is on (PLAN §6 decision 16). Following by name is built test-first, not yet tried with a phone in the app (PLAN §2, D4)
- **Light and dark mode:** the tray menu follows the Windows app mode
- **Updates (Phase 12):** the macOS update check (daily, at startup and after unlock; Updates submenu with Check for Updates…), built but switched off while the GitHub repository is private (`AppServices.UpdateChecksEnabled`). A release counts as newer by the version number at the start of its tag: `v1.3.0-beta` is not newer than 1.3.0, and a tag without a number never is
- **Languages (Phase 12):** all UI text in `src/BLEUnlock/Lib/Localization/Strings.resx`, translations in `Strings.<language>.resx`; the app follows the Windows display language. The macOS translations (Danish, German, Japanese, Norwegian, Swedish, Turkish, Simplified Chinese) are imported where the English matches; every other string has an AI draft awaiting review by a speaker of the language. Scripts in `tools/` export and import CSV files for translators (see [`LOCALIZATION.md`](./src/BLEUnlock/Docs/LOCALIZATION.md))
- **About and icons (Phase 12):** an About window like the Mac's (version, credits with links to the macOS originals, the MIT licence, Visit Homepage / Release Notes); the Mac's padlock artwork for the tray icon (filled while the device is close, in the taskbar's colour) and the app icon (`src/BLEUnlock.Wpf/Lib/Assets/BLEUnlockWin.ico`, made by `tools/MakeAppIcon.cs`)
- **Unlock, app side (Phase 11, partly):** Set Password… (one administrator prompt) stores the Windows account password where only Windows and administrators can read it (PLAN §6 decision 18), and its window can also remove it; **When Back** › Wake the Display and Unlock the PC, both ticked by default, which work together or alone ("needs setup" until the plug-in is installed and a password is set; "needs update" while the installed plug-in doesn't work with this version of the app; "once the display is on" while Wake the Display is unticked, since the PC then stays locked until someone turns the display on); the macOS rules for when to unlock (stable close evidence, display on, not while the lock rule holds (with "any away", one device away keeps the PC locked even while another is close), after Win+L or an idle lock only once the device has gone away and come back, unless **If Locked Another Way** says otherwise); after one failed sign-in the plug-in refuses the stored password until the next lock; `unlocked` and `intruded` script events; a "Password is not set." notification. The app only asks the sign-in plug-in (below) to unlock and never has the password; in dry run the menu says "Last unlock (dry run)"
- **Sign-in plug-in (Phase 11, unlocked a real lock screen on 2026-12-29, with a local and a Microsoft account):** `BLEUnlockWin.CredentialProvider.dll` (project `BLEUnlock.Windows.CredentialProvider`), a 2.3 MB Native AOT DLL. On the lock screen it opens a pipe for the locked user (owned by SYSTEM); when the app asks, it reads the stored password, which it keeps itself, and signs in once with it. The tray installs or removes it (**Install Unlock Support…**, one UAC prompt, which also asks for the password). How to try it safely is in [`CREDENTIAL_PROVIDER.md`](./src/BLEUnlock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md)
- **Release build (Phase 12):** one self-contained 86 MB `BLEUnlockWin.exe` that carries the sign-in plug-in (Release Build below); not code-signed yet
- **Tests:** 1404 tests, all passing (the native plug-in check is skipped until it has been published)

## 🔒 Security Notice

As with the macOS app, BLE Unlock Win decides that you are near from the Bluetooth signal of your device. Bluetooth advertisements are unencrypted and public, so a nearby attacker could:

1. Record your device's address (or, for a paired device with a rotating address, relay its advertisements)
2. Send the same advertisements from a cheap Bluetooth development board
3. Bring that signal to your PC to trigger an automatic unlock

This is true of every signal-strength proximity tool: nothing in a Bluetooth advertisement proves who sent it. The app also can't tell whether your phone itself is locked, so someone who finds your phone can carry it to your PC to unlock it.

What the Windows version adds:

- **Your Windows password is stored on this PC** (Set Password…), in a file that only Windows itself (SYSTEM) and administrators can open, and encrypted so that a copy is no use on another PC. An ordinary program running as you can't read it; a program with administrator rights can.
- **If you sign in with a Microsoft account, that password opens more than this PC:** your email, files and other devices too. Two-step verification on the account limits what someone could do with it. A PIN can't be used instead: it works only through Windows Hello.
- **To delete your password,** choose **Setup** → **Set Password…** and click **Remove Password**; other users of the PC keep theirs. **Remove Unlock Support…** deletes everyone's.
- **A program running as you can ask for an unlock** while the PC is locked. It gets no password, and it runs in your open session already.
- **The sign-in plug-in runs on the lock screen as SYSTEM.** Installing or removing it needs administrator rights. It only accepts requests from the locked account, through a pipe that only SYSTEM can create; the app only talks to a pipe owned by SYSTEM. It never shows a tile of its own and does nothing without the app.
- **Without the plug-in nothing can unlock**: the app then only locks.
- **A device recognised by its name only locks by default.** A name isn't secret: anyone can give a device the same name. Turn on *When Back* → *Unlock with Devices Recognised by Name* only if that risk is acceptable to you. Devices with a fixed address, including a phone that Windows recognises by its pairing, can unlock.
- **A phone left on your desk doesn't undo Win+L or Windows' idle lock** unless you choose so under *When Back* → *If Locked Another Way*; by default you must walk away with it and come back. After one failed sign-in (for example, a changed Windows password) the plug-in refuses the stored password until the next lock, so it can't lock your account out.
- **The PC can unlock with nobody in front of it**, if your phone counts as close from the next room: *Wake the Display* and *Unlock the PC* are both on by default. A *Back Above* level closer to 0 makes that less likely; with *Wake the Display* unticked, the PC stays locked until someone turns the display on.
- **While someone keeps using the PC, it doesn't lock**, even after you have left with your phone: *Prevent Locking While PC Is in Use* is on by default, so that a weak signal doesn't lock the PC while you type. Untick it under *When Away* if others could take over your PC.
- **Builds aren't code-signed yet**, so Windows SmartScreen and Smart App Control may warn about or block them (see Unsigned builds under Release Build). Only run builds from a source you trust.

**Recommendation:** if you have high security requirements, **turn unlocking off** (untick *When Back* → *Unlock the PC*) and don't install the plug-in. Locking when you walk away is safe to use: it can only lock your PC, never give access. For unlocking, Windows Hello (face or fingerprint) is the secure built-in alternative; *When Back* → *Wake the Display* with *Unlock the PC* unticked wakes the screen so Hello can recognise you as you sit down.

## 🏗️ Architecture

```
BLEUnlock.Wpf  (BLEUnlockWin.exe: views, startup, AppServices)
   │        │                   │
   │        ▼                   ▼
   │   BLEUnlock.ViewModel   BLEUnlock.Windows ──► BLEUnlock.Windows.CredentialProvider
   │   (net11.0)             (WinRT, Win32)          (sign-in plug-in, Native AOT)
   │        │                   │
   ▼        ▼                   ▼
BLEUnlock  (net11.0: model, services, proximity logic, Bluetooth identity, UI text)
```

Each arrow is a project reference, so the compiler keeps the layers apart: the model can't use the view models or Windows, and the view models can't use Windows or WPF. `BLEUnlock` and `BLEUnlock.ViewModel` target plain `net11.0`, ready for another front end (a custom view, MAUI, macOS); everything Windows-specific is in `BLEUnlock.Windows` and the WPF app. Each project has its own folder under `src/`, with its code in `Lib/`, its tests in `Test/` and any documents of its own in `Docs/`.

### Key Components

| Layer | Files | Purpose |
|-------|-------|---------|
| **Composition root** | `BLEUnlock.Wpf`: `App.xaml.cs`, `AppServices.cs` | Single-instance check, creates every service (`AppServices`) and the tray icon, and starts the 1 Hz automation tick; no window at startup (no `StartupUri`) |
| **Models** | `BLEUnlock`: `Device.cs`, `Settings.cs` | Plain data classes |
| **Bluetooth** | `BLEUnlock.Bluetooth`: `BleSender.cs`, `DeviceIdentity.cs`, `NameFollower.cs`, `DeviceNaming.cs`, `DeviceDescriptions.cs`, `AppleModelNames.cs`, `SimulatedAdvertisementSource.cs` | Who sent an advertisement, addresses and stable device IDs, following a device by the name it gives, macOS naming rules, descriptions of devices without a name, Apple model names, the `--simulate` devices |
| **Services** | `BLEUnlock.Services`: `BleService.cs`, `SettingsService.cs`, `SettingsBinding.cs`, `ProximityAutomationHost.cs`, `LockNotifier.cs` (Windows toasts), `MediaPauser.cs`, `EventScript.cs`, `UpdateChecker.cs`, `AutomaticUpdateChecks.cs` | BLE scanning and the monitored set (`IBleService`), settings persistence (`ISettingsService`) and applying them, feeding RSSI samples to the proximity engine; around a lock: notifications, pausing media, the event script; update checks against GitHub releases |
| **Localization** | `BLEUnlock.Localization`: `IStrings.cs`, `ResourceStrings.cs`, `Strings*.resx` | UI text by key, injected as `IStrings` |
| **Proximity** | `BLEUnlock.Proximity`: `ProximityEvidence.cs`, `AutomaticLockSafety.cs`, `ProximityMonitor.cs`, `ProximityAutomationEngine.cs`, `IWorkstation.cs`, `DryRunWorkstation.cs` | Lock decision logic ported from macOS; pure and clock-injected, so fully unit-tested; the dry-run stand-in for the PC |
| **Windows** | `BLEUnlock.Windows`: `WindowsWorkstation.cs`, `WindowsIdleTimeSource.cs`, `WindowsPowerEvents.cs`, `WindowsSessionEvents.cs`, `WinRtAdvertisementSource.cs`, `WinRtDeviceNameReader.cs`, `WindowsPairedDeviceNames.cs`, `SmtcMediaSessions.cs`, `WindowsAppFiles.cs`, `WindowsEventScript.cs`, `WindowsToastNotifier.cs`, `LaunchAtLogin.cs`, `PipeUnlockRequester.cs`, `WindowsPasswordStore.cs`, `UnlockSupportInstaller.cs`, `UnlockSupport.cs` | Win32: idle time, `LockWorkStation()`, display off/wake, session lock/unlock and sleep/wake events; WinRT BLE advertisement watcher and name reads over a brief connection; the names Windows keeps for paired devices; media sessions (SMTC) and the script launcher; where the app's files are and how the event script runs; Windows toasts (app ID registered under `HKCU\Software\Classes\AppUserModelId`); dry-run stand-in; HKCU Run key; the unlock pipe and installing the sign-in plug-in |
| **ViewModels** | `BLEUnlock.ViewModel`: `TrayMenuViewModel.cs`, `TrayStatus.cs`, `DeviceMenu.cs`, `TrayMenuReconciler.cs`, `DeviceViewModel.cs`, `AutomationViewModel.cs`, `AboutViewModel.cs` | UI state and commands. `TrayMenuViewModel` builds the whole tray menu and `TrayStatus` the status line, tooltip and icon state, framework-neutral and fully tested |
| **Views** | `BLEUnlock.Wpf.View`: `TrayIcon.cs`, `AppTrayHost.cs`, `AboutWindow.xaml`, `SetPasswordWindow.xaml`, `AppIcons.cs` | WinForms `NotifyIcon` rendering the tray menu (built fresh when it opens, then updated in place every second while open, like the Mac menu); shell actions (About, Quit, and starting the elevated copy of the app that sets up unlocking and asks for the password) |

`BleService` and `SettingsService` are single shared instances, used through `IBleService` and `ISettingsService`. The settings are the single source of truth for whether a device is monitored; `SettingsBinding` hands the set to `BleService`, at startup and after each change, and every settings change goes through `ISettingsService.Change`. The project references keep the model and view models free of Windows; see [`docs/ARCHITECTURE.md`](./docs/ARCHITECTURE.md), which also maps the macOS source to these classes. `App` ticks `ProximityAutomationHost` once a second on the UI thread, so the monitor and engine are single-threaded.

## 🚀 Getting Started

### Prerequisites

1. **.NET 11 SDK**, 11.0.101 or a later 11.0.1xx patch (pinned in `global.json`; also required for the xUnit v3 MTP runner)
2. **Windows** (WPF application)
3. **A Bluetooth LE adapter** and a BLE device to monitor (or run with `--simulate`)

### Build

```bash
dotnet build src/BLEUnlock.slnx
# The sign-in plug-in as a native DLL (needs the Visual Studio C++ build tools):
dotnet publish src/BLEUnlock.Windows.CredentialProvider/Lib -c Release -r win-x64
```

### Release Build (single exe)

```bash
# The version is the release tag without its "v"; a build not given one reports 0.0.0
dotnet publish src/BLEUnlock.Wpf/Lib -c Release -r win-x64 -p:Version=1.3.0
```

This gives `src/BLEUnlock.Wpf/Lib/bin/Release/net11.0-windows10.0.19041.0/win-x64/publish/BLEUnlockWin.exe` (about 86 MB): the whole app, the .NET runtime and the sign-in plug-in's native build in one file, with nothing to install (PLAN §6 decision 13). It runs from any folder without administrator rights; **Install Unlock Support…** writes the plug-in from inside the exe to `C:\Program Files\BLEUnlockWin\`. Building it needs the Visual Studio C++ build tools (for the plug-in's Native AOT build). On first run the exe unpacks itself to `%TEMP%\.net\BLEUnlockWin\` (WPF can't run from inside the bundle), so the first start takes a few seconds longer.

> **Unsigned builds.** Releases are not code-signed yet (nor are the macOS app's releases), so Windows treats a new `BLEUnlockWin.exe` as unknown:
>
> - **SmartScreen** shows "Windows protected your PC". Choose **More info**, then **Run anyway**.
> - **Smart App Control** (Windows 11, Settings › Privacy & security › Windows Security › App & browser control) blocks unsigned apps outright, with no option to run them. The only way round it is to turn Smart App Control off, and Windows can't turn it back on without a reset. If you rely on Smart App Control, wait for a signed release.
>
> Signing is planned for public releases, likely through Microsoft's Trusted Signing (Artifact Signing) service: a monthly subscription, needed only while new releases are being signed. Timestamped signatures stay valid after it ends.

The full release procedure, from tagging to publishing, is in [`docs/RELEASING.md`](./docs/RELEASING.md).

### Running Tests

```bash
# Run all tests (minimal output, no artifacts)
dotnet test --solution src\BLEUnlock.slnx --verbosity minimal

# Run one project's tests
dotnet test src\BLEUnlock\Test\BLEUnlock.Test.csproj --verbosity minimal

# Run with code coverage, from the repository root (writes TestResults/<uuid>.cobertura.xml; coverage.config leaves generated code out)
dotnet test --solution src\BLEUnlock.slnx --coverage --coverage-output-format cobertura --coverage-settings coverage.config
```

**Expected result:** 1404 tests in five test projects, all passing (the native plug-in check is skipped until it has been published). If `dotnet test` reports "total: 0" with an "Application Control policy has blocked this file" error, Smart App Control blocked the new test `.exe`; `dotnet exec` on a test project's DLL (for example `src\BLEUnlock\Test\bin\Debug\net11.0\BLEUnlock.Test.dll`) runs the same tests through the signed `dotnet` host.

> **Smart App Control:** If Windows Smart App Control is on, it can occasionally block a freshly built, unsigned `BLEUnlockWin.dll` from loading (Code Integrity event 3033/3077). Re-running usually succeeds once Defender has checked the new file.

### Running the Application

```bash
dotnet run --project src/BLEUnlock.Wpf/Lib
```

The app opens no window: its icon appears in the notification area (Windows 11 first puts new icons behind the **^** overflow arrow; drag it onto the taskbar, or turn it on under Settings › Personalization › Taskbar › Other system tray icons). Left- or right-click the icon for the menu, open **Devices** and click your device to monitor it. The first menu line then shows its signal and presence; walking away with the device locks the PC. With `--dry-run` it only shows "Last lock (dry run)" under **Setup**. The status line's signal is what the thresholds compare against (lock below −80 dBm by default).

```bash
dotnet run --project src/BLEUnlock.Wpf/Lib -- --simulate
```

With `--simulate`, monitoring **Simulated Tag** (−81 dBm) shows "Last lock (dry run)" under **Setup** after about 5 seconds. The tag is weaker than the default Minimum RSSI (−70 dBm), so first choose **Minimum RSSI › No Minimum** to list it.

### Testing Unlock in a VM

Real unlock goes through the sign-in plug-in on the lock screen, so try it with a Debug build first, in a virtual machine or directly on a PC with a throwaway local account. The steps, and how to undo them, are in [`CREDENTIAL_PROVIDER.md`](./src/BLEUnlock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md#testing-unlock-in-a-vm).

### Event Script

If `%APPDATA%\BLEUnlockWin\event.ps1` exists, it runs (hidden, without waiting) on each event, with the macOS app's arguments: `$args[0]` the event (`away` or `lost` after an automatic lock, `unlocked` right after the app unlocked the PC, `intruded` when it was unlocked by hand while unlocking is on), `$args[1]` the strongest smoothed RSSI among monitored devices, `$args[2]` the device name, `$args[3]` its address, `$args[4]` its RSSI. Missing values are empty strings. With only **When Away › Turn Off the Display** ticked, `away` or `lost` runs too when the display is turned off, though the PC isn't locked. The script doesn't run in dry run.

### Settings File

Settings are stored as JSON at `%APPDATA%\BLEUnlockWin\settings.json` (created on first save). It holds the full `Settings` object, including the monitored device IDs and the devices followed by name. Missing or unreadable files fall back to defaults; invalid values fall back to their defaults, keeping the devices.

### Logs

The app keeps a log of what it did and why, for example why it locked the PC. To see it, choose **About BLE Unlock Win › Open Logs** in the tray menu; the files are in `%LOCALAPPDATA%\BLEUnlockWin\logs`. When reporting a problem, attach the file of that day.

- **Setup › Log Detail** sets how much is written: **Off**, **Normal** (starts, locks and returns with their causes, why the PC stayed locked, installing unlock support, changed settings, problems) or **Detailed** (also the signal every 10 seconds with any gaps in it, and whether nearby devices can be identified; about 1 MB a day). Choose Detailed while tracking down a problem.
- There is one file a day, and another once it reaches 1 MB. Files are deleted after 31 days, and there are never more than 100, so the log takes up at most about 100 MB.
- The log holds no passwords, device names or Bluetooth addresses; devices are "device 1", "device 2". Have a look before posting it anyway.

## 📊 Test Coverage

Measured 2026-12-22 (904 tests) with the coverage command above: **97.0% of lines and 94.0% of branches** overall.

| Project | Line coverage |
|---------|---------------|
| `BLEUnlock` (Bluetooth, Proximity, Services) | 99.3% |
| `BLEUnlock.ViewModel` | 99.4% |
| `BLEUnlock.Windows` | 91.7% |
| `BLEUnlock.Windows.CredentialProvider` | 91.9% |
| `BLEUnlock.Wpf` | 94.8% |

Generated code (under `obj\`) is left out by `coverage.config`, and code that only calls into Windows (locking, the display, toasts, the Bluetooth watcher, media sessions, the tray icon and the windows it opens) is marked `[ExcludeFromCodeCoverage]` with its reason; the decisions in those classes are tested.

See [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) for coverage workflow, what is left out and why, and artifact cleanup.

## 📚 Documentation

| Document | Description |
|----------|-------------|
| [`docs/PLAN.md`](./docs/PLAN.md) | Port plan: parity matrix, design decisions, phased roadmap |
| [`docs/ARCHITECTURE.md`](./docs/ARCHITECTURE.md) | System design, layer structure, data flow diagrams |
| [`docs/API-DESIGN.md`](./docs/API-DESIGN.md) | Interface definitions, service contracts, API mappings |
| [`docs/FEATURE_COMPARISON.md`](./docs/FEATURE_COMPARISON.md) | macOS vs. Windows feature parity, implementation status |
| [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) | Testing setup, coverage, execution commands |
| [`docs/RELEASING.md`](./docs/RELEASING.md) | Releases: version numbers and tags, the release steps, what is left before the first release |
| [`src/BLEUnlock/Docs/LOCALIZATION.md`](./src/BLEUnlock/Docs/LOCALIZATION.md) | Languages: how the text is organised, adding or updating a translation |
| [`src/BLEUnlock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md`](./src/BLEUnlock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md) | The sign-in plug-in: how it works, installing it, testing unlock |

## 📡 Bluetooth and Simulation Mode

By default `BleService` uses real Bluetooth through `WinRtAdvertisementSource`:

- Scanning starts at launch and runs continuously. Each advertisement's `RawSignalStrengthInDBm` is reported as an RSSI sample on the UI thread. Device IDs are derived from the MAC (SHA-256), so they are stable across scans and restarts, but devices with rotating random addresses get a new ID when their address changes (`docs/PLAN.md` §4 Risk 4).
- `GetNearbyDevices()` returns the devices heard in the last 30 s, strongest first, without waiting (the tray menu's Devices list).
- If scanning stops with an error (for example, Bluetooth turned off), monitoring is suspended and scanning is retried every 5 s.

With `--simulate` (and in most tests), `SimulatedAdvertisementSource` takes the watcher's place: it advertises three fixed devices (Phone −52, Watch −67, Tag −81 dBm, static addresses) when scanning starts and on every 1-second tick, through the same path as real advertisements.

With real Bluetooth the automation engine uses `WindowsWorkstation` and really locks. `--dry-run` uses `DryRunWorkstation` instead, which reports actions without performing them, and so does `--simulate`. In a Debug build, `--simulate --live` acts for real on the simulated devices (meant for the VM); then, monitor Simulated Phone only, because Simulated Tag is below the lock threshold.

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
| WPF windows and the tray icon | WPF windows need an STA thread and appear on the desktop; the tray icon appears on the real taskbar | Keep logic in ViewModels/services: the tray menu is built by `TrayMenuViewModel` and turned into menu items by `TrayMenuBuilder`, both tested; `TrayIcon` and the windows are thin views, checked by running the app |
| BLE needs hardware | The WinRT watcher can't run in unit tests | `IAdvertisementSource` is faked in tests; the watcher itself is checked by running the app |
| Windows-only | Some macOS features have no equivalent | See `docs/PLAN.md` §3 "Not portable" |

## 📦 Project Structure

```
BLEUnlockWin/
├── src/
│   ├── BLEUnlock.slnx                # Solution file
│   ├── BLEUnlock/                    # The model (net11.0, no Windows)
│   │   ├── Docs/                     # LOCALIZATION.md
│   │   ├── Lib/                      # BLEUnlock.csproj: Device, Settings, AppInfo, MonotonicClock
│   │   │   ├── Bluetooth/            # Senders, addresses, device IDs, following by name, naming, simulated devices
│   │   │   ├── Localization/         # IStrings, Text, Strings.resx (English) and Strings.<language>.resx
│   │   │   ├── Proximity/            # Proximity evidence, monitor, automation engine, unlocker, DryRunWorkstation
│   │   │   └── Services/             # BleService, SettingsService, SettingsBinding, ProximityAutomationHost, notifier, media, script, updates
│   │   └── Test/                     # BLEUnlock.Test.csproj (837 tests), and the helpers shared by the other test projects
│   ├── BLEUnlock.ViewModel/          # The view models (net11.0)
│   │   ├── Lib/                      # TrayMenuViewModel, TrayStatus, DeviceMenu, TrayMenuReconciler, DeviceViewModel, AutomationViewModel, About, Set Password
│   │   └── Test/                     # 224 tests
│   ├── BLEUnlock.Windows/            # The Windows implementations of the model's interfaces
│   │   ├── Lib/                      # Win32 idle/lock/display/power, BLE watcher, toasts, start with Windows, unlock pipe, stored password, installer
│   │   └── Test/                     # 129 tests
│   ├── BLEUnlock.Windows.CredentialProvider/  # Sign-in plug-in for the lock screen, BLEUnlockWin.CredentialProvider.dll, Native AOT (Phase 11)
│   │   ├── Docs/                     # CREDENTIAL_PROVIDER.md
│   │   ├── Lib/
│   │   │   ├── Interop/              # COM interfaces from credentialprovider.h, written by hand
│   │   │   ├── Protocol/             # The pipe message shared with the tray app
│   │   │   ├── Exports.cs            # DllGetClassObject, DllCanUnloadNow, class factory
│   │   │   ├── BleUnlockCredentialProvider.cs  # The provider (no tile until the app asks to unlock)
│   │   │   ├── PasswordVault.cs      # The stored passwords, which only SYSTEM and administrators can open
│   │   │   ├── MachineSecret.cs      # Their encryption for this PC (DPAPI)
│   │   │   ├── PendingPassword.cs    # The password until LogonUI takes it: used once, wiped after 15 s
│   │   │   ├── LockedUser.cs         # The user who locked the session
│   │   │   ├── SignedInUser.cs       # Who is signed in to the session: tells a locked PC from the sign-in after a restart
│   │   │   ├── TimeLimit.cs          # Drops a Windows lookup that takes too long, so it can't hold up the lock screen
│   │   │   └── KerbUnlockLogon.cs    # Packs the password for an unlock
│   │   └── Test/                     # Stored passwords, protocol, packing, COM round trip, the native DLL (111 tests)
│   └── BLEUnlock.Wpf/                # The tray app, built as BLEUnlockWin.exe
│       ├── Lib/
│       │   ├── App.xaml(.cs)         # Startup: single instance, services, tray icon, 1 Hz tick
│       │   ├── AppServices.cs        # Creates every service (composition root)
│       │   ├── Assets/BLEUnlockWin.ico   # App icon (tools/MakeAppIcon.cs)
│       │   ├── UnlockSupportCommand.cs   # The elevated copy's switches: installing the plug-in, setting and removing the password
│       │   └── View/                 # TrayIcon (NotifyIcon), TrayMenuBuilder (its menu items), AppTrayHost, UpdatePrompt, AboutWindow, SetPasswordWindow, AppIcons
│       └── Test/                     # AppServices, startup, icons, the unlock-support command, the tray menu and tray host, the build version, the carried plug-in (103 tests)
├── docs/                             # Plan and whole-app technical documentation
├── tools/                            # Export-Strings.ps1 / Import-Strings.ps1 (translations as CSV); MakeAppIcon.cs (the .ico)
├── global.json                       # Pins the .NET SDK (11.0.1xx) and selects the Microsoft Testing Platform runner
├── .gitignore
└── README.md
```

## 🐛 Known Limitations

1. **Rotating addresses.** Most phones advertise with random addresses that change over time. Once Windows has a Bluetooth LE pairing with the phone, it reports the phone under its fixed address and the app monitors it normally; this was seen with an iPhone on 2026-12-28, but not yet over hours or restarts. Add device doesn't always make that pairing. Without it the phone is listed in grey, and ticking it follows it by the name it gives, which needs the phone to be paired with the PC (an unpaired iPhone only says "iPhone"). Following by name is not yet tried with a phone in the app. Hold Shift while the menu is open to see addresses and IDs.
2. **Automation locks for real.** Start the app with `--dry-run` to only see what it would do.
3. **The tray icon starts hidden.** Windows 11 puts new notification-area icons behind the **^** overflow arrow until the user pins them.
4. **Not code-signed.** SmartScreen and Smart App Control may warn about or block the exe until releases are signed.

## 🎯 Next Steps

The roadmap in [`docs/PLAN.md`](./docs/PLAN.md) §5 replaces the earlier phase list in this README:

| Phase | Name |
|-------|------|
| 5 ✅ | Real BLE hardware integration (live device list and RSSI source) |
| 6 ✅ | Proximity automation engine (thresholds, Away After, No-Signal Timeout, idle check, `LockWorkStation()`) |
| 7 ✅ | System tray experience parity (tray-first app) |
| 8 ✅ | Settings & options — in the tray menu |
| 9 ✅ | Lock-side options: notifications, display off, pause media, event script, Minimum RSSI |
| 10 🟡 | Device identification (rotating addresses) — recognising phones is open (PLAN D4) |
| 11 🧪 | Real unlock (credential provider) — works on a real lock screen with local and Microsoft accounts; a release build not yet tried there |
| 12 🟡 | Polish & release — updates, About, icons, languages and the single-exe release build done; signing at public release, review of the AI translation drafts |

## 📄 License

MIT License - See LICENSE file for details.

## 🙏 Credits

- **Original macOS BLEUnlock:** Takeshi Sone / Skyearn
- **Windows Port:** .NET 11 + WPF + MVVM pattern
- **Test Framework:** xUnit v3 with Microsoft Testing Platform (MTP)

---

**Phase Status:** Phases 1–9 complete, 10–12 partly — tray app, real Bluetooth, real locking and unlocking  
**Last Updated:** December 29, 2026
