# Architecture

How WanderLock is put together. For why, see [`DECISIONS.md`](./DECISIONS.md); for how it compares with the macOS app, [`FEATURE_COMPARISON.md`](./FEATURE_COMPARISON.md).

**Platform:** .NET 11. The model and view models target plain `net11.0`; the Windows library and the WPF app `net11.0-windows10.0.19041.0` (WPF with a WinForms tray icon)
**Pattern:** MVVM, composed by hand in one class (`AppServices`): constructor injection, no container
**Tests:** xUnit v3 on Microsoft Testing Platform, Moq

---

## Overview

A tray app. It listens to Bluetooth LE advertisements, smooths each monitored device's signal strength, and decides from the Mac app's rules when the user has walked away (lock the PC, or turn the display off) and come back. Everything is driven from the tray menu, which also shows the live signal and what automation last did.

Automatic locks are real: the engine is given `WindowsWorkstation`. With `--dry-run` or `--simulate` it gets `DryRunWorkstation`, which reports what it would do (`--simulate --live` in a Debug build is real, for the VM). Real unlock goes through a Windows sign-in plug-in, installed from the tray.

The macOS source is in the folder `BLEUnlock` of [Skyearn/BLEUnlock](https://github.com/Skyearn/BLEUnlock), mainly `AppDelegate.swift` (menu, actions, locking) and `BLE.swift` (scanning, devices, presence).

---

## Layers

One project per layer, each in its own folder under `src/`: the code in `Lib/`, its tests in `Test/` (side by side, because a project compiles everything below its own folder), and documents about that project alone in `Docs/`. Each arrow is a project reference, so the compiler keeps the layers apart:

```
WanderLock.Wpf ──────────► WanderLock.ViewModel ──► WanderLock.Model
   │                                                 ▲
   └──► WanderLock.Windows ───────────────────────────┘
              └──► WanderLock.Windows.CredentialProvider
```

```
src/WanderLock.Model/Lib/       the model, plain net11.0 with no packages (namespace WanderLock): Device, Settings, AppInfo, MonotonicClock, SingleListener
  Bluetooth/         pure Bluetooth logic: senders, addresses, IDs, following by name, names and descriptions, simulated devices
  Proximity/         pure presence logic, the automation engine and the unlocker, plus the PC-side interfaces and DryRunWorkstation
  Services/          services and the interfaces they depend on
  Localization/      UI text: IStrings, Text, Strings.resx (English) and one Strings.<language>.resx per translation
src/WanderLock.ViewModel/Lib/   tray menu, monitoring (and following by name), the last lock and latest action, About, Set Password (net11.0, MVVM Toolkit)
src/WanderLock.Windows/Lib/     Windows implementations of the model's interfaces (WinRT, Win32, registry, the stored password, SMTC, toasts, the unlock pipe, the installer)
src/WanderLock.Wpf/Lib/         the WPF app, built as WanderLock.exe: App, AppServices (composition root), the unlock-support command
  View/              TrayIcon, AppTrayHost, AboutWindow, SetPasswordWindow, AppIcons (the tray and app icons, drawn from the macOS SVG artwork)
```

Namespaces are the project name (without the `.Model` of the shared project) plus the folders inside `Lib/` (tests: inside `Test/`, as in `WanderLock.Test.Proximity`); the projects declare the namespaces they use as global usings, so files rarely need `using` lines of their own. Inside a `WanderLock.*` namespace, WinRT's `Windows.*` is reached through `using` lines at the top of a file, because a bare `Windows.` there means `WanderLock.Windows`. Names the PC sees stay `WanderLock` (the exe, the plug-in DLL, `%APPDATA%\WanderLock`, the pipe, the toasts' app ID).

`src/WanderLock.Windows.CredentialProvider/Lib/` is the sign-in plug-in, a Native AOT DLL (`WanderLock.CredentialProvider.dll`) that the lock screen (LogonUI.exe) loads as SYSTEM. It is described in [`CREDENTIAL_PROVIDER.md`](../src/WanderLock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md).

**The rule:** `WanderLock.Model` and `WanderLock.ViewModel` never refer to Windows or WPF, and the model never refers to the view models; the project references enforce both. Each interface lives next to the code that uses it, and `AppServices.cs` is the only place that chooses an implementation. Another front end (a custom view, MAUI, macOS) would add its own project beside `WanderLock.Wpf`, reusing the model and view models. This is what lets every class below the shell be tested without Windows doing anything.

Classes that show text take `IStrings` like any other dependency; the windows get their text from their view models. See [`LOCALIZATION.md`](../src/WanderLock.Model/Docs/LOCALIZATION.md).

### Conventions

- **One listener, not events.** A source that by design reports to one listener offers `IDisposable Listen(...)` (backed by `SingleListener<T>`): the callbacks take the value directly, a second listener is refused, and disposing the handle stops them. The one event left is `IBleService.BluetoothAvailabilityChanged`, which the host and the notifier both watch.
- **Settings change in one way only,** through `ISettingsService.Change(s => …)`. They are the single source of truth, also for which devices are monitored: to monitor a device, change the settings.
- **Devices are known by ID** (`BleSender.Id`), never by address, because a system may hide the address:
  - *A fixed address:* the ID is derived from it (`DeviceIdentity.IdFor`). A phone that Windows has an LE pairing with is heard under its fixed address.
  - *An ID from the system,* where the address is hidden (macOS): `BleSender.FromSystemId`.
  - *Followed by name:* the ID is derived from the name (`DeviceIdentity.IdForName`).
- **What differs between systems comes from the front end:** the event script's command, the file types an update can have, and all file paths. The model has no Windows paths in it.
- **The password can be stored and removed, never read:** `IPasswordStore` has no way to get it back.
- **Log text is English and names no device:** `DeviceNumbers.Of(id)` gives "device 1". Use `Info`, `Detail`, `Problem` and `UnexpectedError` on `ILog`.

### Switches for development

| Switch | Effect |
|---|---|
| `--dry-run` | Real Bluetooth, but the menu only shows what the app would do ("Last lock (dry run)") |
| `--simulate` | Three made-up devices instead of Bluetooth: Phone (−52 dBm), Watch (−67) and Tag (−81). A dry run too, and without a log. Monitoring the Tag shows a lock after about 15 seconds; choose **Minimum RSSI › No Minimum** first to list it |
| `--simulate --live` | Debug builds only: really locks and unlocks, with the made-up devices. Monitor the Phone only; the Tag would lock the PC again at once |

### WanderLock.Bluetooth

| Type | Role |
|---|---|
| `BleSender` | Who sent an advertisement: its device ID, and its address where the system gives one (macOS hides it). Everything after the advertisement source goes by the ID |
| `DeviceIdentity` | Formats and parses addresses; `IdFor(address)` is the stable device ID used for monitoring |
| `NameFollower` | Follows a device whose address rotates by the name it gives: while it is quiet, reads the names of nearby rotating addresses with the same maker (through `IDeviceNameReader`) until one matches |
| `NearbyIdentifier` | Asks the nearby devices that only say "iPhone, iPad or Mac" for their name and model, once, when the user wants it: one at a time, with progress and a way to stop |
| `IPairedDeviceNames` | The names the system keeps for paired devices, by device ID, for one that advertises none (`WindowsPairedDeviceNames`) |
| `DeviceNaming` | macOS naming rules: temporary-looking names, iBeacon labels, default names ("iPhone") |
| `DeviceDescriptions` | What a device without a name is, from one advertisement: Apple data types, well-known services, the maker |
| `AppleModelNames`, `MacModelNames` | Apple model numbers to names ("iPhone17,1" → "iPhone 16 Pro"), from the Mac app's table and, for devices released since, AppleDB; Macs from Apple's support pages |
| `SimulatedAdvertisementSource` | `--simulate`: three fixed devices advertised on start and every tick |

### WanderLock.Proximity

| Type | Role |
|---|---|
| `ProximityEvidence`, `AutomaticLockSafety` | Ported from `ProximityEvidence.swift`: median smoothing, stable-close and weak evidence, the lock decision. One difference: weak evidence outlasts a gap of more than 5 s between samples, so a distant device heard only now and then counts as away |
| `ProximityMonitor` | Per-device presence and the any/all rules; reports each update to the engine. The Mac's timers are deadlines checked by `Tick()` |
| `ProximityAutomationEngine` | Acts on presence: locks or turns the display off, wakes it on return, waits for idle when asked; when both rules hold ("any away" with one device away and another close) the lock wins, as on the Mac; locking turned back on while a device is away locks a second later (`LockResumeDelay`); then passes the update on to the unlocker; then reports locks and returns to the reactions |
| `ProximityUnlocker` | When to unlock (macOS `updatePresence`, `tryUnlockScreen`, `onUnlock`): asks `IUnlockRequester` if a password is stored; never while the lock rule holds; wakes the display first if Wake the Display is on; the rules for locks the app didn't make; retries; then reports to the reactions: `UnlockRequested`, `Unlocked`, `UnlockedManually`, `PasswordMissing`, `PasswordRejected`, `SessionLocked`, `SessionUnlocked` |
| `SessionLock` | What the unlocker knows about one lock: who made it (`LockKind`), whether presence may undo it, the attempts made, a rejected password, the last request. A new one for each lock, so nothing carries over |
| `AutomationReactions` (`IAutomationReaction`) | Tells the parts that react to automation and unlocking what happened, in a written order; a part that throws is logged and the others still hear the news |
| `IWorkstation`, `IIdleTimeSource`, `ISystemPowerEvents`, `ISessionEvents`, `IDisplayEvents`, `IUnlockRequester`, `IUnlockSupport` | What the engine and services need from Windows. `IUnlockRequester` asks the sign-in plug-in to unlock (`PipeUnlockRequester`); `IUnlockSupport` tells whether the plug-in is installed, and whether an update is offered or needed (`UnlockSupport`, by the plug-in's own version, `PlugInVersion`). `IWorkstation.IsSimulated` marks the dry run |

### WanderLock.Services

| Type | Role |
|---|---|
| `BleService` (`IBleService`) | Scanning lifecycle and retries, devices heard recently, the monitored set, the RSSI sample stream |
| `IAdvertisementSource` | Where advertisements come from: `WinRtAdvertisementSource` or `SimulatedAdvertisementSource` |
| `SettingsService` (`ISettingsService`) | Loads and saves `Settings`; `Change()` is the only way to change them, and logs each change and a failed save |
| `SavedSettings` | The settings as JSON: reads them one by one, and keeps what this version doesn't know or understand |
| `ISettingsStore` | Where the service keeps the settings, as text: `SettingsFile`, a file at the path the front end gives |
| `IPasswordStore` | Whether an unlock password is stored; storing and removing it. It can't be read back. On Windows `WindowsPasswordStore`, over the plug-in's `PasswordVault` |
| `SettingsBinding` | Applies settings to Bluetooth (monitored and followed devices) and the engine, at startup and after each change |
| `ProximityAutomationHost` | Connects `BleService` to the monitor and engine; suspends them during sleep or while Bluetooth is off |
| `AutomationTick` | What the app does once a second, in a written order, and through `StepRunner`: a step that throws is logged once and the others still run |
| `LockNotifier` | Lock toast (removed on return), the Bluetooth-off warning, and "Password is not set." (removed on unlock) |
| `MediaPauser` | Pauses playing media on a lock and resumes it after unlock |
| `EventScript` | Runs the user's script on `away`, `lost`, `back`, `unlocked` and `unlocked-manually` (`EventScript.Events`), with the command the front end gives (`WindowsEventScript`: PowerShell with `%APPDATA%\WanderLock\event-actions.ps1`). `EventScriptEditor` opens the script in Notepad for the menu, and creates a missing one from `WindowsEventScript.NewFile` |
| `ILog`: `FileLog`, `RedactingLog`, `NoLog` | The log: files by day and size in a folder the front end chooses (`WindowsLogFolder`), behind a filter that takes out paths, addresses, account IDs, and the names of the account and the computer; nothing with the simulated devices |
| `RunLog` | The log's lines about the run itself: its start, its end, and at the next start that the last run had no end (a crash, ended by force, or the PC going off) |
| `AutomationLog`, `SignalLog` | What is logged about locks, returns, unlocks and why the PC stayed locked, and about the monitored devices' signal; `DeviceNumbers` calls them "device 1", "device 2" |
| `IdentifyLog` | For the Detailed log: when Identify Nearby Devices becomes available or unavailable, at most one line in 10 seconds |
| `LogFolder` (`ILogFolder`) | Opens the logs' folder, for the About window |
| `UpdateChecker` | The macOS update check: reads the latest GitHub release (`IReleaseSource`), picks a download of the types the front end gives, compares versions (`AppVersion`), remembers a pending update in the settings, notifies once per run and once more for each important update |
| `ImportantUpdateLine` | Finds the line in the release notes that marks a security fix, and takes only its number |
| `AutomaticUpdateChecks` | Runs the daily check at startup and two seconds after each unlock |

`AutomationLog`, `AutomationViewModel`, `LockNotifier`, `MediaPauser`, `EventScript` and `AutomaticUpdateChecks` are the reactions (`IAutomationReaction`), told in that order by `AutomationReactions` once the engine and the unlocker have acted. Each implements only the news it cares about; adding another reaction means implementing the interface and adding it to the list in `AppServices`, not changing the engine or the unlocker.

### WanderLock.ViewModel

| Type | Role |
|---|---|
| `TrayMenuViewModel` | The whole tray menu as `TrayMenuItem` trees: the status lines, then the parts below in order; the Mac's `constructMenu` |
| `TrayStatus` | The status line at the top of the menu, the tray tooltip and the icon state, worked out from the monitored devices and the monitor. A monitored device silent for 10 s (`SilentAfter`) shows "No signal for 10 s" instead of its last signal and "Present", until it counts as away; only the texts depend on that |
| `DeviceMenu` | The Devices submenu: the pairing hint, nearby and monitored devices, how each is named and described, Identify Nearby Devices, and Minimum RSSI |
| `SignalMenu` | Away Below, Back Above, Away After and No-Signal Timeout, each line showing the value chosen |
| `WhenAwayMenu`, `WhenBackMenu`, `SetupMenu` | The submenu of each name |
| `RequestedUpdateCheck` | A check that the user asks for, with Check for Updates… or a click on the notification about a new version: asks GitHub and shows the result, one at a time |
| `UnlockSupportUpdate` | Update Unlock Support…, and the notification at the start about a newer sign-in plug-in, once for each version |
| `SettingsEditor` | Makes the changes for those parts, and keeps the error of the last one that could not be saved |
| `TrayMenuReconciler` | Updates an open menu in place by item key, so it can refresh every second without closing submenus |
| `DeviceViewModel` | The device list and monitoring changes (saved through `ISettingsService`) |
| `AutomationViewModel` | What automation last did: dry run or real, the last lock, the last unlock, the latest action |
| `AboutViewModel` | The About window's text, licence and links (opened through `IUrlOpener`) |
| `StartHint` | The notification at the start: what the app does and where to begin while no device is chosen, or that the settings need a newer version |
| `SetPasswordViewModel` | Set Password… text, saving, and removing the stored password. The password goes from the `PasswordBox` straight to `Save`, never bound |

### Shell

`App.xaml.cs` starts a single instance, creates `AppServices` and the tray icon, and runs a 1-second `DispatcherTimer` on the UI thread. `TrayIcon` shows the WinForms `NotifyIcon` and context menu; `AppTrayHost` performs the menu's window and process actions (About, Quit, Bluetooth settings, Edit Event Actions…), and starts an elevated copy of the app for what needs an administrator: installing and removing unlock support, setting and removing the password (`UnlockSupportCommand`, DECISIONS.md 18). That copy shows the Set Password… window. There is no main window, as on the Mac (DECISIONS.md 7). `Application.SetColorMode(SystemColorMode.System)` makes the WinForms menu follow Windows' light or dark mode; the menu uses only system colours (grey entries are `SystemColors.GrayText`).

`AboutWindow` shows `AboutViewModel`; `AppTrayHost` keeps one open at a time. `View/AppIcons` draws the macOS padlock paths (`icons/*.svg`) with WPF's path parser and GDI+: the tray icon per `TrayIconStyle` in the taskbar's colour (redrawn when the theme changes), and the app icon used by the window, the notification header (a PNG under `%LOCALAPPDATA%\WanderLock`) and the `.exe` (`WanderLock.Wpf/Lib/Assets/WanderLock.ico`, regenerated with `dotnet run tools/MakeAppIcon.cs`).

---

## Runtime flow

### Startup

1. `AppServices` creates every service once, top to bottom in a written order (the Windows event sources capture the UI thread here), and will dispose them in reverse at exit; `--simulate` swaps in `SimulatedAdvertisementSource`, and it and `--dry-run` the dry-run workstation.
2. Within it, the reactions come before the engine (`LockNotifier` watches Bluetooth from then on), and `SettingsBinding` registers the saved monitored and followed devices with `BleService`.
3. `AppServices.CreateTrayIcon` shows the tray icon.
4. `ProximityAutomationHost.Start()` copies the monitored set to the monitor and starts scanning.
   `AutomaticUpdateChecks` runs its startup check (nothing unless the user turned automatic checks on).
5. Every second, a timer calls `AutomationTick.Tick()`: `ProximityAutomationHost.Tick()` (Bluetooth retry and the simulated source, then the engine, then `SignalLog`), then `IdentifyLog`, then `ProximityUnlocker.Tick()` (retries, the unlock after a display wake), then the last-lock text and the tray refresh. An error in one of them, such as in drawing the icon, doesn't stop the others.

All of this runs on the UI thread: WinRT and Windows events are posted to it, so the monitor, engine and view models are single-threaded.

The decision path runs in a written order: the monitor reports each presence update to the engine, which acts on it and then passes it to the unlocker (each through `Listen`, one listener each). A lock reaches the unlocker as it happens, before the update that caused it; then the reactions hear of it. The unlocker also hears session locks and unlocks (`ISessionEvents.Listen`), and tells the reactions once it has acted.

### From advertisement to lock

1. `WinRtAdvertisementSource` reports the sender (`BleSender`), RSSI, name, services and manufacturer data to `BleService`.
2. `BleService` drops Exposure Notification beacons, recognises a device followed by name under its current address, updates the device list and names, and reports an `RssiSample(deviceId, rssi)` to its listener.
3. `ProximityAutomationHost` passes the sample to `ProximityMonitor.OnSample`, which updates that device's evidence and deadlines. A sample that counts also goes to `SignalLog`.
4. When the lock rule is met (all or any devices away, or the signal lost), the monitor reports a presence update to the engine; the engine checks once a second until a lock is confirmed (idle time, already locked) and then does what is ticked under When Away: lock, turn the display off, or both. With both, the display goes off only once the lock is confirmed, and not if the user is back by then. If the lock does not work (Windows refuses the lock), nothing is reported and the engine tries again each second while the lock rule holds. If Windows accepts it, that only means the lock was started: when no session lock is reported within 5 seconds (`WindowsWorkstation.ConfirmWithin`), Windows is asked, and if the PC is still open the engine takes the report back (`LockDelay.Unfinished`) and tries again.
5. The engine tells the unlocker, then the reactions (`AutomaticallyLocked`: reason, outcome, device, RSSI, `IsSimulated`): the status line, notifier, media pauser and event script, ignoring simulated locks where they would act on the PC.
6. When the device is stably close again the engine reports `UserReturned`, once for each lock, with the `AwayAction` it ends (script `back`, unless that was simulated); if the PC wasn't locked, it first wakes the display when Wake the Display is on. The lock toast is removed.

### From return to unlock

1. `ProximityUnlocker` learns how the session was locked: from the engine (`Listen`) or Windows (`ISessionEvents.Listen`, for Win+L and idle locks).
2. On stable close evidence it checks the macOS conditions: still locked, unlocking on, the display on (with Wake the Display it wakes the display first, at most every 15 s; with unlocking off it stops there). After a Win+L or idle lock the device must have gone away and come back (it may have left before the lock, if the PC was not in use then: `ProximityMonitor.UserHasLeft`), or as `Settings.OtherLockUnlock` says (a screen woken by someone other than the app, or never; DECISIONS.md 15). Nothing is woken for a lock that may not be undone yet.
3. If a password is stored (`IPasswordStore.HasPassword`) it calls `IUnlockRequester.RequestUnlock`, up to 3 times 5 s apart while still locked; with none, or if the plug-in can't read it (`NoPassword`), it reports `PasswordMissing` once per lock. The result is `Sent`, `PasswordRejected` or why the plug-in didn't take the request (`NotListening`, `NoAnswer`, …), which is reported as `UnlockNotSent`, once per lock for each reason; on `PasswordRejected` it stops for this lock and reports `PasswordRejected` (the notifier asks for Set Password…).
4. Only a request the plug-in accepted (`Sent`) is reported as `UnlockRequested` and remembered; any other just uses up an attempt. A session unlock within 10 s of an accepted request is reported as `Unlocked` (script `unlocked`), unless Windows has since rejected the password; any other unlock while unlocking is on as `UnlockedManually` (script `unlocked-manually`). Then every session unlock is reported as `SessionUnlocked` (media resumes, the update check follows).
5. In dry run nothing is asked: the first time an automatic lock's device returns, `UnlockRequested` reports what would have happened.

The sign-in plug-in is the other end of `IUnlockRequester`: `PipeUnlockRequester` asks it through a pipe owned by SYSTEM, and it signs in once with the password it keeps. The app never has the password. How that works, and how the plug-in is installed, is in [`CREDENTIAL_PROVIDER.md`](../src/WanderLock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md).

### Settings changes

A tray menu action calls `ISettingsService.Change(s => ...)`: the copy is validated, replaces the settings, the change is reported to `SettingsBinding` (the service's one listener) and the file is saved. `SettingsBinding` hands the monitored and followed devices to `BleService` and reconfigures the engine (and through it the monitor). Monitoring changes are settings changes like any other, made by `DeviceViewModel.SetMonitoring`; `BleService` reports a new monitored set only if it differs, and `ProximityAutomationHost` copies it to the monitor.

### Sleep and Bluetooth off

`ProximityAutomationHost` suspends the engine while the system sleeps or Bluetooth is unavailable: pending locks are canceled and old readings are discarded. `BleService` retries scanning every 5 seconds.

When the engine resumes, the times start again. `ProximityMonitor` counts each device as unknown, neither close nor away, until it is either seen close, or weak for Away After or silent for the No-Signal Timeout. In the last two cases it counts as away and can lock the PC, even if it hasn't been close since. While a device is unknown and none is close, the tray shows "Not seen since wake" with the paused icon.

Going away without having been close since the suspension (`ProximityMonitor.SawDeparture` is false) counts for less:

- **The engine doesn't lock again** if it had already locked for this absence, because someone has signed in by hand since.
- **The unlocker doesn't take it for going away and coming back,** which would undo a Win+L lock.

---

## Persistence

- **File:** `%APPDATA%\WanderLock\settings.json`, the whole `Settings` object as JSON (`System.Text.Json`), after the file's format (`Format`) and the version that saved it (`SavedBy`). `SettingsFile` reads and writes it for `SettingsService`. `WindowsAppFiles` (in `WanderLock.Windows`) holds this path and those of the passwords, event script and logs; the model knows none of them. Given another settings file, as in tests, the app looks for the others beside it.
- **Robustness:** missing properties keep their defaults; a file that another program holds is tried again for up to 0.8 seconds; an unreadable file gives the defaults, and before the first save replaces it, it is backed up as `settings.unreadable.json` beside it (one backup; if that fails, nothing is saved). `SavedSettings` reads each setting by itself, and each device in a list: one that it can't understand falls back to `Settings.Fallback()` (both RSSI thresholds, if they contradict each other), and the others are kept. These are the defaults, except that settings about unlocking get the choice that unlocks least. The log names the settings that fell back, but not their values.
- **Other versions:** the rules are in [`settings.md`](./requirements/functional/settings.md). A save replaces only what differs from the file, so settings that this version doesn't know, and values that it doesn't understand, stay in it. Before the first save over an earlier version's file, it is copied to `settings.previous.json` (one copy; if that fails, nothing is saved). With a newer format than `SavedSettings` knows, nothing is saved and nothing unlocks (`Settings.IsFromNewerVersion`); changes apply until the app stops, and the menu and a notification at the start say that a newer version is needed.
- **Saving:** the settings are written to `settings.json.new`, which then takes the place of `settings.json`. A crash while saving leaves the old settings or the new ones, never a damaged file.
- **Older files:** options that are gone or have another name now are read by `RetiredSettings` and turned into today's, unless the file has today's name too; the next save writes only today's names. The paired-device keys that earlier versions could save are ignored, and gone at the next save. So is `AutoCheckUpdates`, which the first betas saved as on although nobody could choose it.
- **Logs:** `%LOCALAPPDATA%\WanderLock\logs`, one file a day, split at 1 MB; at most 100 files and 31 days. Each file that a running app goes on with starts with its version and settings. No device names, addresses or secrets.
- **Secrets:** the unlock passwords are the plug-in's: one file per user in `C:\Program Files\WanderLock\data` (`PasswordVault`), which only SYSTEM and administrators can open, encrypted with DPAPI for this PC. The app sees only whether there is one.

| Setting | Default | Setting | Default |
|---|---|---|---|
| `BackRssiThreshold` | −60 dBm | `LockWhenAway` / `UnlockWhenBack` | on |
| `AwayRssiThreshold` | −80 dBm | `MinimumRssi` | −70 dBm (null: none) |
| `AwayAfter` | 15000 ms | `TurnOffDisplayWhenAway` | off |
| `SignalTimeout` | 60000 ms | `WakeDisplayWhenBack` | on |
| `LockOnSignalLoss` | on | `PauseMediaWhileLocked` | off |
| `PreventLockWhileInUse`, `InUseFor` | on, 15000 ms | `NotifyOnLock` | on |
| `BackDeviceRule` | any close | `CheckForUpdatesAutomatically` | off |
| `AwayDeviceRule` | all away | `MonitoredDevices`, `FollowedDevices` | empty |
| `OtherLockUnlock` | away and back | `LastUpdateCheck`, `PendingUpdate` | none |
| `UnlockWithDevicesFollowedByName` | off | `LogDetail` | normal |

---

## Mapping from the macOS source

The port keeps the macOS algorithms, rule names and tests; the class layout follows SOLID instead of the Mac's two large files. Windows code points back to the Swift it ports in its comments.

| macOS (Swift) | Windows (C#) | Notes |
|---|---|---|
| `ProximityEvidence.swift`: `ProximityEvidence`, `AutomaticLockSafety`, `ProximityLockReason` | `WanderLock.Model/Lib/Proximity/ProximityEvidence.cs` | Same rules (the reason is `AwayReason` here), except that gaps between weak samples count towards Away After |
| `Tests/main.swift` | `ProximityEvidenceTests.cs` | Same scenarios, order and messages |
| `BLE.swift`: `BLE` (scanning, device list, monitored set) | `BleService` (`IBleService`) | Advertisements come through `IAdvertisementSource`: `WinRtAdvertisementSource`, or `SimulatedAdvertisementSource` with `--simulate` |
| `BLE.swift`: `MonitoredDeviceState`, `updatePresence`, `UnlockDeviceLogic`/`LockDeviceLogic` | `ProximityMonitor`, `BackDeviceRule`/`AwayDeviceRule` | Timers became deadlines checked by `Tick()` |
| `BLE.swift`: `Device`, `looksLikeTemporaryBroadcastName`, iBeacon names | `WanderLock.Model/Lib/Device.cs`, `DeviceNaming` | |
| CoreBluetooth's peripheral identifier | `BleSender`, `DeviceIdentity`, `NameFollower` | Windows reports a phone with an LE pairing under its fixed address; one without is followed by its name (DECISIONS.md 20) |
| `AppDelegate`: `updatePresence`, `evaluateAutomaticLock` | `ProximityAutomationEngine` | |
| `AppDelegate.lockOrSaveScreen` | `ProximityAutomationEngine`, through `IWorkstation` | Lock, turn the display off, or both; no screensaver (DECISIONS.md 17) |
| `AppDelegate.lockNow` | — | Left out: Win+L (DECISIONS.md 17) |
| `AppDelegate.constructMenu` and the menu actions | `TrayMenuViewModel` and the menu parts it puts in order | Shown by `TrayIcon`; `TrayMenuReconciler` updates the open menu |
| `AppDelegate`: preferences (`UserDefaults`) read at launch and in each action | `SettingsService` (`ISettingsService`), `SettingsBinding` | |
| `AppDelegate.notifyUser`, `bluetoothPowerWarn` | `LockNotifier` | `WindowsToastNotifier` |
| `AppDelegate.pauseNowPlaying`, `playNowPlaying` | `MediaPauser` | `SmtcMediaSessions` |
| `AppDelegate.runScript` | `EventScript` | |
| `AppDelegate`: `NSWorkspace` sleep/wake observers | `ISystemPowerEvents` → `ProximityAutomationHost` | Suspends and resumes monitoring |
| `AppDelegate`: `com.apple.screenIsUnlocked` | `ISessionEvents` (`WindowsSessionEvents`) → `ProximityUnlocker` | Passed on to the reactions as `SessionUnlocked` |
| `AppDelegate.setLaunchAtLogin` | `ILaunchAtLogin` (`RegistryLaunchAtLogin`) | |
| `AppDelegate.updatePresence` (unlock part), `tryUnlockScreen`, `onDisplayWake`, `onUnlock`, `lockNow` (`manualLock`) | `ProximityUnlocker` | The typing of the password becomes `IUnlockRequester` (`PipeUnlockRequester` → the sign-in plug-in) |
| `AppDelegate.askPassword`, Keychain item | `SetPasswordViewModel`, `SetPasswordWindow` (in the elevated copy), `WindowsPasswordStore` | |
| `AppDelegate` displayDidSleep / displayDidWake | `WindowsDisplayEvents` (`GUID_CONSOLE_DISPLAY_STATE`) | |
| `PresenceWakePolicy.swift` | Not ported yet | Its wake throttling is `ProximityUnlocker.MinimumWakeInterval` |
| `appleDeviceNames.swift` | `AppleModelNames` | The Mac's table (to 2021), plus the iPhones, iPads, Apple Watches, Apple TVs and HomePods released since, checked against appledb.dev (December 2026); Macs since 2011 from Apple's support pages |
| `LEDeviceInfo.swift` | `DeviceDescriptions`, `WinRtDeviceNameReader` | Descriptions come from advertisements; the model is read only for devices followed by name |
| `checkUpdate.swift`; `AppDelegate.checkForUpdates`, `runAutomaticUpdateCheck` | `UpdateChecker`, `AutomaticUpdateChecks`, `GitHubReleaseSource` | Automatic checks are off by default (DECISIONS.md 11); important updates are new here |
| `t("key")` and `*.lproj/Localizable.strings` | `strings[Text.Key]` (`IStrings`), `Localization/Strings*.resx` | Same keys; the Mac's translations imported where the English matches |
| `AboutBox.swift` | `AboutViewModel`, `AboutWindow` | Adds the MIT licence notice; links to the macOS originals |
| `icons/*.svg`, `icons/mkicons`, `StatusBarConnected`/`Disconnected` | `AppIcons`, `TrayIconStyle`, `tools/MakeAppIcon.cs` | Same paths, drawn at any size; filled padlock while the device is close |

---

## Testing

All new code is written test-first. Per layer:

- **Pure logic** (`WanderLock.Bluetooth`, `WanderLock.Proximity`): the real classes, with time passed in as `Func<TimeSpan>` so tests never wait. The Mac's own test scenarios are ported as they are.
- **Services and view models:** real `BleService` (simulated, or driven by `FakeAdvertisementSource`), real `SettingsService` with an `InMemorySettingsStore`, and Moq for the Windows-facing interfaces: `Mock.Of` for stubs (idle time, a workstation), `Verify` and `Invocations` for calls (tray host, process launcher), `Raise` for events (sleep, session unlock).
- **Hand-written fakes** only where a test drives or inspects state: `TestDoubles.cs` (`FakeAdvertisementSource`, `RecordingWorkstation`, `InMemorySettingsStore`), plus a few single-use ones (`FakeMedia`, `RecordingToasts`, the engine tests' workstation).
- **Windows classes** (`WanderLock.Windows`): tested where Windows can be used safely (registry under a per-test key, idle time, session events, toast XML); locking the PC, turning the display off and real Bluetooth are checked by hand.
- **Sign-in plug-in:** the protocol and packing as plain code; the pipe server, the requester's owner check and the provider's whole unlock flow over real pipes in-process; install and uninstall under a test registry key; the provider through a COM round trip in .NET (DllGetClassObject → IClassFactory → ICredentialProvider); and the same checks against the published native DLL, loaded with `NativeLibrary` as the lock screen would (skipped until it has been published).

```bash
dotnet test --solution src\WanderLock.slnx --verbosity minimal
```

Each project has its own test project (`src/<project>/Test`), which refers only to what it tests, so the model's tests can't use a view model and the plug-in's tests run without the rest of the app. The shared helpers (`TestDoubles.cs`, `TestStrings.cs`, `TestPaths.cs`, `Deadline.cs`) live in `src/WanderLock.Model/Test` and are compiled into the test projects that use them. See [`TESTING_INSTRUCTIONS.md`](./TESTING_INSTRUCTIONS.md) for coverage. If Smart App Control blocks a freshly built test runner, run `dotnet exec` on its `.dll`.

---

## Related documentation

| Document | Focus |
|----------|-------|
| [`DECISIONS.md`](./DECISIONS.md) | Why it is built this way |
| [`FEATURE_COMPARISON.md`](./FEATURE_COMPARISON.md) | What works today compared with the Mac app |
| [`TESTING_INSTRUCTIONS.md`](./TESTING_INSTRUCTIONS.md) | Test and coverage commands |
| [`LOCALIZATION.md`](../src/WanderLock.Model/Docs/LOCALIZATION.md) | Languages and translating |
| [`CREDENTIAL_PROVIDER.md`](../src/WanderLock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md) | The sign-in plug-in: design, installing, testing it safely |
