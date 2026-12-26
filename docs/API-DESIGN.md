# API Design Document - macOS BLEUnlock to Windows Port

This document maps the macOS BLEUnlock app's data and APIs to their Windows .NET equivalents: the device and settings models, the main interfaces, and the view models. Signatures are abbreviated; the source's XML comments are the full reference. For how the pieces fit together, see [`ARCHITECTURE.md`](./ARCHITECTURE.md).

---

## Device Model

### Properties (macOS → Windows)

| macOS `Device` | Windows `Device` (`BLEUnlock/Lib/Device.cs`) | Notes |
|----------------|--------------------------------------|-------|
| `uuid` (CoreBluetooth's peripheral ID) | `Uuid` (`Guid`) | Derived, not assigned: `DeviceIdentity.IdFor(address)` (SHA-256 of the address); a paired device's comes from its identity address; a device followed by name uses `DeviceIdentity.IdForName(name)` |
| `macAddr` | `Address` | `AA:BB:CC:DD:EE:FF`, or empty when unknown |
| `blName`, `advertisedLocalName` | `Name` | The advertised name (temporary-looking names ignored, `DeviceNaming`), the paired or followed name, or an iBeacon label |
| `manufacture`, `model` | `Description`, `Model` | `Description` comes from the advertisement, without connecting (`DeviceDescriptions`); `Model` is the model number read when a device is followed by name ("iPhone19,3"), shown via `AppleModelNames` |
| `rssi` | `Rssi` | dBm, as last heard; the menu reads a fresh list each time it opens |
| `isVisible` | — | `IBleService.GetNearbyDevices()` returns only devices heard in the last 30 s |
| `peripheral`, `scanTimer` | — | No connection is kept: RSSI comes from advertisements (PLAN §4 Risk 3) |
| — | `IsMonitored` | Filled in from the monitored set by `GetNearbyDevices()` |
| — | `HasStableAddress` | False for rotating addresses that aren't recognised: listed in grey with "· changing address" |

`Device` is equal by `Uuid`.

### Device identification

How a device keeps one ID while its address changes (PLAN §4 Risk 4):

1. **Fixed addresses** (public or static random): the ID comes from the address.
2. **Paired devices with a known key:** `PairedDeviceResolver` recognises their resolvable private addresses with the Identity Resolving Key (`ResolvablePrivateAddress`, AES-128), so every address maps to the identity address's ID. Windows gives no key for a phone paired through Add device, so this is used only when a key is available.
3. **Followed by name** (PLAN §4 Risk 4 step 4): `NameFollower` reads the name a device gives over a brief LE connection (`IDeviceNameReader`, `WinRtDeviceNameReader`). While a followed device hasn't been heard for 20 s, it reads nearby rotating addresses with the same maker and a strong enough signal until one gives the followed name.

---

## Settings Model

### Properties (macOS → Windows)

Saved as JSON in `%APPDATA%\BLEUnlockWin\settings.json`. Durations are in milliseconds.

| macOS key | Windows `Settings` property | Type, default | Notes |
|-----------|-----------------------------|---------------|-------|
| `unlockRSSI` | `UnlockRssiThreshold`, `UnlockEnabled` | int −60, bool true | macOS stores "Disabled" as a threshold value; Windows has a separate flag |
| `lockRSSI` | `LockRssiThreshold`, `LockEnabled` | int −80, bool true | Must not be stronger than the unlock threshold |
| `lockDelay` | `DelayToLock` | int 5000 | |
| `timeout` | `SignalTimeout` | int 60000 | No-Signal Timeout |
| `lockOnSignalLoss` | `LockOnSignalLoss` | bool true | Off is "Do Not Lock" |
| `preventLockWhileActive` | `PreventLockWhileActive` | bool false | |
| `unlockDeviceLogic` (`multiDeviceLogic` before it) | `UnlockDeviceLogic` | `AnyClose` | `AnyClose`, `AllClose` |
| `lockDeviceLogic` | `LockDeviceLogic` | `AllAway` | `AllAway`, `AnyAway` |
| `wakeOnProximity` | `WakeOnProximity` | bool false | |
| `wakeWithoutUnlocking` | `WakeWithoutUnlocking` | bool false | Pairs with Windows Hello face sign-in |
| `thresholdRSSI` | `MinimumRssi` | int? −70 | null lists every device |
| `sleepDisplay` | `TurnOffScreenOnLock` | bool false | |
| `screensaver` | `UseScreensaverToLock` | bool false | |
| `pauseItunes` | `PauseMediaWhileLocked` | bool false | Through Windows' media sessions (SMTC) |
| `devices` (`device` before it) | `MonitoringUuids` | `HashSet<Guid>` | |
| `launchAtLogin` | — | | The registry Run key, through `ILaunchAtLogin` |
| `passiveMode` | — | | Windows always scans (PLAN §4 Risk 3) |
| `triggerWatchUnlock` | — | | No Apple Watch unlock on Windows |
| — | `UnlockStrategy` | `LockWorkstation` | Or `BlankScreen` (PLAN §4 Risk 1) |
| — | `OtherLockUnlock` | `AwayAndBack` | When a Win+L or idle lock is undone (PLAN §6 decisions 10, 15) |
| — | `NotifyOnLock` | bool true | The macOS app always notifies |
| — | `AutoCheckUpdates`, `LastUpdateCheck`, `PendingUpdate` | true, null, null | Update checks (off while the repository is private) |
| — | `PairedDevices` | `List<PairedDevice>` | Identity address, name and DPAPI-encrypted key |
| — | `FollowedDevices` | `List<FollowedDevice>` | Name, company ID and model of devices followed by name |

`Settings.Validate()` throws `ArgumentOutOfRangeException` for out-of-range values; `Settings.Clone()` makes an independent copy. The unlock password is not in the settings: `IPasswordStore` keeps it in its own DPAPI-encrypted file (macOS: the keychain).

---

## Interfaces

A source that by design reports to one listener offers `IDisposable Listen(...)` instead of events (backed by `SingleListener<T>`): the callbacks take the value directly, a second listener is refused with `InvalidOperationException`, and disposing the handle stops the callbacks. The one event left is `IBleService.BluetoothAvailabilityChanged`, which two parts of the decision side watch (the host and the notifier).

### IAutomationReaction and AutomationReactions

The parts that react to automation and unlocking (`AutomationViewModel`, `LockNotifier`, `MediaPauser`, `EventScript`, `AutomaticUpdateChecks`) implement `IAutomationReaction`, overriding only what they care about; every method does nothing by default:

```csharp
public interface IAutomationReaction
{
    void AutomaticallyLocked(AutomaticLock locked) { }
    void UserReturned(PresenceUpdate update) { }
    void ManuallyLocked(LockOutcome outcome) { }           // Lock Screen Now
    void SessionLocked(LockKind kind) { }                  // Windows locked the session, for whatever reason
    void SessionUnlocked() { }                             // by anyone, after Unlocked or Intruded
    void UnlockRequested(UnlockRequest request) { }
    void Unlocked(UnlockRequest request) { }      // script "unlocked"
    void Intruded() { }                                    // script "intruded"
    void PasswordMissing() { }
    void PasswordRejected() { }
}
```

`AutomationReactions(IEnumerable<IAutomationReaction> parts, Action<Exception>? failed = null)` is itself an `IAutomationReaction`: it tells each part in the given order (`Parts`), and a part that throws is passed to `failed` (the debug log by default) while the others still hear the news. The engine and the unlocker report to it once they have acted; `AutomationReactions.None` is for an engine or unlocker that nothing reacts to.

### IBleService (Bluetooth)

Bluetooth as the rest of the app sees it (the macOS `BLE` class). `BleService` is the only implementation and is registered as a singleton under both `BleService` and `IBleService`.

```csharp
// What devices are called: all that EventScript and AutomationViewModel need.
public interface IDeviceDirectory
{
    string? GetDeviceName(Guid id);
    string? GetDeviceAddress(Guid id);
}

// Whether Bluetooth works: all that LockNotifier needs.
public interface IBluetoothStatus
{
    bool IsBluetoothAvailable { get; }
    string LastBluetoothError { get; }        // empty while it works
    event EventHandler? BluetoothAvailabilityChanged;
}

public interface IBleService : IDeviceDirectory, IBluetoothStatus
{
    // every reading (Guid Device, int Rssi), and each change of the monitored set, to the one listener (the host)
    IDisposable Listen(Action<RssiSample> sampleReceived, Action monitoredDevicesChanged);

    void StartWatching();                     // continuous scanning, started at launch
    void Tick();                              // once a second: retries scanning after a failure
    List<Device> GetNearbyDevices();          // heard in the last 30 s, strongest first, without waiting

    void SetMonitoredDevices(IEnumerable<Guid> devices);  // from the settings, by SettingsBinding only
    HashSet<Guid> GetMonitoredUuids();        // a copy

    void SetPairedDevices(IEnumerable<PairedIdentity> devices);
    void SetFollowedDevices(IEnumerable<FollowedIdentity> devices);
    Task<IdentifiedName?> ReadDeviceNameAsync(Guid id);   // name, company ID and model over a brief connection
}

public sealed class BleService : IBleService, IDisposable
{
    // The source: real Bluetooth, or SimulatedAdvertisementSource (--simulate and most tests).
    public BleService(IAdvertisementSource source, Func<TimeSpan>? clock = null,
        IDeviceNameReader? nameReader = null);

    bool IsSimulated { get; }
    bool IsMonitoring(Guid deviceId);
    void StopScanning();                      // never clears the monitored set
    Guid CreateDeviceGuid(string address);    // DeviceIdentity.IdFor
    bool IsPaired(Guid id);
}
```

The settings (`MonitoringUuids`) are the single source of truth for "is this device monitored"; `SettingsBinding` hands the set to `BleService`, at startup and after each change. To monitor a device, change the settings.

### IAdvertisementSource (scanning)

```csharp
public readonly record struct BleAdvertisement(ulong Address, string LocalName, int Rssi,
    IReadOnlyList<Guid>? ServiceUuids = null, IReadOnlyDictionary<ushort, byte[]>? ManufacturerData = null,
    BleAddressType AddressType = BleAddressType.Unspecified);

public interface IAdvertisementSource
{
    // to the one listener (BleService), on the UI thread: each advertisement, and why scanning stopped on its own
    // (radio off, access denied)
    IDisposable Listen(Action<BleAdvertisement> received, Action<string> failed);
    void Start();                                     // throws if Bluetooth can't be used
    void Stop();
    void Tick() { }                                   // only the simulated source uses it
    bool IsSimulated => false;
}
```

Implementations: `WinRtAdvertisementSource` (`BluetoothLEAdvertisementWatcher`, active scanning) and `SimulatedAdvertisementSource`.

### IDeviceNameReader (following by name)

```csharp
public interface IDeviceNameReader
{
    // The GATT Device Name (0x2A00) and, if asked, the Model Number String (0x2A24); null if unreadable.
    Task<DeviceNameRead?> ReadNameAsync(ulong address, bool includeModel, CancellationToken token);
}
```

`WinRtDeviceNameReader` connects with `BluetoothLEDevice.FromBluetoothAddressAsync` and releases the connection after the read.

### ISettingsService (settings)

```csharp
public interface ISettingsService
{
    Settings Settings { get; }                          // treat as read-only
    IDisposable Listen(Action settingsChanged);         // the one listener: SettingsBinding
    void Change(Action<Settings> change);               // the one way to change them: edit a copy, validate, replace, report, save

    IReadOnlyList<PairedIdentity> GetPairedIdentities();          // keys decrypted
    IReadOnlyList<FollowedIdentity> GetFollowedIdentities();
}
```

For example, `Change(s => s.MonitoringUuids.Add(id))`, or `Change(s => s.Follow(name, companyId, model))` and `Change(s => s.Unfollow(name))` for a device followed by name.

`SettingsService(string filePath, ISecretProtector protector)` is the implementation. It also has `AddPairedDevice(identityAddress, name, irk)`, which encrypts the key, and `RemovePairedDevice(identityAddress)`; both go through `Change`. A missing, unreadable or corrupt file gives the defaults; in a hand-edited file, each value that `Validate()` refuses gets its default (`Settings.ResetInvalidValues`) and the others are kept, so unlocking that was turned off stays off. Saving errors are `IOException` or `UnauthorizedAccessException`.

### IWorkstation and the proximity engine

```csharp
public interface IWorkstation
{
    bool IsLocked { get; }
    bool Lock();                 // LockWorkStation(); false if Windows refused
    bool StartScreensaver();     // false if no screensaver is set
    void TurnOffDisplay();
    void WakeDisplay();
    bool IsSimulated => false;   // the dry run
}
```

`WindowsWorkstation` acts for real; `DryRunWorkstation(Func<bool> isScreensaverSet)` (the default until `--live`) only reports, and like the real one starts no screensaver when none is set in Windows (`WindowsWorkstation.IsScreensaverSet`). Nothing is sent to the phone: it is only a source of RSSI readings (PLAN §4 Risk 1).

| Type | Role (macOS equivalent) |
|------|-------------------------|
| `ProximityMonitor` | Presence per monitored device from RSSI samples, combined with the any/all rules; reports each update to its one listener, the engine (`BLE.swift` monitoring timers) |
| `ProximityAutomationEngine` | Decides to lock; then passes each update, and each lock as it happens, to its one listener, the unlocker (`Listen`); then reports locks and returns to the reactions (`IAutomationReaction`) |
| `ProximityUnlocker` | Unlocks through the sign-in plug-in (`IUnlockRequester`); listens to the engine, Lock Screen Now and the session; then reports `UnlockRequested`, `Unlocked`, `Intruded`, `PasswordMissing`, `PasswordRejected`, `ManuallyLocked`, `SessionLocked` and `SessionUnlocked` to the reactions |
| `AutomationReactions` | Tells the parts that react, in a written order, each failure isolated (see Interfaces) |
| `ProximityAutomationHost` | Feeds Bluetooth samples, sleep/wake and Bluetooth availability into the engine |
| `LockScreen`, `ManualLock` | How the PC is locked (screensaver, or lock then screen off; also locked when no screensaver is set); Lock Screen Now |
| `LockOutcome` | What locking came to: `SessionLocked`, `ScreensaverStarted` (Windows may lock the session with it, or not), `DisplayOff`, or `None` when Windows refused. `AutomaticLock.Outcome` and `ManuallyLocked` carry it; a lock with `None` is not reported, and the engine tries again each second |

### Notifications

```csharp
public interface IToastNotifier
{
    void Show(string tag, string title, string text);   // replaces any notification with the same tag
    void Remove(string tag);
}
```

`WindowsToastNotifier` shows Windows toasts and falls back to a tray balloon. `LockNotifier` uses it after automatic locks and for the Bluetooth warning; `DeviceViewModel` uses it for the result of following a device by name.

### IStrings (localization)

```csharp
public interface IStrings
{
    CultureInfo Culture { get; }
    string this[TextKey key] { get; }                    // the key's name if there is no text
    string Format(TextKey key, params object?[] args);   // {0}, {1}… filled in, numbers in Culture
}

public readonly record struct TextKey(string Name);      // Name: the key in Strings.resx, e.g. "lock_now"
public static class Text { public static readonly TextKey LockNow = new("lock_now"); /* … one per key */ }
```

`ResourceStrings` reads `BLEUnlock/Lib/Localization/Strings*.resx` for the Windows display language (macOS: `t("key")` and `Localizable.strings`). Code asks with a typed key, `_strings[Text.LockNow]` or `_strings.Format(Text.UpdateAvailableMessage, version)`, so a misspelt key doesn't compile. See [`LOCALIZATION.md`](../src/BLEUnlock/Docs/LOCALIZATION.md).

---

## View Models

The app's only UI is the tray menu and two small windows (About, Set Password). View models don't reference WPF or WinForms types.

### TrayMenuViewModel

The tray menu (macOS `AppDelegate`'s status menu). `TrayIcon` rebuilds the WinForms menu from `BuildMenu()` each time it opens and refreshes it every second while open.

| Member | Behavior |
|--------|----------|
| `BuildMenu()` | The whole menu as `TrayMenuItem`s: status, Devices, lock and unlock settings, Minimum RSSI, app items, Quit |
| `Status` | A `TrayStatus`: `Line` (the status line), `ToolTip` (at most 127 characters) and `IconState` (present, away, paused…) |
| `ShowDeviceDetails` | Shift held: device entries show their address and ID |
| `CheckForUpdatesAsync()` | Check for Updates… |

`ITrayHost` holds what only the app shell can do: `LockScreenNow`, `ShowAbout`, `Quit`, `OpenBluetoothSettings`, `ShowSetPassword`, `InstallUnlockSupport`, `RemoveUnlockSupport`, `ShowUpdateResult`. `TrayMenuItem` has `Text`, `IsEnabled`, `IsChecked`, `IsSeparator`, `IsDimmed` (grey but selectable), `ToolTip`, `Children`, `Key` and `Invoke()`.

### DeviceViewModel

Constructor: `DeviceViewModel(IBleService bleService, IStrings strings, ISettingsService settingsService, IToastNotifier toasts)`. The tray menu's Devices list calls it.

| Member | Behavior |
|--------|----------|
| `SetMonitoring(id, monitor, out error)` | Starts or stops monitoring a device and saves it; false, with the reason in `error`, if it couldn't be saved (it still applies until the app closes). A device with a changing address is followed by name instead |
| `FollowByNameAsync(id)` | Reads the device's name and model over a brief connection; a name of its own is saved and monitored, a default name ("iPhone": not paired with this PC) or a failed read is reported as a notification |
| `StatusText` | The outcome of the latest start or name read, used for that notification; empty before either and after a device is stopped |
| `Following` | The name read the last `SetMonitoring` started (tests wait for it) |

### AutomationViewModel

What the automation did, for the tray menu: `IsDryRun`, `LastLockText` (the "Last lock" line), `LastActionText` and `LastActionIsLock` (the latest action, such as "Would unlock the PC", shown below "Last lock" unless it is the lock itself), and `Refresh()`. It is the first of the reactions (`IAutomationReaction`), so the status line is current before a notification appears.

### AboutViewModel and SetPasswordViewModel

- `AboutViewModel(IStrings, IUrlOpener, string version)`: the About window's text and `IRelayCommand`s that open the homepage, release notes, and the original and forked macOS projects.
- `SetPasswordViewModel(IPasswordStore, IStrings)`: `Save(password)` stores the Windows password for unlocking (returns false and sets `Error` if it can't); `ShouldAskAtLaunch(...)` decides whether to ask at startup.

---

## Platform API Mappings

| Purpose | macOS | Windows | Status |
|---------|-------|---------|--------|
| Scan for devices | `CBCentralManager.scanForPeripherals()` | `BluetoothLEAdvertisementWatcher` | ✅ |
| Signal strength | advertisements, or `readRSSI()` on a connection | advertisements only | ✅ (no RSSI on a connection, PLAN §4 Risk 3) |
| Device name and model | GATT 0x2A00, Device Information 0x180A | the same, through `BluetoothLEDevice` / `GattDeviceService` | ✅ for devices followed by name |
| Rotating addresses | CoreBluetooth resolves paired devices | IRK resolution when a key is known; following by name otherwise | 🟡 (PLAN §4 Risk 4) |
| Lock | `SACLockScreenImmediate` or screensaver | `LockWorkStation()`, `SC_SCREENSAVE` | ✅ (dry run by default) |
| Unlock | types the password into the lock screen | the sign-in plug-in (credential provider) over a named pipe | 🟡 built, VM test pending |
| Display off and on | `IODisplayWrangler` `IORequestIdle`, `IOPMAssertionDeclareUserActivity` | `SC_MONITORPOWER`, a one-pixel simulated mouse move | ✅ |
| Sleep, wake and session lock | `NSWorkspace` and distributed notifications | `SystemEvents.PowerModeChanged`, `SystemEvents.SessionSwitch` | ✅ |
| Notifications | `UNUserNotificationCenter` | Windows toasts (`WindowsToastNotifier`), tray balloon fallback | ✅ |
| Pause media | AppleScript to known media apps | `GlobalSystemMediaTransportControlsSessionManager` (SMTC) | ✅ |
| Launch at login | `SMAppService` | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` | ✅ |
| Secrets | keychain | DPAPI (`DpapiSecretProtector`) | ✅ |

---

## Current Limitations

- **Dry run by default:** locking and unlocking are reported, not performed, until `--live` (PLAN §6).
- **Following by name** depends on the phone being paired with the PC (an unpaired iPhone only says "iPhone") and hasn't yet been tested with a phone in the app.
- **Simulated Bluetooth** (`--simulate`, and `new BleService(new SimulatedAdvertisementSource())` in tests): after `StartWatching()`, `GetNearbyDevices()` returns "Simulated Phone" (`00:11:22:33:44:55`, −52 dBm), "Simulated Watch" (`AA:BB:CC:DD:EE:FF`, −67 dBm) and "Simulated Tag" (`12:34:56:78:9A:BC`, −81 dBm).

---

## Related Documentation

| Document | Focus |
|----------|-------|
| [`ARCHITECTURE.md`](./ARCHITECTURE.md) | Layer structure, data flow, platform interop details |
| [`TESTING_INSTRUCTIONS.md`](./TESTING_INSTRUCTIONS.md) | Testing setup and execution with coverage |
| [`FEATURE_COMPARISON.md`](./FEATURE_COMPARISON.md) | macOS vs. Windows feature parity |
| [`PLAN.md`](./PLAN.md) | Roadmap, risks and decisions |

---

**Last updated:** 2026-12-13
**Status:** Phases 1–9 done; Phase 10 (device identification) in progress; Phases 11 (unlocking, VM test next) and 12 (release) built, not finished
