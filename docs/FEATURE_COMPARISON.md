# Feature Comparison: macOS BLEUnlock → Windows Port

**Status (2026-12-29):** Phases 1–9 complete; Phases 10–12 under way. The app is a tray app with real Bluetooth and real automatic locking, tried with a real phone. 1404 tests, all passing.

This document describes what the Windows code does **today**, area by area, compared with the macOS app. The full item-by-item parity matrix, with IDs and target phases, is [`PLAN.md`](./PLAN.md) §3; the goal is as close to full parity as possible (PLAN §6 decision 9). The tray menu is grouped differently from the Mac's, and two of its options were left out on purpose (decision 17).

---

## Platforms

| | macOS original | Windows port |
|---|---|---|
| **Source** | `..\BLEUnlockMac\BLEUnlock` (Swift) | `src` (C#, .NET 11: the model and view models in `net11.0`, Windows and WPF in `net11.0-windows10.0.19041.0`) |
| **App shape** | Menu bar app (`NSStatusItem` + `NSMenu`) | Tray app (WinForms `NotifyIcon` + `ContextMenuStrip`, menu built by `TrayMenuViewModel`); no main window, as on the Mac |
| **Bluetooth** | CoreBluetooth, plus IOBluetooth and the system Bluetooth database for paired devices | WinRT `BluetoothLEAdvertisementWatcher` |
| **Lock** | `SACLockScreenImmediate` or screensaver | `LockWorkStation()`, display off, or both |
| **Unlock** | Types the Keychain password into the lock screen via Accessibility | Rules, password, wake settings and a sign-in plug-in; works on a real lock screen with local and Microsoft accounts (Phase 11) |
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

Ported from macOS `ProximityEvidence` and the presence logic in `BLE.swift`, with the macOS defaults: unlock −60 dBm, lock −80 dBm, Away After (the Mac's Delay to Lock) 5 s, No-Signal Timeout 60 s, lock on signal loss on, any device close to unlock, all devices away to lock. Two differ, both off on the Mac: **Prevent Locking While PC Is in Use** and **Wake the Display** (Wake on Proximity) are on.

| Rule | Windows |
|---|---|
| Unlock and lock thresholds, each with Disable | ✅ **Back Above** and **Away Below**, showing the level chosen; thresholds that would cross the other are greyed out, as on macOS. Disable is now unticking **Unlock the PC** or **Lock the PC** |
| Any/All for unlock and for lock | ✅ in the same submenus, and on their lines ("(all devices)"); hidden while fewer than two devices are monitored (macOS greys them out) |
| Delay to Lock, No-Signal Timeout, Do Not Lock | ✅ **Away After** and **No-Signal Timeout**, including the tooltip on Do Not Lock. Unlike macOS, gaps of more than 5 s between weak readings count towards Away After (PLAN §2, 2026-12-28): with the Mac's rule a distant phone heard only now and then never locked the PC |
| Prevent Locking While in Use | ✅ `GetLastInputInfo()` idle time; a lock that waits for idle isn't lost when the signal has gaps or gets a little better |
| Suspend during sleep | ✅ evidence reset; nothing locks until a device is seen close again |

### Locking 🟡

- Automatic lock on distance or lost signal: ✅. With `--dry-run` the menu shows "Last lock (dry run)" instead.
- **When Away** has a checkbox for each thing to do: Lock the PC, Turn Off the Display (the Mac's Turn Off Screen on Lock; alone, without locking, a Windows extra), Pause Media While Locked, Show a Notification.
- Lock Screen Now ➖: left out, since Win+L does it. The app treats Win+L as the Mac treats Lock Screen Now: no unlock until the device has gone away and come back.
- Use Screensaver to Lock ➖: left out, since it leaves the PC open unless Windows is set to ask for a sign-in afterwards.
- Lock notification: ✅ "Device is away" / "Signal is lost" after each automatic lock, as a Windows toast, withdrawn when the device returns, as on macOS. It can be turned off (**Show a Notification**, a Windows addition); the "Last lock" line under Setup keeps the time and reason either way.
- Pause Media While Locked: ✅ through the System Media Transport Controls (Spotify, browsers, Media Player…); only what was paused is resumed, after the session is unlocked.
- Event script: ✅ `%APPDATA%\BLEUnlockWin\event.ps1` (PowerShell) runs on `away`, `lost`, `unlocked` and `intruded` with the macOS arguments (`unlocked` needs the sign-in plug-in to happen).
- In dry run, the notification says what would have happened; media and the script are left alone.

### Unlocking and waking 🟡

- macOS unlocks by typing the stored password into the lock screen, retrying after wake, and can wake the display on approach (Wake on Proximity), optionally without unlocking.
- Windows, done: Set Password…, which can also remove the password (kept by the sign-in plug-in, readable only by Windows and administrators), **When Back** with Wake the Display (the Mac's Wake on Proximity) and Unlock the PC (unticked, it is the Mac's Wake without Unlocking), and the macOS rules for when to unlock, including Win+L or idle locks (**If Locked Another Way**: away-and-back by default, or a screen wake, or never), with retries, a stop after one failed sign-in, and the `unlocked` / `intruded` events.
- Windows: the sign-in plug-in (credential provider) installs from the tray (**Install Unlock Support…**) and has unlocked a real lock screen with a local and a Microsoft account (2026-12-29), so far as a Debug build (PLAN §4 Risk 1, §6 decisions 8, 13, 15 and 18). Until it is installed nothing unlocks; in dry run the menu says "Last unlock (dry run)".
- Trigger Apple Watch Unlock ➖: no Apple Watch unlock on Windows; waking the display for Windows Hello face sign-in is the closest match.

### Devices and identification 🟡

| | macOS | Windows today |
|---|---|---|
| Device list | Device submenu with checkboxes and live RSSI; monitored devices that aren't nearby stay listed | ✅ same, updated live while the menu is open |
| Names | Advertised name, paired-device name from the system database, Device Information service, Apple model names, iBeacon labels | 🟡 advertised name (temporary-looking names don't replace real ones), the name Windows keeps for a paired device, iBeacon label with distance; otherwise what the advertisements say it is ("Apple iPhone, iPad or Mac (…44:01)", "Samsung device"…) or the address. A device followed by name also gets its model from the Device Information service, named with the Mac's Apple model table (extended to the iPhone 16 family). |
| Rotating addresses | Paired devices resolved by macOS; MAC→device map persisted; monitoring re-mapped automatically | 🟡 Windows itself resolves a phone it has an LE pairing with, so the app hears its fixed address (seen 2026-12-28, still to be checked over time); a phone with only a classic pairing is followed by the name it reveals over LE (built, not yet tried with a phone in the app; PLAN §4 Risk 4 step 4). Unpaired phones still get a new ID per address |
| Pairing hint | "Pair to stabilize random address tracking →" | ✅ opens Windows' Bluetooth settings |
| Resolved/unresolved styling, full address on ⌥ | Yes | ✅ rotating addresses in grey; Shift shows address and device ID |
| Minimum RSSI filter | Set Minimum RSSI… | ✅ a submenu of Devices instead of a dialog; default −70 dBm; monitored devices always stay listed |

Device IDs are a `Guid` derived from a SHA-256 hash of the Bluetooth address, so they are stable across scans and restarts for fixed-address devices.

### App shell 🟡

| | macOS | Windows today |
|---|---|---|
| Status icon | Connected / disconnected | ✅ the same padlocks: filled while present, outline otherwise, faded while paused |
| Launch at Login | `SMAppService` | ✅ Setup → Start with Windows; HKCU Run key. Turning it off in Windows' own Startup settings shows in the menu too |
| About | About box with credits | ✅ About window with credits, links, the licence notice and Open Logs |
| Updates | Daily check of GitHub releases, menu and notification | ✅ built, switched off while the repository is private (PLAN §6 decision 11) |
| Languages | 8 | 🟡 the same 8, all 156 strings each: 16–39 from the Mac's human translations, the rest AI drafts awaiting review by speakers of each language ([`LOCALIZATION.md`](../src/BLEUnlock/Docs/LOCALIZATION.md)) |
| Distribution | App download (zip, Homebrew cask) | 🟡 one self-contained `BLEUnlockWin.exe` that carries the sign-in plug-in (README: Release Build); not code-signed yet (neither is the macOS app); signing at public release (PLAN §6 decision 14) |
| Security notice | README | ✅ the same, plus what the stored password and the sign-in plug-in add |
| Single instance, first-run hint | — | Windows extras |
| Log files | — | Windows extra: Setup → Log Detail, opened from the About window |
| Status window | — | ➖ removed 2026-12-13: it repeated the tray menu (PLAN §6 decision 7) |

---

## Known gaps in the code

Tracked in PLAN §2 (open items):

- **K2:** closed. A fixed-address device needs no saved map, since its ID comes from the address; a device followed by name is saved with the settings.

Test coverage: 97.0% of lines and 94.0% of branches (measured 2026-12-22 with 904 tests; 1404 tests now), see TESTING_INSTRUCTIONS.md.

---

**Last updated:** 2026-12-28 · **Next:** the lock-screen test of the sign-in plug-in (PLAN §2 "Suggested next tasks")
