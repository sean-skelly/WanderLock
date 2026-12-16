# Feature Comparison: macOS BLEUnlock → Windows Port

**Status (2026-12-12):** Phases 1–9 complete; Phases 10 and 12 under way. The app is a tray app with real Bluetooth; automatic locking is a dry run until the lock threshold has been checked with a real phone. 444 tests, all passing.

This document describes what the Windows code does **today**, area by area, compared with the macOS app. The full item-by-item parity matrix, with IDs and target phases, is [`PLAN.md`](./PLAN.md) §3; the goal is as close to full parity as possible (PLAN §6 decision 9).

---

## Platforms

| | macOS original | Windows port |
|---|---|---|
| **Source** | `..\BLEUnlockMac\BLEUnlock` (Swift) | `src` (C#, .NET 11: the model and view models in `net11.0`, Windows and WPF in `net11.0-windows10.0.19041.0`) |
| **App shape** | Menu bar app (`NSStatusItem` + `NSMenu`) | Tray app (WinForms `NotifyIcon` + `ContextMenuStrip`, menu built by `TrayMenuViewModel`); no main window, as on the Mac |
| **Bluetooth** | CoreBluetooth, plus IOBluetooth and the system Bluetooth database for paired devices | WinRT `BluetoothLEAdvertisementWatcher` |
| **Lock** | `SACLockScreenImmediate` or screensaver | `LockWorkStation()` |
| **Unlock** | Types the Keychain password into the lock screen via Accessibility | Rules, password, wake settings and the sign-in plug-in built; not yet tried on a real lock screen (VM next, Phase 11) |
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

- Automatic lock on distance or lost signal: ✅ in the engine, but a **dry run**: the menu shows "Would lock the PC…" unless started with `--live` (test machines only), which makes `AppServices` use `WindowsWorkstation`.
- Lock Screen Now: ✅ always really locks.
- When Away → turn off the display only: a Windows extra, kept.
- Turn Off Screen on Lock and Use Screensaver to Lock: ✅ for automatic locks and Lock Screen Now.
- Lock notification: ✅ "Device is away" / "Signal is lost" after each automatic lock, as a Windows toast, withdrawn when the device returns, as on macOS. It can be turned off (**Notify on Lock**, a Windows addition); the menu's "Last lock" line keeps the time and reason either way.
- Pause Media While Locked: ✅ through the System Media Transport Controls (Spotify, browsers, Media Player…); only what was paused is resumed, after the session is unlocked.
- Event script: ✅ `%APPDATA%\BLEUnlockWin\event.ps1` (PowerShell) runs on `away`, `lost`, `unlocked` and `intruded` with the macOS arguments (`unlocked` needs the sign-in plug-in to happen).
- In dry run, the notification says what would have happened; media and the script are left alone.

### Unlocking and waking 🟡

- macOS unlocks by typing the stored password into the lock screen, retrying after wake, and can wake the display on approach (Wake on Proximity), optionally without unlocking.
- Windows, done: Set Password… (stored with DPAPI), Wake on Proximity, Wake without Unlocking, and the macOS rules for when to unlock, including Lock Screen Now (no unlock until the device has gone away and come back) and Win+L or idle locks (a setting: away-and-back by default, or a screen wake, or 30 s), with retries, a stop after one failed sign-in, and the `unlocked` / `intruded` events.
- Windows: the sign-in plug-in (credential provider) is built and installs from the tray (**Install Unlock Support…**), but hasn't been tried on a real lock screen yet; that happens in a VM first (PLAN §4 Risk 1, §6 decisions 8, 10 and 13). Until it is installed nothing unlocks; in dry run the tray menu says "Would unlock the PC".
- Trigger Apple Watch Unlock ➖: no Apple Watch unlock on Windows; waking the display for Windows Hello face sign-in is the closest match.

### Devices and identification 🟡

| | macOS | Windows today |
|---|---|---|
| Device list | Device submenu with checkboxes and live RSSI; monitored devices that aren't nearby stay listed | ✅ same, updated live while the menu is open |
| Names | Advertised name, paired-device name from the system database, Device Information service, Apple model names, iBeacon labels | 🟡 advertised name (temporary-looking names don't replace real ones), paired name, iBeacon label with distance; otherwise what the advertisements say it is ("Apple iPhone, iPad or Mac (…44:01)", "Samsung device"…) or the address. A device followed by name also gets its model from the Device Information service, named with the Mac's Apple model table (extended to the iPhone 16 family). Not yet: Windows' own name for a paired device |
| Rotating addresses | Paired devices resolved by macOS; MAC→device map persisted; monitoring re-mapped automatically | 🟡 a paired device's rotating addresses are recognised with its IRK and saved with the settings (key encrypted); Windows stores no IRK for a phone, so a paired phone is followed by the name it reveals over LE (built, not yet tried with a phone in the app; PLAN §4 Risk 4 step 4). Unpaired phones still get a new ID per address |
| Pairing hint | "Pair to stabilize random address tracking →" | ✅ opens Windows' Bluetooth settings |
| Resolved/unresolved styling, full address on ⌥ | Yes | ✅ rotating addresses in grey; Shift shows address and device ID |
| Minimum RSSI filter | Set Minimum RSSI… | ✅ a submenu instead of a dialog; default −70 dBm; monitored devices always stay listed |

Device IDs are a `Guid` derived from a SHA-256 hash of the Bluetooth address, so they are stable across scans and restarts for fixed-address devices.

### App shell 🟡

| | macOS | Windows today |
|---|---|---|
| Status icon | Connected / disconnected | ✅ the same padlocks: filled while present, outline otherwise, faded while paused |
| Launch at Login | `SMAppService` | ✅ HKCU Run key |
| About | About box with credits | ✅ About window with credits, links and the licence notice |
| Updates | Daily check of GitHub releases, menu and notification | ✅ built, switched off while the repository is private (PLAN §6 decision 11) |
| Languages | 8 | 🟡 the same 8, all 135 strings each: 39–55 from the Mac's human translations, the rest AI drafts awaiting review by speakers of each language ([`LOCALIZATION.md`](../src/BLEUnlock/Docs/LOCALIZATION.md)) |
| Distribution | App download (zip, Homebrew cask) | 🟡 one self-contained `BLEUnlockWin.exe` that carries the sign-in plug-in (README: Release Build); not code-signed yet (neither is the macOS app); signing at public release (PLAN §6 decision 14) |
| Security notice | README | ✅ the same, plus what the stored password and the sign-in plug-in add |
| Single instance, first-run hint | — | Windows extras |
| Status window | — | ➖ removed 2026-12-13: it repeated the tray menu (PLAN §6 decision 7) |

---

## Known gaps in the code

Tracked in PLAN §2 (open items):

- **K2:** fixed for paired devices (saved with the settings); other fixed-address devices don't need it.

Test coverage: 81.2% line (measured 2026-12-12 with 414 tests, before the update check, languages, About and icons; 753 tests now). The rest is mostly the WPF shell and Windows-only code, checked by running the app.

---

**Last updated:** 2026-12-12 · **Next:** the VM test of the sign-in plug-in (Phase 11), or Phase 10 once the iPhone is paired (PLAN §5)
