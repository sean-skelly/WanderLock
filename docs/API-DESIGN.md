# API Design Document - macOS BLEUnlock to Windows Port

This document maps the macOS BLEUnlock app's data and APIs to their Windows .NET equivalents: the device and settings models, the main interfaces, and the view models. Signatures are abbreviated; the source's XML comments are the full reference. For how the pieces fit together, see [`ARCHITECTURE.md`](./ARCHITECTURE.md).

---

## Device Model

### Properties (macOS → Windows)

| macOS `Device` | Windows `Device` (`BLEUnlock/Lib/Device.cs`) | Notes |
|----------------|--------------------------------------|-------|
| `uuid` (CoreBluetooth's peripheral ID) | `Uuid` (`Guid`) | Derived, not assigned: `DeviceIdentity.IdFor(address)` (SHA-256 of the address); where the system hides the address (macOS) it is the system's own ID; a device followed by name uses `DeviceIdentity.IdForName(name)` |
| `macAddr` | `Address` | `AA:BB:CC:DD:EE:FF`, or empty when the system hides it |
| `blName`, `advertisedLocalName` | `Name` | The advertised name (temporary-looking names ignored, `DeviceNaming`), the paired or followed name, or an iBeacon label |
| `manufacture`, `model` | `Description`, `Model` | `Description` comes from the advertisement, without connecting (`DeviceDescriptions`); `Model` is the model number read when a device is followed by name ("iPhone19,3"), shown via `AppleModelNames` |
| `rssi` | `Rssi` | dBm, as last heard; the menu reads a fresh list each time it opens |
| `isVisible` | — | `IBleService.GetNearbyDevices()` returns only devices heard in the last 30 s |
| `peripheral`, `scanTimer` | — | No connection is kept: RSSI comes from advertisements (PLAN §4 Risk 3) |
| — | `IsMonitored` | Filled in from the monitored set by `GetNearbyDevices()` |
| — | `HasStableAddress` | False for rotating addresses that aren't recognised: listed in grey with "· changing address" |
| — | `IsExtraSignal` | True while only Find My or AirPlay was heard, from a random address without a name: not listed unless monitored |
| — | `CanIdentify`, `IsIdentified` | Whether asking the device would tell more than its signals do, and whether it was asked (`NearbyIdentifier`): its `Name` and `Model` are then what it gave |

`Device` is equal by `Uuid`.

### Device identification

How a device keeps one ID while its address changes (PLAN §4 Risk 4):

`BleSender` says who sent an advertisement, and everything after the advertisement source goes by its `Id`.

1. **Fixed addresses** (public or static random): the ID comes from the address (`BleSender.FromAddress`). A phone that Windows has a Bluetooth LE pairing with is heard under its fixed address, so it belongs here (seen 2026-12-28).
2. **An ID from the system**, where it hides the address (macOS): `BleSender.FromSystemId`. The menu then tells nameless devices apart by the start of the ID. Not used on Windows.
3. **Followed by name** (PLAN §4 Risk 4 step 4), for a phone without an LE pairing: `NameFollower` reads the name a device gives over a brief LE connection (`IDeviceNameReader`, `WinRtDeviceNameReader`). While a followed device hasn't been heard for 20 s, it reads nearby rotating addresses with the same maker and a strong enough signal until one gives the followed name.

---

## Settings Model

### Properties (macOS → Windows)

Saved as JSON in `%APPDATA%\BLEUnlockWin\settings.json`. Durations are in milliseconds.

| macOS key | Windows `Settings` property | Type, default | Notes |
|-----------|-----------------------------|---------------|-------|
| `unlockRSSI` | `BackRssiThreshold`, `UnlockWhenBack` | int −60, bool true | macOS stores "Disabled" as a threshold value; Windows has a separate flag |
| `lockRSSI` | `AwayRssiThreshold`, `LockWhenAway` | int −80, bool true | Must not be stronger than `BackRssiThreshold` |
| `lockDelay` | `AwayAfter` | int 5000 | |
| `timeout` | `SignalTimeout` | int 60000 | No-Signal Timeout |
| `lockOnSignalLoss` | `LockOnSignalLoss` | bool true | Off is "Do Not Lock" |
| `preventLockWhileActive` | `PreventLockWhileInUse` | bool true | Off by default on the Mac |
| `unlockDeviceLogic` (`multiDeviceLogic` before it) | `BackDeviceRule` | `AnyClose` | `AnyClose`, `AllClose` |
| `lockDeviceLogic` | `AwayDeviceRule` | `AllAway` | `AllAway`, `AnyAway` |
| `wakeOnProximity` | `WakeDisplayWhenBack` | bool true | Menu: Wake the Display. Off by default on the Mac |
| `wakeWithoutUnlocking` | — | | `UnlockWhenBack` off with `WakeDisplayWhenBack` on; pairs with Windows Hello face sign-in |
| `thresholdRSSI` | `MinimumRssi` | int? −70 | null lists every device |
| `sleepDisplay` | `TurnOffDisplayWhenAway` | bool false | Works without `LockWhenAway` too: then only the display goes off |
| `screensaver` | — | | Left out (PLAN §6 decision 17) |
| `pauseItunes` | `PauseMediaWhileLocked` | bool false | Through Windows' media sessions (SMTC) |
| `devices` (`device` before it) | `MonitoredDevices` | `HashSet<Guid>` | |
| `launchAtLogin` | — | | The registry Run key, through `ILaunchAtLogin` |
| `passiveMode` | — | | Windows always scans (PLAN §4 Risk 3) |
| `triggerWatchUnlock` | — | | No Apple Watch unlock on Windows |
| — | `OtherLockUnlock` | `AwayAndBack` | When a lock the app didn't make is undone: `AwayAndBack`, `ScreenWake`, `Never` (PLAN §6 decision 15) |
| — | `UnlockWithDevicesFollowedByName` | bool false | Off, a device followed by name only locks (PLAN §6 decision 16) |
| — | `NotifyOnLock` | bool true | The macOS app always notifies |
| — | `LogDetail` | `Normal` | `Off`, `Normal`, `Detailed` |
| — | `AutoCheckUpdates`, `LastUpdateCheck`, `PendingUpdate` | true, null, null | Update checks (off while the repository is private) |
| — | `FollowedDevices` | `List<FollowedDevice>` | Name, company ID and model of devices followed by name |

`Settings.Validate()` throws `ArgumentOutOfRangeException` for out-of-range values; `Settings.Clone()` makes an independent copy. The unlock password is not in the settings: `IPasswordStore` keeps it (on Windows with the sign-in plug-in, on macOS in the keychain). It has `HasPassword`, `Save` and `Clear`, and no way to read the password: only what signs in, behind `IUnlockRequester.RequestUnlock()`, gets at it.

---

## Interfaces

A source that by design reports to one listener offers `IDisposable Listen(...)` instead of events (backed by `SingleListener<T>`): the callbacks take the value directly, a second listener is refused with `InvalidOperationException`, and disposing the handle stops the callbacks. The one event left is `IBleService.BluetoothAvailabilityChanged`, which two parts of the decision side watch (the host and the notifier).

### IAutomationReaction and AutomationReactions

The parts that react to automation and unlocking (`AutomationLog`, `AutomationViewModel`, `LockNotifier`, `MediaPauser`, `EventScript`, `AutomaticUpdateChecks`) implement `IAutomationReaction`, overriding only what they care about; every method does nothing by default:

```csharp
public interface IAutomationReaction
{
    void AutomaticallyLocked(AwayAction locked) { }
    void LockDelayed(DelayedAwayAction delayed) { }        // due, but the PC is in use or Windows refused; once, with why it is due
    void UserReturned(PresenceUpdate update, bool wokeDisplay) { }
    void SessionLocked(bool byApp) { }                     // Windows locked the session, for whatever reason
    void UnlockHeldBack(UnlockObstacle why) { }            // a device is close, but the PC stays locked; once per lock for each reason
    void LockedDisplayWoken() { }                          // the app woke the locked PC's display
    void SessionUnlocked() { }                             // by anyone, after Unlocked or Intruded
    void UnlockRequested(UnlockRequest request) { }
    void UnlockNotSent(UnlockRequestResult why) { }        // the plug-in didn't take it; once per lock for each reason
    void Unlocked(UnlockRequest request) { }               // script "unlocked"
    void Intruded() { }                                    // script "intruded"
    void PasswordMissing() { }
    void PasswordRejected() { }
}
```

`AutomationReactions(IEnumerable<IAutomationReaction> parts, Action<Exception> failed)` is itself an `IAutomationReaction`: it tells each part in the given order (`Parts`), and a part that throws is passed to `failed` (the app's log) while the others still hear the news. The engine and the unlocker report to it once they have acted; `AutomationReactions.None` is for an engine or unlocker that nothing reacts to.

### ILog

```csharp
public interface ILog
{
    void Write(LogDetail detail, string message);          // Normal or Detailed; never throws, any thread
}
```

Use the extension methods `Info`, `Detail`, `Problem` and `UnexpectedError`. They take interpolated strings and write numbers the same way in every language. Log text is English and never names a device: `DeviceNumbers.Of(id)` gives "device 1".

### IBleService (Bluetooth)

Bluetooth as the rest of the app sees it (the macOS `BLE` class). `BleService` is the only implementation and is registered as a singleton under both `BleService` and `IBleService`.

```csharp
// What devices are called: all that EventScript and AutomationViewModel need.
public interface IDeviceDirectory
{
    string? GetDeviceName(Guid id);           // else its address; null if it has neither
    string? GetDeviceAddress(Guid id);        // null if never heard, or hidden by the system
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

    void SetFollowedDevices(IEnumerable<FollowedIdentity> devices);
    Task<IdentifiedName?> ReadDeviceNameAsync(Guid id, CancellationToken token = default);   // name, company ID and model over a brief connection
}

public sealed class BleService : IBleService, IDisposable
{
    // The source: real Bluetooth, or SimulatedAdvertisementSource (--simulate and most tests).
    public BleService(IAdvertisementSource source, ILog log, Func<TimeSpan>? clock = null,
        IDeviceNameReader? nameReader = null, IPairedDeviceNames? pairedNames = null);

    bool IsSimulated { get; }
    bool IsMonitoring(Guid deviceId);
    void StopScanning();                      // never clears the monitored set
    static Guid CreateDeviceGuid(string address);   // DeviceIdentity.IdFor
}
```

The settings (`MonitoredDevices`) are the single source of truth for "is this device monitored"; `SettingsBinding` hands the set to `BleService`, at startup and after each change. To monitor a device, change the settings.

### IAdvertisementSource (scanning)

```csharp
public readonly record struct BleAdvertisement(BleSender Sender, string LocalName, int Rssi,
    IReadOnlyList<Guid>? ServiceUuids = null, IReadOnlyDictionary<ushort, byte[]>? ManufacturerData = null,
    bool IsConnectable = true);

public readonly record struct BleSender
{
    static BleSender FromAddress(ulong address, BleAddressType type);   // Windows: the ID is DeviceIdentity.IdFor(address)
    static BleSender FromSystemId(Guid id);                             // macOS: the ID CoreBluetooth gives
    Guid Id { get; }
    string Address { get; }                   // empty where the system hides it
    BleAddressType AddressType { get; }
    bool IsRotating { get; }                  // a random address that changes; false too where the system doesn't say
    bool IsResolvable { get; }                // the rotating kind phones use: only those are asked their name to follow a device
}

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
    Task<DeviceNameRead?> ReadNameAsync(BleSender device, bool includeModel, CancellationToken token);
}
```

`WinRtDeviceNameReader` connects with `BluetoothLEDevice.FromBluetoothAddressAsync` and releases the connection after the read.

### IPairedDeviceNames (the names Windows keeps)

```csharp
public interface IPairedDeviceNames
{
    IReadOnlyDictionary<Guid, string> Names { get; }    // by device ID; a snapshot
}
```

`WindowsPairedDeviceNames` keeps it current with a `DeviceWatcher` over the paired LE devices, without connecting. `BleService` uses it for a device with a fixed address that advertises no real name, and for a paired device not heard yet.

### ISettingsService (settings)

```csharp
public interface ISettingsService
{
    Settings Settings { get; }                          // treat as read-only
    IDisposable Listen(Action settingsChanged);         // the one listener: SettingsBinding
    void Change(Action<Settings> change);               // the one way to change them: edit a copy, validate, replace, report, save

    IReadOnlyList<FollowedIdentity> GetFollowedIdentities();
}
```

For example, `Change(s => s.MonitoredDevices.Add(id))`, or `Change(s => s.Follow(name, companyId, model))` and `Change(s => s.Unfollow(name))` for a device followed by name.

`SettingsService(string filePath, ILog log)` is the implementation; it logs each change, never a secret. A missing, unreadable or corrupt file gives the defaults; in a hand-edited file, each value that `Validate()` refuses gets its default (`Settings.ResetInvalidValues`) and the others are kept, so unlocking that was turned off stays off. Damaged entries among the devices are left out and logged. Options that earlier versions saved under another name, or that are gone, are read by `RetiredSettings` and turned into today's; the paired-device keys that earlier versions could save are dropped. Saving errors are `IOException` or `UnauthorizedAccessException`.

### IWorkstation and the proximity engine

```csharp
public interface IWorkstation
{
    bool IsLocked { get; }
    bool Lock();                 // LockWorkStation(); false if Windows refused
    void TurnOffDisplay();
    void WakeDisplay();
    bool IsSimulated => false;   // the dry run
}
```

`WindowsWorkstation` acts for real; `DryRunWorkstation` (`--dry-run` and `--simulate`) only reports. Nothing is sent to the phone: it is only a source of RSSI readings (PLAN §4 Risk 1).

| Type | Role (macOS equivalent) |
|------|-------------------------|
| `ProximityMonitor` | Presence per monitored device from RSSI samples, combined with the any/all rules; reports each update to its one listener, the engine (`BLE.swift` monitoring timers) |
| `ProximityAutomationEngine` | Decides to lock; then passes each update, and each lock as it happens, to its one listener, the unlocker (`Listen`); then reports locks and returns to the reactions (`IAutomationReaction`) |
| `ProximityUnlocker` | Unlocks through the sign-in plug-in (`IUnlockRequester`); listens to the engine and the session; then reports `UnlockRequested`, `UnlockNotSent`, `Unlocked`, `Intruded`, `PasswordMissing`, `PasswordRejected`, `SessionLocked` and `SessionUnlocked` to the reactions |
| `AutomationReactions` | Tells the parts that react, in a written order, each failure isolated (see Interfaces) |
| `ProximityAutomationHost` | Feeds Bluetooth samples, sleep/wake and Bluetooth availability into the engine |
| `AwayOutcome` | What walking away came to: `SessionLocked` (with the display off too, if ticked), `DisplayOff` alone, or `None` when Windows refused the lock. `AwayAction.Outcome` carries it; a lock with `None` is not reported, and the engine tries again each second |

### Notifications

```csharp
public interface IToastNotifier
{
    void Show(string tag, string title, string text);   // replaces any notification with the same tag
    void Remove(string tag);
}
```

`WindowsToastNotifier` shows Windows toasts and falls back to a tray balloon. `LockNotifier` uses it after automatic locks and for the Bluetooth warning; `DeviceViewModel` uses it for the result of following a device by name.

### EventScript and UpdateChecker

What differs between systems is given by the front end:

- `EventScript(ProximityMonitor, IDeviceDirectory, IProcessLauncher, EventScriptCommand, ILog)`: `EventScriptCommand(ScriptPath, Program, Arguments)` says which file is the script and how to run it; the event's own arguments follow. On Windows it is `WindowsEventScript.CommandFor(path)` (Windows PowerShell). A device whose address is hidden is given by its ID.
- `UpdateChecker` takes `downloadTypes`, the files this system can install, the best first; the Windows app gives `.exe`, `.msi`, `.zip`.
- `WindowsAppFiles` holds the paths of the settings, passwords, event script and logs: `Default`, or `Beside(settingsFile)` for tests, so that they never touch the user's own files.

### IStrings (localization)

```csharp
public interface IStrings
{
    CultureInfo Culture { get; }
    string this[TextKey key] { get; }                    // the key's name if there is no text
    string Format(TextKey key, params object?[] args);   // {0}, {1}… filled in, numbers in Culture
}

public readonly record struct TextKey(string Name);      // Name: the key in Strings.resx, e.g. "when_away"
public static class Text { public static readonly TextKey WhenAway = new("when_away"); /* … one per key */ }
```

`ResourceStrings` reads `BLEUnlock/Lib/Localization/Strings*.resx` for the Windows display language (macOS: `t("key")` and `Localizable.strings`). Code asks with a typed key, `_strings[Text.WhenAway]` or `_strings.Format(Text.UpdateAvailableMessage, version)`, so a misspelt key doesn't compile. See [`LOCALIZATION.md`](../src/BLEUnlock/Docs/LOCALIZATION.md).

---

## View Models

The app's only UI is the tray menu and two small windows (About, Set Password). View models don't reference WPF or WinForms types.

### TrayMenuViewModel

The tray menu (macOS `AppDelegate`'s status menu). `TrayIcon` rebuilds the WinForms menu from `BuildMenu()` each time it opens and refreshes it every second while open.

| Member | Behavior |
|--------|----------|
| `BuildMenu()` | The whole menu as `TrayMenuItem`s: status, then the parts below, About and Quit |
| `Status` | A `TrayStatus`: `Line` (the status line), `ToolTip` (at most 127 characters) and `IconState` (present, away, paused…) |
| `ShowDeviceDetails` | Shift held: device entries show their address and ID |

It only puts the parts in order. Each is built by its own class from the current state: `DeviceMenu` (Devices, with Identify Nearby Devices and Minimum RSSI), `SignalMenu` (Away Below, Back Above, Away After, No-Signal Timeout), `WhenAwayMenu`, `WhenBackMenu` and `SetupMenu`. They share a `SettingsEditor`, which makes each change and keeps the error of the last one that could not be saved.

What a line shows (PLAN §6 decision 17): a choice with a short value shows it after a colon; any or all is added in brackets, only with two or more monitored devices; a choice with long wording and a group of checkboxes show their name only. Each such line, brackets included, is one text to translate, and has a fixed `Key`.

`ITrayHost` holds what only the app shell can do: `ShowAbout`, `Quit`, `OpenBluetoothSettings`, `ShowSetPassword`, `InstallUnlockSupport`, `RemoveUnlockSupport`, `ShowUpdateResult`. `TrayMenuItem` has `Text`, `IsEnabled`, `IsChecked`, `IsSeparator`, `IsDimmed` (grey but selectable), `StaysOpen` (a click leaves the menu open, as for the checkboxes made by `TrayMenuItem.Checkbox`), `ToolTip`, `Children`, `Key` and `Invoke()`.

### DeviceViewModel

Constructor: `DeviceViewModel(IBleService bleService, IStrings strings, ISettingsService settingsService, IToastNotifier toasts, ILog log)`. The tray menu's Devices list calls it.

| Member | Behavior |
|--------|----------|
| `SetMonitoring(id, monitor, out error)` | Starts or stops monitoring a device and saves it; false, with the reason in `error`, if it couldn't be saved (it still applies until the app closes). A device with a changing address is followed by name instead |
| `FollowByNameAsync(id)` | Reads the device's name and model over a brief connection; a name of its own is saved and monitored, a default name ("iPhone": not paired with this PC) or a failed read is reported as a notification |
| `StatusText` | The outcome of the latest start or name read, used for that notification; empty before either and after a device is stopped |
| `Following` | The name read the last `SetMonitoring` started (tests wait for it) |

### AutomationViewModel

What the automation did, for the tray menu: `IsDryRun`, `LastLockText` and `LastUnlockText` (the "Last lock" and "Last unlock" lines under Setup; an unlock counts once Windows reports it, not when it is asked for), `LastActionText` and `LastActionHasItsOwnLine` (the latest action, such as "Returned: …", shown below them unless one of them describes it), and `Refresh()`. It is the first of the reactions (`IAutomationReaction`), so the status line is current before a notification appears.

### AboutViewModel and SetPasswordViewModel

- `AboutViewModel(IStrings, IUrlOpener, ILogFolder, string version)`: the About window's text and `IRelayCommand`s that open the homepage, release notes, the logs' folder, and the original and forked macOS projects.
- `SetPasswordViewModel(IPasswordStore, IStrings)`: `Save(password)` stores the Windows password for unlocking, and `Remove()` deletes the stored one, offered while there is one (`CanRemove`). Both return false and set `Error` if they can't. On Windows the elevated copy of the app uses it, since both take an administrator.

---

## Platform API Mappings

| Purpose | macOS | Windows | Status |
|---------|-------|---------|--------|
| Scan for devices | `CBCentralManager.scanForPeripherals()` | `BluetoothLEAdvertisementWatcher` | ✅ |
| Signal strength | advertisements, or `readRSSI()` on a connection | advertisements only | ✅ (no RSSI on a connection, PLAN §4 Risk 3) |
| Device name and model | GATT 0x2A00, Device Information 0x180A | the same, through `BluetoothLEDevice` / `GattDeviceService` | ✅ for devices followed by name |
| Rotating addresses | CoreBluetooth resolves paired devices | Windows resolves phones with an LE pairing; following by name otherwise | 🟡 (PLAN §4 Risk 4) |
| Lock | `SACLockScreenImmediate` or screensaver | `LockWorkStation()` | ✅ |
| Unlock | types the password into the lock screen | the sign-in plug-in (credential provider) over a named pipe | ✅ with local and Microsoft accounts |
| Display off and on | `IODisplayWrangler` `IORequestIdle`, `IOPMAssertionDeclareUserActivity` | `SC_MONITORPOWER`, a one-pixel simulated mouse move | ✅ |
| Sleep, wake and session lock | `NSWorkspace` and distributed notifications | `SystemEvents.PowerModeChanged`, `SystemEvents.SessionSwitch` | ✅ |
| Notifications | `UNUserNotificationCenter` | Windows toasts (`WindowsToastNotifier`), tray balloon fallback | ✅ |
| Pause media | AppleScript to known media apps | `GlobalSystemMediaTransportControlsSessionManager` (SMTC) | ✅ |
| Launch at login | `SMAppService` | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` | ✅ |
| Secrets | keychain | files only SYSTEM and administrators can open, encrypted with DPAPI for the PC (`PasswordVault`) | ✅ |

---

## Current Limitations

- **Locking is real by default:** `--dry-run` (and `--simulate`) reports locking and unlocking instead of performing them.
- **Following by name** depends on the phone being paired with the PC (an unpaired iPhone only says "iPhone") and hasn't yet been tested with a phone in the app.
- **Simulated Bluetooth** (`--simulate`, and `new BleService(new SimulatedAdvertisementSource(), NoLog.Instance)` in tests): after `StartWatching()`, `GetNearbyDevices()` returns "Simulated Phone" (`00:11:22:33:44:55`, −52 dBm), "Simulated Watch" (`AA:BB:CC:DD:EE:FF`, −67 dBm) and "Simulated Tag" (`12:34:56:78:9A:BC`, −81 dBm).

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
**Status:** Phases 1–9 done; Phase 10 (device identification) in progress; Phases 11 (unlocking, works on a real lock screen) and 12 (release) built, not finished
