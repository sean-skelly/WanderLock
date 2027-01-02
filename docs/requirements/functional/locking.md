# Locking

When WanderLock must lock the computer, and when it must not. Unlocking, pausing media and the user's script are areas of their own.

A rule's number is never changed or used again. Tests name the rule they check; "manual" means that a person checks it. More in the [README](../README.md).

**Words used here**

| | |
|---|---|
| **The signal** | The strength of a chosen device's signal, smoothed so that a single odd reading doesn't count |
| **Weak** | Weaker than **Away Below** |
| **Close** | At **Back Above** or stronger, for more than a moment |
| **Away** | Weak for long enough (LOCK-2), or lost (LOCK-4) |
| **Unused** | Nobody has touched the keyboard or mouse |

---

## Leaving

*As a user, I want the computer to lock when I walk away with my phone, so that nobody else can use it.*

- **LOCK-1:** While **Lock the PC** is on, the app must lock the computer once the user's device is away. It is on at first.
- **LOCK-2:** A device must count as away once its signal has been weak for as long as **Away After** says. If the signal gets better in between, the time starts again. At first this is below -80 dBm for 15 seconds.
- **LOCK-3:** Pauses between weak readings must count toward that time, because a distant phone is heard only now and then. A weak reading with nothing after it isn't enough; then LOCK-4 decides.
- **LOCK-4:** A device must count as lost, and so as away, after the **No-Signal Timeout** without any reading. That is 1 minute at first. With **Do Not Lock**, a lost signal must never lock the computer.
- **LOCK-5:** This must also apply to a device that hasn't been heard at all since the app started or since it was chosen.
- **LOCK-6:** With two or more devices, the app must lock only when all of them are away, unless the user chose "any device". Then one is enough, even if another is close.
- **LOCK-7:** Without a chosen device, the app must never lock the computer.

## Staying

*As a user, I want to keep working when my phone's signal is weak.*

- **LOCK-8:** While **Prevent Locking While PC Is in Use** is on, the app must not lock until the computer has been unused for the time chosen there, and for **Away After** if that is longer. If the signal is lost, it must also have been unused for the **No-Signal Timeout**. The setting is on at first.
- **LOCK-9:** With the first settings, this protection must not make the lock any later for someone who has left. Both times are 15 seconds.
- **LOCK-10:** The longest time to choose there must be 1 minute, because it isn't meant to decide how fast the computer locks.
- **LOCK-11:** A lock that waits for this must still come as soon as the computer has been unused for long enough and the device is weak or lost. A signal in between, neither weak nor close, must not call it off.
- **LOCK-12:** If the device is close again before the lock, the app must not lock.

## Locking once, and for real

*As a user, I want to rely on it: when the app says that the computer is locked, it is.*

- **LOCK-13:** The app must lock once for each time the user leaves. After someone signs in by hand without the device, it must not lock again until the device has been close and left again. Otherwise nobody could use the computer without the phone.
- **LOCK-14:** If the system refuses the lock, or accepts it and the computer stays open, the app must try again until it works, the device is close, or the user turns **Lock the PC** off.
- **LOCK-15:** The app must not say that the computer is locked when it isn't. If a lock came to nothing, the notification and the last lock in the menu must be taken back.
- **LOCK-30:** An error in a part that isn't needed for locking must not stop the locking. Such parts are the icon, notifications, media, the script, the log, and saving the settings.
- **LOCK-16:** If the computer is already locked when the user leaves, the app must do nothing.

## The display

*As a user, I want the display off while I'm away.*

- **LOCK-17:** While **Turn Off the Display** is on, the app must turn the display off when it would lock: once the computer is really locked, or instead of the lock if **Lock the PC** is off. It is off at first.
- **LOCK-18:** If the lock failed, the display must stay on. A dark display would make an open computer look locked.
- **LOCK-32:** If the user is back before the lock is confirmed, with the device or by signing in, the display must stay on.
- **LOCK-19:** If the app only turned the display off, it must turn it on again when the device is close, if **Wake the Display** is on.

## Changing the settings while away

*As a user, I want a change to do what I expect, right away.*

- **LOCK-20:** If **Lock the PC** is turned on while the device is away, the app must lock about a second later, not under the click. LOCK-8 still applies.
- **LOCK-21:** If **Lock the PC** and **Turn Off the Display** are both off, a lock that still waits must be called off.

## Sleep, and Bluetooth problems

*As a user, I don't want a lock only because the app couldn't listen.*

- **LOCK-22:** While the computer sleeps or Bluetooth doesn't work, the app must not lock, and must call off a lock that waits.
- **LOCK-23:** Once the app can listen again, a device that is away must lock the computer, even if it hasn't been close since. The times start again at that moment, so a device that isn't heard at all counts as lost after the **No-Signal Timeout**. LOCK-8 still applies. If the app had already locked for this absence, LOCK-13 applies too.
- **LOCK-31:** If the user locked the computer without the app, for example with Win+L, a sleep or a Bluetooth problem must not count as going away and coming back. Otherwise the app could unlock it while the user is still there.
- **LOCK-24:** The app must listen again by itself once Bluetooth works.
- **LOCK-25:** When Bluetooth stops working, the menu must say so. The first time after each start of the app, a notification must say so too.

## Telling the user

*As a user, I want to know why the computer locked.*

- **LOCK-26:** While **Show a Notification** is on, each lock must show a notification that says whether the device was away or its signal was lost. It must go away when the device is close again. The same applies when only the display was turned off. It is on at first.
- **LOCK-27:** **Setup** must show when and why the app last locked the computer, also after the user is back.
- **LOCK-28:** With `--dry-run`, the app must never lock the computer or turn off the display. It must say what it would have done.

## On Windows

- **LOCK-29:** Windows only starts a lock when it accepts one. If it doesn't report the lock within 5 seconds, the app must ask it whether the computer is locked, and go on with LOCK-14 if not.
