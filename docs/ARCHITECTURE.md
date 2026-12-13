# Architecture - BLEUnlock Windows Port

How the Windows port of macOS BLEUnlock is put together today. For what is built and what is next, see [`PLAN.md`](./PLAN.md); for parity with the Mac app, [`FEATURE_COMPARISON.md`](./FEATURE_COMPARISON.md).

**Platform:** .NET 11, Windows (`net11.0-windows10.0.19041.0`), WPF with a WinForms tray icon
**Pattern:** MVVM, composed with `Microsoft.Extensions.DependencyInjection`
**Tests:** xUnit v3 on Microsoft Testing Platform, Moq

---

## Overview

A tray app. It listens to Bluetooth LE advertisements, smooths each monitored device's signal strength, and decides from the Mac app's rules when the user has walked away (lock the PC, or turn the display off) and come back. Everything is driven from the tray menu; an optional Status Window shows live readings.

Locking is a **dry run** for automatic locks until the lock threshold has been checked with a real phone: the engine is given `DryRunWorkstation`, which reports what it would do (`--live` gives it `WindowsWorkstation` for one run, for the VM). Lock Screen Now always locks for real. Real unlock goes through a Windows sign-in plug-in (Phase 11), installed from the tray.

The macOS source is at `..\BLEUnlockMac\BLEUnlock`, mainly `AppDelegate.swift` (menu, actions, locking) and `BLE.swift` (scanning, devices, presence).

---

## Layers

```
src/BLEUnlockWin/
  Model/Bluetooth/   pure Bluetooth logic: addresses, IDs, paired-address resolution, names, simulated devices
  Model/Proximity/   pure presence logic and the automation engine, plus the PC-side interfaces
  Model/Services/    services and the interfaces they depend on
  Localization/      UI text: IStrings, Strings.resx (English) and one Strings.<language>.resx per translation
  ViewModel/         tray menu, status window and device list state
  Platform/          Windows implementations of the interfaces (WinRT, Win32, registry, DPAPI, SMTC, toasts)
  Icons/             the tray and app icons, drawn from the macOS SVG artwork
  App, TrayIcon, MainWindow, AboutWindow, AppTrayHost, DependencyInjection   the WPF shell and composition root
```

```
src/BLEUnlockWin.CredentialProvider/   the sign-in plug-in, a Native AOT DLL loaded by the lock screen (LogonUI.exe)
  Interop/          COM interfaces and types from credentialprovider.h, written by hand
  Protocol/         the pipe message, shared with the tray app
  Exports, BleUnlockCredentialProvider, KerbUnlockLogon
```

The plug-in has no package references and no reflection, so Native AOT can compile it; it runs as SYSTEM inside LogonUI, so every COM method and entry point catches everything and fails closed with an HRESULT. COM goes through source-generated wrappers (`[GeneratedComInterface]`, `[GeneratedComClass]`, `StrategyBasedComWrappers`).

**The rule:** `Model` and `ViewModel` never refer to `Platform`. Each interface lives next to the code that uses it, and `DependencyInjection.cs` is the only place that chooses an implementation. This is what lets every class below the shell be tested without Windows doing anything.

Classes that show text take `IStrings` like any other dependency; only the Status Window's XAML reads it statically (`TExtension.Strings`, set once at startup). See [`LOCALIZATION.md`](./LOCALIZATION.md).

### Model/Bluetooth

| Type | Role |
|---|---|
| `DeviceIdentity` | Formats and parses addresses; `IdFor(address)` is the stable device ID used for monitoring |
| `PairedDeviceResolver` | Recognises a paired device by its identity address or a resolvable private address (cached per address) |
| `ResolvablePrivateAddress` | The Bluetooth Core `ah()` hash (AES-128) behind address resolution |
| `PairedIdentity` | A paired device: identity address, name, Identity Resolving Key |
| `DeviceNaming` | macOS naming rules: temporary-looking names, iBeacon labels |
| `SimulatedAdvertisementSource` | `--simulate`: three fixed devices advertised on start and every tick |

### Model/Proximity

| Type | Role |
|---|---|
| `ProximityEvidence`, `AutomaticLockSafety` | Ported line for line from `ProximityEvidence.swift`: median smoothing, stable-close and weak evidence, the lock decision |
| `ProximityMonitor` | Per-device presence and the any/all rules; raises `PresenceUpdated`. The Mac's timers are deadlines checked by `Tick()` |
| `ProximityAutomationEngine` | Acts on presence: locks or turns the display off, wakes it on return, waits for idle when asked; raises `AutomaticallyLocked` and `UserReturned` |
| `ProximityUnlocker` (`IUnlockEvents`) | When to unlock (macOS `updatePresence`, `tryUnlockScreen`, `onUnlock`): asks `IUnlockRequester` with the stored password; wakes the display first if Wake on Proximity is on; the Lock Screen Now and Win+L rules; retries; raises `UnlockRequested`, `Unlocked`, `Intruded`, `PasswordMissing` |
| `IWorkstation`, `IIdleTimeSource`, `ISystemPowerEvents`, `ISessionEvents`, `IDisplayEvents`, `IUnlockRequester` | What the engine and services need from Windows. `IUnlockRequester` is the sign-in plug-in, reached by `PipeUnlockRequester`; it is available once the plug-in is installed (`UnlockSupportInstaller`). `IWorkstation.IsSimulated` marks the dry run |
| `LockScreen`, `ManualLock` | How the PC is locked (screensaver, or lock then screen off); Lock Screen Now |

### Model/Services

| Type | Role |
|---|---|
| `BleService` (`IBleService`) | Scanning lifecycle and retries, devices heard recently, the monitored set, the RSSI sample stream |
| `IAdvertisementSource` | Where advertisements come from: `WinRtAdvertisementSource` or `SimulatedAdvertisementSource` |
| `SettingsService` (`ISettingsService`) | Loads and saves `Settings`; `Change()` is the only way to change them |
| `PasswordStore` (`IPasswordStore`) | The unlock password, in `%APPDATA%\BLEUnlockWin\password.bin`, encrypted with `ISecretProtector` (DPAPI) |
| `SettingsBinding` | Applies settings to Bluetooth (monitored and paired devices) and the engine, at startup and after each change |
| `ProximityAutomationHost` | Connects `BleService` to the monitor and engine; suspends them during sleep or while Bluetooth is off |
| `LockNotifier` | Lock toast (removed on return), the Bluetooth-off warning, and "Password is not set." (removed on unlock) |
| `MediaPauser` | Pauses playing media on a lock and resumes it after unlock |
| `EventScript` | Runs `%APPDATA%\BLEUnlockWin\event.ps1` on `away`, `lost`, `unlocked` and `intruded` |
| `UpdateChecker` | The macOS update check: reads the latest GitHub release (`IReleaseSource`), compares versions, remembers a pending update in the settings, notifies once per run |
| `AutomaticUpdateChecks` | Runs the daily check at startup and two seconds after each unlock |

`LockNotifier`, `MediaPauser` and `EventScript` only listen to the engine's and the unlocker's events; adding another reaction to a lock means adding another listener, not changing the engine.

### ViewModel

| Type | Role |
|---|---|
| `TrayMenuViewModel` | Builds the whole tray menu (status, devices, every settings submenu) as `TrayMenuItem` trees; the Mac's `constructMenu` |
| `TrayMenuReconciler` | Updates an open menu in place by item key, so it can refresh every second without closing submenus |
| `DeviceViewModel` | The device list and monitoring changes (saved through `ISettingsService`) |
| `AutomationViewModel` | Status texts: mode, presence, smoothed signal, last lock |
| `AboutViewModel` | The About window's text, licence and links (opened through `IUrlOpener`) |
| `SetPasswordViewModel` | Set Password… text and saving; `ShouldAskAtLaunch` is the macOS first-launch rule. The password goes from the `PasswordBox` straight to `Save`, never bound |

### Shell

`App.xaml.cs` starts a single instance, builds the container, and runs a 1-second `DispatcherTimer` on the UI thread. `TrayIcon` shows the WinForms `NotifyIcon` and context menu; `AppTrayHost` performs the menu's window and process actions (Status Window, About, Quit, Bluetooth settings, Lock Screen Now).

`AboutWindow` shows `AboutViewModel`; `AppTrayHost` keeps one open at a time. `Icons/AppIcons` draws the macOS padlock paths (`icons/*.svg`) with WPF's path parser and GDI+: the tray icon per `TrayIconStyle` in the taskbar's colour (redrawn when the theme changes), and the app icon used by the window, the notification header (a PNG under `%LOCALAPPDATA%\BLEUnlockWin`) and the `.exe` (`Assets/BLEUnlockWin.ico`, regenerated with `dotnet run tools/MakeAppIcon.cs`).

---

## Runtime flow

### Startup

1. `DependencyInjection.ConfigureServices` registers everything; `--simulate` swaps in `SimulatedAdvertisementSource`. The app hands the container's `IStrings` to the XAML extension.
2. `SettingsBinding` registers the saved monitored and paired devices with `BleService`.
3. `TrayIcon` appears; `LockNotifier`, `MediaPauser` and `EventScript` start listening.
4. `ProximityAutomationHost.Start()` copies the monitored set to the monitor and starts scanning.
   `AutomaticUpdateChecks` runs its startup check (nothing while update checks are off).
5. Every second: `host.Tick()` (Bluetooth retry and the simulated source, then the engine), then `ProximityUnlocker.Tick()` (retries, the Win+L delay when chosen, the unlock after a display wake), then the Status Window and tray refresh.
6. If the sign-in plug-in is available, unlocking is on and no password is stored, Set Password… opens (the macOS first-launch prompt).

All of this runs on the UI thread: WinRT and Windows events are posted to it, so the monitor, engine and view models are single-threaded.

### From advertisement to lock

1. `WinRtAdvertisementSource` raises `Received` with the address, RSSI, name, services and manufacturer data.
2. `BleService` drops Exposure Notification beacons, resolves a paired device's rotating address to its identity, updates the device list and names, and raises `RssiSampleReceived(deviceId, rssi)`.
3. `ProximityAutomationHost` passes the sample to `ProximityMonitor.OnSample`, which updates that device's evidence and deadlines.
4. When the lock rule is met (all or any devices away, or the signal lost), the monitor raises `PresenceUpdated`; the engine checks once a second until a lock is confirmed (idle time, already locked) and then calls `LockScreen.Perform` on its workstation.
5. The engine raises `AutomaticallyLocked` (reason, strategy, device, RSSI, `IsSimulated`); the notifier, media pauser and event script react, ignoring simulated locks where they would act on the PC.
6. When the device is stably close again the engine raises `UserReturned`; the lock toast is removed and a turned-off display is woken.

### From return to unlock

1. `ProximityUnlocker` learns how the session was locked: from the engine (`AutomaticallyLocked`), Lock Screen Now (`ManualLock.Locked`) or Windows (`ISessionEvents.Locked`, for Win+L and idle locks).
2. On stable close evidence it checks the macOS conditions: still locked, unlocking on, not Wake without Unlocking, the display on (with Wake on Proximity it wakes the display first, at most every 15 s). After Lock Screen Now the device must have gone away and come back; after a Win+L or idle lock, the same by default, or as `Settings.OtherLockUnlock` says (a screen woken by someone other than the app, or 30 s; PLAN decision 15). Nothing is woken for a lock that may not be undone yet.
3. It reads the password (`IPasswordStore`) and calls `IUnlockRequester.RequestUnlock`, up to 3 times 5 s apart while still locked; with no password it raises `PasswordMissing` once per lock. The result is `Sent`, `NotSent` or `PasswordRejected`; on the last it stops for this lock and raises `PasswordRejected` (the notifier asks for Set Password…).
4. A session unlock within 10 s of a request raises `Unlocked` (script `unlocked`); any other unlock while unlocking is on raises `Intruded` (script `intruded`).
5. In dry run nothing is asked: the first time an automatic lock's device returns, `UnlockRequested` reports what would have happened.

The sign-in plug-in (`BLEUnlockWin.CredentialProvider`) is the other end of `IUnlockRequester`. It takes part only in `CPUS_UNLOCK_WORKSTATION`, and only when the lock screen lists exactly one user:

1. Once advised, `BleUnlockCredentialProvider` opens the pipe `BLEUnlockWin.Unlock.<session>` (`UnlockPipeServer`): owned by SYSTEM, open to SYSTEM and the locked user only, first instance only (a pipe someone else created first makes it give up), and that one instance is kept and reused for every connection so the name is never free. Each caller is identified (`RunAsClient`) and must be the locked user.
2. The app's `PipeUnlockRequester` connects at identification level, checks that the pipe's owner is SYSTEM (so no other program of the user can collect the password), and sends the `UnlockProtocol` message; the reply is one byte.
3. An accepted request is held for 15 s (a timer wipes it if LogonUI never takes it); the provider tells LogonUI the credentials changed and offers one credential with automatic sign-in.
4. `BleUnlockCredential.GetSerialization` packs a `KERB_INTERACTIVE_UNLOCK_LOGON` (`KerbUnlockLogon`) for the Negotiate package (`LsaAuthentication`); the password is used once and wiped. A failed sign-in removes the credential again, and the provider replies `PasswordRejected` to every later request during that lock.

Installing (PLAN §6 decision 13): **Install Unlock Support…** restarts the app elevated with `--install-unlock-support`; `UnlockSupportInstaller` writes the native DLL (embedded in the release exe, `BundledUnlockSupport`, or in a Debug build the `native\` folder; the switch takes no path) to `C:\Program Files\BLEUnlockWin\` and registers it under HKLM (COM class and credential provider). It refuses the plug-in's .NET build, which must never reach the lock screen. `--uninstall-unlock-support` undoes it.

### Settings changes

A tray menu action calls `ISettingsService.Change(s => ...)`: the copy is validated, replaces the settings, `SettingsChanged` is raised and the file is saved. `SettingsBinding` reconfigures the engine (and through it the monitor) and re-registers paired devices. Monitoring changes go through `DeviceViewModel.SetMonitoring`, which updates `BleService` and the saved set.

### Sleep and Bluetooth off

`ProximityAutomationHost` suspends the engine while the system sleeps or Bluetooth is unavailable: pending locks are cancelled, old readings are discarded, and nothing locks until a device has been seen close again. `BleService` retries scanning every 5 seconds.

---

## Persistence

- **File:** `%APPDATA%\BLEUnlockWin\settings.json`, the whole `Settings` object as JSON (`System.Text.Json`).
- **Robustness:** missing properties keep their defaults; an unreadable file gives the defaults; invalid values fall back to the defaults, keeping the monitored and paired devices.
- **Secrets:** a paired device's Identity Resolving Key (in the settings) and the unlock password (`password.bin`, beside the settings) are stored encrypted with DPAPI for the current user (`DpapiSecretProtector`).

| Setting | Default | Setting | Default |
|---|---|---|---|
| `UnlockRssiThreshold` | −60 dBm | `LockEnabled` / `UnlockEnabled` | on |
| `LockRssiThreshold` | −80 dBm | `MinimumRssi` | −70 dBm (null: none) |
| `DelayToLock` | 5000 ms | `TurnOffScreenOnLock` | off |
| `SignalTimeout` | 60000 ms | `UseScreensaverToLock` | off |
| `LockOnSignalLoss` | on | `PauseMediaWhileLocked` | off |
| `PreventLockWhileActive` | off | `NotifyOnLock` | on |
| `UnlockDeviceLogic` | any close | `AutoCheckUpdates` | on (checks are off in this build while the repository is private) |
| `LockDeviceLogic` | all away | `MonitoringUuids`, `PairedDevices` | empty |
| `UnlockStrategy` | lock the PC | `LastUpdateCheck`, `PendingUpdate` | none |
| `WakeOnProximity` | off | `WakeWithoutUnlocking` | off |

---

## Mapping from the macOS source

The port keeps the macOS algorithms, rule names and tests; the class layout follows SOLID instead of the Mac's two large files. Windows code points back to the Swift it ports in its comments.

| macOS (Swift) | Windows (C#) | Notes |
|---|---|---|
| `ProximityEvidence.swift`: `ProximityEvidence`, `AutomaticLockSafety`, `ProximityLockReason` | `Model/Proximity/ProximityEvidence.cs` | Same names and rules |
| `Tests/main.swift` | `ProximityEvidenceTests.cs` | Same scenarios, order and messages |
| `BLE.swift`: `BLE` (scanning, device list, monitored set) | `BleService` (`IBleService`) | Advertisements come through `IAdvertisementSource`: `WinRtAdvertisementSource`, or `SimulatedAdvertisementSource` with `--simulate` |
| `BLE.swift`: `MonitoredDeviceState`, `updatePresence`, `UnlockDeviceLogic`/`LockDeviceLogic` | `ProximityMonitor` | Timers became deadlines checked by `Tick()` |
| `BLE.swift`: `Device`, `looksLikeTemporaryBroadcastName`, iBeacon names | `Model/Device.cs`, `DeviceNaming` | |
| CoreBluetooth's peripheral identifier | `DeviceIdentity`, `PairedDeviceResolver`, `ResolvablePrivateAddress` | Windows doesn't resolve rotating addresses for apps (PLAN §4 Risk 4) |
| `AppDelegate`: `updatePresence`, `evaluateAutomaticLock` | `ProximityAutomationEngine` | |
| `AppDelegate.lockOrSaveScreen` | `LockScreen.Perform` | |
| `AppDelegate.lockNow` | `ManualLock` | |
| `AppDelegate.constructMenu` and the menu actions | `TrayMenuViewModel` | Shown by `TrayIcon`; `TrayMenuReconciler` updates the open menu |
| `AppDelegate`: preferences (`UserDefaults`) read at launch and in each action | `SettingsService` (`ISettingsService`), `SettingsBinding` | |
| `AppDelegate.notifyUser`, `bluetoothPowerWarn` | `LockNotifier` | `WindowsToastNotifier` |
| `AppDelegate.pauseNowPlaying`, `playNowPlaying` | `MediaPauser` | `SmtcMediaSessions` |
| `AppDelegate.runScript` | `EventScript` | |
| `AppDelegate`: `NSWorkspace` sleep/wake observers | `ISystemPowerEvents` → `ProximityAutomationHost` | Suspends and resumes monitoring |
| `AppDelegate`: `com.apple.screenIsUnlocked` | `ISessionEvents` (`WindowsSessionEvents`) | |
| `AppDelegate.setLaunchAtLogin` | `ILaunchAtLogin` (`RegistryLaunchAtLogin`) | |
| `AppDelegate.updatePresence` (unlock part), `tryUnlockScreen`, `onDisplayWake`, `onUnlock`, `lockNow` (`manualLock`) | `ProximityUnlocker` | Phase 11; the typing of the password becomes `IUnlockRequester` (`PipeUnlockRequester` → the sign-in plug-in) |
| `AppDelegate.askPassword`, Keychain item | `SetPasswordViewModel`, `SetPasswordWindow`, `PasswordStore` (DPAPI) | Phase 11 |
| `AppDelegate` displayDidSleep / displayDidWake | `WindowsDisplayEvents` (`GUID_CONSOLE_DISPLAY_STATE`) | Phase 11 |
| `PresenceWakePolicy.swift` | Not ported yet | Its wake throttling is `ProximityUnlocker.MinimumWakeInterval` |
| `LEDeviceInfo.swift`, `appleDeviceNames.swift` | Not ported yet | Richer device names |
| `checkUpdate.swift`; `AppDelegate.checkForUpdates`, `runAutomaticUpdateCheck` | `UpdateChecker`, `AutomaticUpdateChecks`, `GitHubReleaseSource` | Off while the repository is private (PLAN §6 decision 11) |
| `t("key")` and `*.lproj/Localizable.strings` | `IStrings.T("key")`, `Localization/Strings*.resx` | Same keys; the Mac's translations imported where the English matches |
| `AboutBox.swift` | `AboutViewModel`, `AboutWindow` | Adds the MIT licence notice; links to the macOS originals |
| `icons/*.svg`, `icons/mkicons`, `StatusBarConnected`/`Disconnected` | `AppIcons`, `TrayIconStyle`, `tools/MakeAppIcon.cs` | Same paths, drawn at any size; filled padlock while the device is close |

---

## Testing

All new code is written test-first. Per layer:

- **Pure logic** (`Model/Bluetooth`, `Model/Proximity`): the real classes, with time passed in as `Func<TimeSpan>` so tests never wait. The Mac's own test scenarios are ported as they are.
- **Services and view models:** real `BleService` (simulated, or driven by `FakeAdvertisementSource`), real `SettingsService` on a temporary file with `XorProtector`, and Moq for the Windows-facing interfaces: `Mock.Of` for stubs (idle time, a workstation), `Verify` and `Invocations` for calls (tray host, process launcher), `Raise` for events (sleep, session unlock).
- **Hand-written fakes** only where a test drives or inspects state: `TestDoubles.cs` (`FakeAdvertisementSource`, `RecordingWorkstation`, `XorProtector`), plus a few single-use ones (`FakeMedia`, `RecordingToasts`, the engine tests' workstation).
- **Platform classes:** tested where Windows can be used safely (registry under a per-test key, idle time, session events, toast XML); locking the PC, turning the display off and real Bluetooth are checked by hand.
- **Sign-in plug-in:** the protocol and packing as plain code; the pipe server, the requester's owner check and the provider's whole unlock flow over real pipes in-process; install and uninstall under a test registry key; the provider through a COM round trip in .NET (DllGetClassObject → IClassFactory → ICredentialProvider); and the same checks against the published native DLL, loaded with `NativeLibrary` as the lock screen would (skipped until it has been published).

```bash
dotnet test src\BLEUnlockWin.Tests\BLEUnlockWin.Tests.csproj --verbosity minimal
```

See [`TESTING_INSTRUCTIONS.md`](./TESTING_INSTRUCTIONS.md) for coverage. If Smart App Control blocks the freshly built test runner, run `dotnet exec` on `BLEUnlockWin.Tests.dll`.

---

## Related documentation

| Document | Focus |
|----------|-------|
| [`PLAN.md`](./PLAN.md) | Phases, parity matrix, risks and decisions |
| [`FEATURE_COMPARISON.md`](./FEATURE_COMPARISON.md) | What works today compared with the Mac app |
| [`TESTING_INSTRUCTIONS.md`](./TESTING_INSTRUCTIONS.md) | Test and coverage commands |
| [`LOCALIZATION.md`](./LOCALIZATION.md) | Languages and translating |
| [`API-DESIGN.md`](./API-DESIGN.md) | Earlier API mapping notes |

---

Last updated: 2026-12-12
