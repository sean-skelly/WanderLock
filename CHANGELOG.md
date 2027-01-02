# Changelog

What is new in each version of WanderLock, for the people who use it. The newest version comes first.

## Unreleased

### Improved

- **The log says more about what went wrong.** If installing or removing unlock support or setting the password fails, it now has the error's number and the step that failed. It also tells when your own script ends with an error, and why Windows refused to unlock the PC, for example because the account is locked. For that last part, choose **Update Unlock Support…**.
- **Your devices and settings survive going back to an older version.** From this version on, the app keeps settings that it doesn't know, so they are still there when you update again. Going back to 0.2.0 or older can still lose what is new. Before an update changes your settings for the first time, the app keeps a copy of them, called `settings.previous.json`, in `%APPDATA%\WanderLock`.
- **The log tells you more about a lock that came, or didn't.** It now says why the PC stays open although your phone is away, and why it stays locked although your phone is close. With each lock and return, it also shows the last two minutes of signal.
- **Uses less memory after you have opened the About window.** Until now, opening it once could take about 40 MB more than needed, until you quit the app.
- **The log shows when the app couldn't keep watch.** It now says when the app stood still without a sleep that Windows announced, and when someone switched user or connected by Remote Desktop.
- **Uses less processor time while your phone is near the PC.** While the menu is closed, the app now listens only to devices from your phone's maker, once it knows that it hears your phone that way. When you open the menu, devices from other makers can take a few seconds to appear in the list.
- **The log is safer to share.** Error messages from Windows can name your account, your computer or a folder on your network. The app now takes these out before it writes them to the log, and more forms of Bluetooth addresses too.

### Fixed

- **One damaged setting no longer costs you all the others.** Until now, the app then started with its defaults and without your devices. Now only that setting falls back. If it is about unlocking, the app unlocks less instead of more until you choose again.
- **Your own script gets the signal strength as a number in every language.** With Windows set to Swedish, Norwegian or Finnish formats, for example, it got a minus sign that PowerShell can't read, so comparing the signal failed.
- **The log of a dry run no longer claims that the display was woken.** With `--dry-run`, it now says that the app would have done it.
- **A damaged choice between any device and all devices falls back too.** Before, **Away Below** then counted you as away as soon as one of your devices was, although the default is all of them.
- **Locks the PC also if you leave right after it wakes up, or while Bluetooth doesn't work.** Until now, the app then waited until your phone had been close again, so the PC could stay open for as long as you were away. Now it locks once it can listen again, if nobody is using the PC.
- **With "any device", the PC no longer locks a second time without reason.** If one of your devices was away and you had signed in by hand, a short pause in the signal of another one could lock the PC again while nobody was using it.
- **The screen goes dark only once the PC is really locked.** With both **Lock the PC** and **Turn Off the Display** on, it went dark even if Windows accepted the lock and then didn't carry it out, so an open PC looked locked. If you are back before the PC is locked, the screen now stays on.

## 0.2.0 (2027-01-01)

### New

- **You can check where the app comes from.** It is now built on GitHub, which records the source code that each version was built from. The [user guide](https://github.com/sean-skelly/WanderLock/blob/main/docs/USER_GUIDE.md#check-your-download) shows how to check your download.
- **Your own script can react when you come back.** It runs with `back` when your phone is close again after the app locked the PC or turned off the display, even without unlock support. See [Run your own script](https://github.com/sean-skelly/WanderLock/blob/main/docs/USER_GUIDE.md#run-your-own-script).
- **Your own script is easier to start with.** **Setup › Edit Event Actions…** opens it in Notepad. If you have none yet, the app creates it, with an example that you can switch on.
- **The app tells you when unlock support needs an update.** A new version of the app can bring one, and until now only an entry in the **Setup** menu said so. You get one notification for each update, and a click on it starts the update.

### Improved

- **Knows more Macs by name,** such as the MacBook Neo.

### Fixed

- **Keeps working after Bluetooth was turned off on the PC.** Until now, the app didn't notice, and when Bluetooth was back on, it couldn't find your phone again until you restarted it. Now it says that Bluetooth is off, and carries on by itself once it is back.
- **Leaves you alone while you work, also after the PC has slept.** Until now, after a sleep the app could lock the PC while you were using it, if your phone's signal got weak. Only restarting the PC helped.
- **Makes sure that the PC really is locked.** Windows can accept a lock and then not carry it out. WanderLock now notices this within a few seconds and tries again; before, it counted the PC as locked.
- **Unlocks the PC when you come back, also if Windows locked it after you had left.** Until now, the PC stayed locked if you had set the app not to lock without a signal, or only to turn off the display. After Win+L, you still have to walk away and come back first.
- **A click on the notification about a new version now shows the update,** as **Check for Updates…** does. Before, it did nothing.

**Behind the scenes:** improvements to the code, tests and tools that don't change how you use the app.

## 0.1.0 (2026-12-30)

The first public release. It is an early version that has been tried with an iPhone, on Windows 11.

- **Locks your PC when you walk away with your phone.** It goes by the strength of the phone's Bluetooth signal, and the phone needs no app. Android phones and other Bluetooth devices may work too, but haven't been tried.
- **Leaves you alone while you work:** the PC doesn't lock while you are using it, even if the signal gets weak.
- **Does more when you leave, if you want:** it can turn off the display, pause your media until you are back, and show a notification.
- **Wakes the display when you come back.**
- **Can unlock the PC too.** This is optional, and has to be set up first. It makes your phone a key to your PC, so read [Is it safe?](https://github.com/sean-skelly/WanderLock#is-it-safe) before you turn it on.
- **Can run your own PowerShell script** when it locks or unlocks the PC.
- **Can tell you about new versions,** and says when one is important. Automatic checks are off until you turn them on under **Setup › Updates**, and nothing is installed by itself.
- **Stays next to the clock,** with every setting in its menu, in eight languages. Most of the translations are drafts.

The [user guide](https://github.com/sean-skelly/WanderLock/blob/main/docs/USER_GUIDE.md) explains the settings, and what to do if something isn't right.
