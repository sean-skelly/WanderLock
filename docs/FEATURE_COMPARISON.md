# Compared with the macOS app

What WanderLock does today, next to the macOS app [BLEUnlock](https://github.com/Skyearn/BLEUnlock) that it is a port of. The aim is to match it as closely as Windows allows ([`DECISIONS.md`](./DECISIONS.md) 9).

✅ the same · 🟡 works, with a gap · ➖ left out · ➕ only here

## Devices

| macOS | Here | |
|---|---|---|
| List of nearby devices with live signal; monitored ones stay listed | The same, under **Devices** | ✅ |
| Set Minimum RSSI… | **Minimum RSSI**, a submenu; −70 dBm by default, as on the Mac | ✅ |
| Paired devices are recognised although their address changes | Windows recognises a phone it has a Bluetooth LE pairing with. With only a classic pairing, the phone is followed by its name, which hasn't been tried with a real phone yet (DECISIONS.md 20) | 🟡 |
| "Pair to stabilize random address tracking →" | The same; opens Windows' Bluetooth settings | ✅ |
| Devices with changing addresses in grey; ⌥ shows addresses | In grey with "changing address"; Shift shows addresses | ✅ |
| Names from advertisements and pairing, Apple model names, iBeacon distance | The same. Devices without a name are described by what they send ("Samsung device") | ✅ |
| Exposure Notification beacons are ignored | The same | ✅ |
| Passive Mode | Windows can't read the signal of a connected device, so the app always listens (DECISIONS.md 6) | ➖ |
| — | **Identify Nearby Devices** asks for names and models | ➕ |

## Locking

| macOS | Here | |
|---|---|---|
| Lock RSSI, any or all devices | **Away Below** | ✅ |
| Delay to Lock | **Away After**. A distant phone that is heard only now and then counts as away; on the Mac it may never lock (DECISIONS.md 21) | ✅ |
| No-Signal Timeout, Do Not Lock | The same | ✅ |
| Prevent Locking While in Use | The same, but on by default, and with a time of its own | ✅ |
| Turn Off Screen on Lock | **Turn Off the Display**; also works without locking | ✅ |
| Pause "Now Playing" | **Pause Media While Locked**, for any app that uses Windows' media controls | ✅ |
| Notification when locked | The same, and can be turned off | ✅ |
| Lock Screen Now | Left out: Win+L does it, and follows the same rule for unlocking (DECISIONS.md 17) | ➖ |
| Use Screensaver to Lock, removed in 1.14.7 as unreliable | Never added: it may leave the PC open (DECISIONS.md 17) | ➖ |

## Waking and unlocking

| macOS | Here | |
|---|---|---|
| Types the password into the lock screen | A sign-in plug-in signs you in, after **Install Unlock Support…** (DECISIONS.md 8) | ✅ |
| Unlock RSSI, any or all devices | **Back Above** | ✅ |
| Password in the Keychain | Kept by the plug-in, out of reach of ordinary programs (DECISIONS.md 18) | ✅ |
| Wake on Proximity | **Wake the Display**; on by default. A PC that is asleep can't be woken over Bluetooth | ✅ |
| Wake without Unlocking | **Wake the Display** without **Unlock the PC** | ✅ |
| After Lock Screen Now: only once the device has gone away and come back | The same for Win+L and idle locks; **If Locked Another Way** offers other choices | ✅ |
| Trigger Apple Watch Unlock | Windows has no such thing; Windows Hello comes closest | ➖ |

## The app

| macOS | Here | |
|---|---|---|
| Menu bar app | Tray app with the same padlock icons; the open menu updates every second | ✅ |
| Launch at Login | **Start with Windows** | ✅ |
| Script on `away`, `lost`, `unlocked`, `intruded` | Script on `away`, `lost`, `back`, `unlocked`, `unlocked-manually` (the Mac's `intruded`), with the same arguments, in PowerShell | ✅ |
| Checks for updates | The same, but automatic checks are off until you turn them on. Security fixes are marked as important | ✅ |
| 8 languages | The same 8. Most texts are AI drafts that a speaker of the language still has to check | 🟡 |
| About box | The same, with the licence and a button for the logs | ✅ |
| Zip file or Homebrew | One exe, not signed yet, as on the Mac (DECISIONS.md 13, 14) | 🟡 |
| **Export Diagnostics…** saves recent events and the settings in a file | A log that is always written, with the version and the settings. **Log Detail** is under Setup, **Open Logs** in the About window | ✅ |
| — | The last lock and last unlock, with time and reason, under Setup | ➕ |

## Defaults that differ

**Prevent Locking While PC Is in Use** and **Wake the Display** are on here and off on the Mac. The PC counts as in use for 15 seconds after the last input, or another time you choose; the Mac app uses its delay before locking for this.

**Automatically Check for Updates** is off here; on the Mac it is on (DECISIONS.md 11).

**Away After** is 15 seconds here and 5 on the Mac (DECISIONS.md 24). The signal levels and the other time are the same: back above −60 dBm, away below −80 dBm, no signal for 60 seconds.
