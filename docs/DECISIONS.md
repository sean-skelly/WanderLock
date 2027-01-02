# Decisions

Why the app is the way it is: choices that the code alone doesn't explain. Comments in the code refer to them by number ("DECISIONS.md 16"), so **a number is never reused or changed**. A decision that is replaced stays here in a line, pointing to the new one.

To add one, use the next number and give the choice, the reason, and what was turned down. Open questions belong in [issues](https://github.com/sean-skelly/WanderLock/issues), not here.

---

## The app

### 1. Lock only, or blank the screen
Replaced by 8.

### 5. .NET 11 and WPF
.NET 11 with WPF for the few windows. MAUI was tried: it can host a tray app, but only with a hand-written Win32 tray icon and workarounds at startup that WPF doesn't need.

### 7. Everything is in the tray menu
Like the macOS menu bar app, there is no main window: status, devices and all settings are in the tray menu. The icon is WinForms' `NotifyIcon`, because WPF has none and it needs no package. A status window existed at first and was removed, since it only repeated the menu.

### 9. As close to the macOS app as possible
Only what Windows can't do is left out, and a few extras are added. Exceptions are in 17 and [`FEATURE_COMPARISON.md`](./FEATURE_COMPARISON.md).

### 17. The menu is grouped by what each entry decides
Not in the macOS app's order.

- A line shows a short value after a colon. "Any" or "all" is added in brackets, only with two or more monitored devices.
- The words have to explain themselves. New tooltips were turned down: each is more text to translate.
- **Left out on purpose:** *Lock Screen Now* (Win+L does it) and *Use Screensaver to Lock* (it leaves the PC open unless Windows asks for a sign-in afterwards).

### 12. Texts and languages
`.resx` files with the macOS app's keys, given to classes as `IStrings`. The app follows the Windows display language. The macOS app's translations are used where the English matches; the rest are AI drafts, marked `[draft]` until a speaker of the language has checked them.

### 23. What the log may contain
People attach logs to public issues, so passwords, keys, device names and addresses are never written; devices are "device 1", "device 2". Error messages go through a filter that takes out paths, addresses, account IDs, and the names of the account and the computer. The lines are in English in every language. A level that logs nearly everything was turned down: too large, harder to read, and it would record the neighbours' devices. The elevated copy of the app writes no log, because a program with administrator rights shouldn't write to a folder that ordinary programs control.

---

## Bluetooth and devices

### 6. Signal strength comes from advertisements only
Each advertisement carries its signal strength. Windows can't read it from a connected Bluetooth LE device, and advertisements may stop during a connection, so the app never stays connected to a device. That rules out the macOS app's *Passive Mode* setting. Readings are noisy (up to 27 dB within 10 seconds was seen), so the median of the last five is used.

### 20. Recognising a phone whose address changes
Phones advertise from random addresses that change. The requirement: it has to work for anyone, without an app on the phone or a second device.

1. **Windows has a Bluetooth LE pairing with the phone:** Windows reports the phone under its fixed address, and it is monitored like any other device. The device ID is derived from the address, so nothing else has to be saved.
2. **Only a classic pairing** (Windows' Add device sometimes makes just that): the phone is **followed by its name**. A paired iPhone gives its own name over a brief LE connection, but only "iPhone" to a PC it isn't paired with. When the followed device goes quiet, the app asks nearby phones for their names until one matches.

**Turned down:** resolving addresses with the phone's key (IRK), because Windows' pairing gives no key to read; pairing over LE from the app, which failed with an iPhone at every protection level; and classic Bluetooth, which gives no signal strength.

A connection takes about 3 to 8 seconds, and the phone's advertisements pause for up to 15. That is why names are read only when needed.

### 16. A device recognised only by its name doesn't unlock by default
A name is no secret: anyone can call their phone "MyPhone". Such a device therefore only locks the PC, unless the user turns on *Unlock with Devices Recognized by Name*. Devices with a fixed address unlock, as on the Mac.

### 21. Gaps between weak readings count as away
This differs from the macOS app, which starts over after a gap of 5 seconds. From far away only an odd advertisement gets through, 5 to 40 seconds apart, so with that rule a PC never locked although the phone was gone. Now a gap between two weak readings counts as weak. Close readings are still discarded after a gap, so unlocking is as strict as before. A recorded walk is kept as a test (`RecordedWalkTests`).

### 22. Asking nearby devices who they are
Signals only say "iPhone, iPad or Mac". *Identify Nearby Devices* asks each such device for its name and model, only when the user wants it, one at a time, and keeps the answers in memory only. Devices of an unknown kind aren't asked, since many accessories accept one connection at a time. Entries are never merged because their signals look alike.

---

## Locking and unlocking

### 8. Unlocking through a sign-in plug-in
The macOS app types the password into the lock screen. Windows doesn't let a program do that, so a credential provider signs the user in: a DLL that the lock screen loads.

- It is written in C# and compiled with Native AOT, so no .NET runtime is loaded into the lock screen.
- It fails closed: on any error it shows nothing and does nothing. The usual ways to sign in stay available.
- It works with local and Microsoft accounts, also with "only allow Windows Hello sign-in" turned on.
- A Debug build registers it only until the next restart, so a test can't leave the lock screen broken.

How it works: [`CREDENTIAL_PROVIDER.md`](../src/WanderLock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md).

### 10. Unlocking 30 seconds after Win+L
Replaced by 15.

### 15. After Win+L or an idle lock
The device must have gone away and come back before the app unlocks; otherwise a phone on the desk would undo every Win+L. *If Locked Another Way* offers two other choices: unlock when someone wakes the screen, or never. Nothing wakes the display for a lock that may not be undone yet.

A device that was already away when Windows locked the PC also counts as gone, but only if nobody was using the PC. Someone who presses Win+L with a weak signal is still there, and the PC must not unlock by itself when the signal improves.

"In use" means the same as before the app's own locks (decision 24): the PC must have been unused for the time under *Prevent Locking While PC Is in Use* and for *Away After*, and without any signal for the *No-Signal Timeout*. This holds even if those locks are turned off. A lock that the app may hear about late, because it hung or the PC slept, doesn't count, since the idle time then says nothing about the moment of the lock.

**Turned down:**

- *A time of its own, such as 1 minute:* a second meaning of "in use" would be harder to explain.
- *Only the in-use time:* it can be as short as 5 seconds. A phone can go quiet next to someone who reads for a moment and then closes the lid, which locks the PC without a key press.

**What remains:** if the signal is weak or gone, and someone at the PC doesn't touch it for longer than that before closing the lid, the PC can unlock when the signal is back.

### 24. Preventing false locks while the PC is in use
*Prevent Locking While PC Is in Use* keeps the PC from locking at random while someone sits at it with a weak signal. It isn't meant to decide how fast the PC locks after they leave; *Away After* does that. So its longest choice is 1 minute, and both are 15 seconds by default. *Away After* is 5 seconds on the Mac; at 15, a short dip in the signal doesn't lock the PC.

With a weak signal, the PC must have been unused for the longer of the two times. A shorter in-use time therefore acts like *Away After*, but it still protects someone who is typing. Graying out those choices was turned down: it would look as if they didn't protect, and a longer *Away After* could gray out the one that is ticked.

### 18. The sign-in plug-in keeps the password
Only SYSTEM and administrators can read it. The aim: a program without administrator rights must not be able to read the password and use it to become administrator. The app only sends "please unlock". Setting or removing the password takes an administrator prompt.

**Turned down:**

- *Our own encryption:* the app would need the key without asking the user, so a program running as the user could get it too.
- *Hashing:* it can't be undone, and signing in needs the real password.
- *A secret key for the requests:* whatever the app can read, a program running as the user can read.

**What remains:** such a program can still ask for an unlock while the PC is locked. It gets no password, and it already runs in the open session.

### 19. The plug-in has its own version
It follows SemVer, separately from the app. The app knows the major and minor version it needs (`PlugInVersion.Required`) and works with that major version, from that minor version up. An update is required only when they don't fit; otherwise it is just offered in the menu. Comparing files was turned down, since every build differs. [`RELEASING.md`](./RELEASING.md) says which number to raise.

### 2. The event script is PowerShell
At a fixed path, `%APPDATA%\WanderLock\event-actions.ps1`, with the macOS app's arguments. The events are `away`, `lost`, `back`, `unlocked` and `unlocked-manually`. Where this differs from BLEUnlock:

- *The file:* BLEUnlock's is called `event`, which doesn't say what it is for. This one holds what to do for each event, all in one file.
- *`back`:* the device is close again after `away` or `lost`. BLEUnlock's script only hears about a return when the Mac is unlocked. Here unlocking is optional, and without it a script could never undo what it did when the user left. The event is named after the When Back menu. It doesn't run after a lock the app didn't make, since the script didn't hear about that lock either.
- *`unlocked-manually`:* BLEUnlock's `intruded` sounds like a break-in, but usually it is the user signing in by hand.

*Edit Event Actions…* creates a missing script, with an example that is commented out. The app doesn't create it when it first starts: PowerShell would then run for every event, only to read comments. The comments are only in English, like the event names and the commands. An existing script is never changed.

### 3. Starting with Windows
The Run key in the user's registry. Windows' own switch (Settings › Apps › Startup) is read too. It is stored in an undocumented format under `Explorer\StartupApproved\Run`, and ticking the menu entry clears it.

---

## Releases

### 11. Releases are on GitHub
The update check reads them there. Automatic checks are off until the user turns them on: whether the app contacts GitHub is the user's choice. The price is that it can't tell everyone about a security fix, so the user guide says that. The rules are in [`updates.md`](./requirements/functional/updates.md).

- *The setting has a new name,* `CheckForUpdatesAutomatically`: the first betas saved the old one as on, without the user having chosen it.
- *Marking a security fix in the release notes* needs no server or file of its own, and people read the same line. The notes are text from outside, so the app takes only the version number from them.
- *Built on GitHub, not on one PC,* so that anyone can check which source an exe came from. The workflow only makes a draft. The tag comes with publishing: building from a pushed tag would leave it on the wrong commit when a check fails.

### 13. One exe, no installer
The exe contains .NET and the sign-in plug-in, and runs from anywhere without administrator rights. *Install Unlock Support…* starts it again as administrator, to copy the plug-in to `C:\Program Files\WanderLock\` and register it.

- MSIX can't register a credential provider. An MSI would only add an entry in the list of installed apps, and another tool to the build.
- Part of WPF can't be loaded from inside the exe, so on its first run the exe unpacks itself to `%TEMP%\.net`.
- **Accepted risk:** the copy that runs as administrator starts from a folder that the user's programs can write to, as with any downloaded exe. Signing will help.

### 14. Code signing
Unsigned until the public release. The likely route is Microsoft's Trusted Signing (Artifact Signing), a monthly subscription; signatures with a timestamp stay valid after it ends. EV certificates cost far more and no longer skip SmartScreen's warnings. SignPath Foundation is free for public open-source projects.

---

## Numbers not used

4 was a correction to a document.
