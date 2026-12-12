# Feature Comparison: macOS BLEUnlock → Windows Port

**Status (2026-12-12):** Phases 1–9 complete; Phase 10 under way. The app is a tray app with real Bluetooth; automatic locking is a dry run until the lock threshold has been checked with a real phone. 444 tests, all passing.

This document describes what the Windows code does **today**, area by area, compared with the macOS app. The full item-by-item parity matrix, with IDs and target phases, is [`PLAN.md`](./PLAN.md) §3; the goal is as close to full parity as possible (PLAN §6 decision 9).

---

## Platforms

| | macOS original | Windows port |
|---|---|---|
| **Source** | `..\BLEUnlockMac\BLEUnlock` (Swift) | `src` (C#, .NET 11, `net11.0-windows10.0.19041.0`) |
| **App shape** | Menu bar app (`NSStatusItem` + `NSMenu`) | Tray app (WinForms `NotifyIcon` + `ContextMenuStrip`, menu built by `TrayMenuViewModel`); optional WPF status window |
| **Bluetooth** | CoreBluetooth, plus IOBluetooth and the system Bluetooth database for paired devices | WinRT `BluetoothLEAdvertisementWatcher` |
| **Lock** | `SACLockScreenImmediate` or screensaver | `LockWorkStation()` |
| **Unlock** | Types the Keychain password into the lock screen via Accessibility | Not yet: credential provider planned (Phase 11) |
| **Settings** | `UserDefaults` | JSON at `%APPDATA%\BLEUnlockWin\settings.json` |

---

## Area by area

Legend: ✅ same as macOS · 🟡 works, with gaps · ❌ not yet · ➖ not portable

### Scanning and signal strength ✅

- **macOS:** scans while devices are monitored or the device menu is open; monitored devices can also be connected to for `readRSSI()` unless Passive Mode is on.
- **Windows:** scans continuously with active scanning and reads the signal strength of every advertisement (`RawSignalStrengthInDBm`), about one or two per second per device. Readings are noisy, so the engine takes the median of the last five, as macOS does.
- **Bluetooth off:** monitoring is paused and scanning retried every 5 s; the menu shows an error line, and a one-time notification warns that Bluetooth is off, withdrawn when it is back (macOS: a dialog).
- **Passive Mode** ➖: Windows can't read the signal strength of a connected LE device, so it always scans (PLAN §4 Risk 3).

### Proximity rules ✅

Ported from macOS `ProximityEvidence` and the presence logic in `BLE.swift`, with the macOS defaults: unlock −60 dBm, lock −80 dBm, Delay to Lock 5 s, No-Signal Timeout 60 s, lock on signal loss on, any device close to unlock, all devices away to lock.

| Rule | Windows |
|---|---|
| Unlock and lock thresholds, each with Disable | ✅ thresholds that would cross the other are greyed out, as on macOS |
| Any/All for unlock and for lock | ✅ greyed out while fewer than two devices are monitored, as on macOS |
| Delay to Lock, No-Signal Timeout, Do Not Lock | ✅ including the tooltip on Do Not Lock |
| Prevent Locking While in Use | ✅ `GetLastInputInfo()` idle time, same semantics |
| Suspend during sleep | ✅ evidence reset; nothing locks until a device is seen close again |

### Locking 🟡

- Automatic lock on distance or lost signal: ✅ in the engine, but a **dry run**: the menu shows "Would lock the PC…" until `DependencyInjection.cs` switches to `WindowsWorkstation`.
- Lock Screen Now: ✅ always really locks.
- When Away → turn off the display only: a Windows extra, kept.
- Turn Off Screen on Lock and Use Screensaver to Lock: ✅ for automatic locks and Lock Screen Now.
- Lock notification: ✅ "Device is away" / "Signal is lost" after each automatic lock, as a Windows toast, withdrawn when the device returns, as on macOS. It can be turned off (**Notify on Lock**, a Windows addition); the menu's "Last lock" line keeps the time and reason either way.
- Pause Media While Locked: ✅ through the System Media Transport Controls (Spotify, browsers, Media Player…); only what was paused is resumed, after the session is unlocked.
- Event script: 🟡 `%APPDATA%\BLEUnlockWin\event.ps1` (PowerShell) runs on `away` and `lost` with the macOS arguments; `unlocked` and `intruded` need real unlock (Phase 11).
- In dry run, the notification says what would have happened; media and the script are left alone.

### Unlocking and waking ❌

- macOS unlocks by typing the stored password into the lock screen, retrying after wake, and can wake the display on approach (Wake on Proximity), optionally without unlocking.
- Windows: the engine already decides when the user has returned, and the blank-screen mode wakes the display. Real unlock needs a credential provider (PLAN §4 Risk 1, §6 decisions 8 and 10), planned for Phase 11 together with Set Password…, Wake on Proximity and Wake without Unlocking.
- Trigger Apple Watch Unlock ➖: no Apple Watch unlock on Windows; waking the display for Windows Hello face sign-in is the closest match.

### Devices and identification 🟡

| | macOS | Windows today |
|---|---|---|
| Device list | Device submenu with checkboxes and live RSSI; monitored devices that aren't nearby stay listed | ✅ same, updated live while the menu is open |
| Names | Advertised name, paired-device name from the system database, Device Information service, Apple model names, iBeacon labels | 🟡 advertised name (temporary-looking names don't replace real ones), paired name, iBeacon label with distance; otherwise the address. Not yet: Windows' own name for a paired device, Device Information service |
| Rotating addresses | Paired devices resolved by macOS; MAC→device map persisted; monitoring re-mapped automatically | 🟡 a paired device's rotating addresses are recognised with its IRK and saved with the settings (key encrypted); getting the IRK (import after pairing) is still open (PLAN §4 Risk 4). Unpaired phones still get a new ID per address |
| Pairing hint | "Pair to stabilize random address tracking →" | ✅ opens Windows' Bluetooth settings |
| Resolved/unresolved styling, full address on ⌥ | Yes | ✅ rotating addresses in grey; Shift shows address and device ID |
| Minimum RSSI filter | Set Minimum RSSI… | ✅ a submenu instead of a dialog; default −70 dBm; monitored devices always stay listed |

Device IDs are a `Guid` derived from a SHA-256 hash of the Bluetooth address, so they are stable across scans and restarts for fixed-address devices.

### App shell 🟡

| | macOS | Windows today |
|---|---|---|
| Status icon | Connected / disconnected | ✅ idle, present, away, paused |
| Launch at Login | `SMAppService` | ✅ HKCU Run key |
| About | About box with credits | 🟡 message box (Phase 12) |
| Updates | Daily check of GitHub releases, menu and notification | ❌ Phase 12; the repository is private for now (PLAN §6 decision 11) |
| Languages | 8 | ❌ English only (Phase 12) |
| Single instance, status window, first-run hint | — | Windows extras |

---

## Known gaps in the code

Tracked in PLAN §2 (open items):

- **K2:** fixed for paired devices (saved with the settings); other fixed-address devices don't need it.
- **K3:** `Mock<BleService>` tests don't actually mock (no virtual members).
- **K4:** fire-and-forget saves in `SettingsViewModel`.
- **K5:** `EventManager.Unsubscribe<T>()` removes all handlers. `EventManager` isn't used by the app yet.
- `NotificationService` is an unused stub; notifications are Windows toasts (`LockNotifier`, `WindowsToastNotifier`).

Test coverage was last measured before Phase 6 (76.9% line, 67.1% branch) and should be re-measured.

---

**Last updated:** 2026-12-12 · **Next phase:** Phase 10, device identification (needs the iPhone paired), or Phase 11 in a VM (PLAN §5)
