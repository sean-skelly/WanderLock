# Saved settings

What happens to the user's settings and devices when another version of WanderLock reads them: after an update, or after going back to an older version.

A rule's number is never changed or used again. Tests name the rule they check; "manual" means that a person checks it. More in the [README](../README.md).

**Words used here**

| | |
|---|---|
| **The file** | Where the app saves the settings, with the chosen devices |
| **Format** | A number in the file that says how to read it. It goes up only if an older version would do something unsafe with the file. A new setting alone doesn't need that, because of SET-3 |

## Updating

*As a user, I want my devices and settings to still be there after an update.*

- **SET-1:** The app must read the settings of every earlier release, and go on doing what they say.
- **SET-2:** Before the app saves over the settings of an earlier version for the first time, it must keep a copy of them. Only the latest copy is kept.
- **SET-6:** The file must say which version saved it, and which format it has. A file without a format has format 1.

## Going back to an older version

*As a user, I want to go back to an older version, and update again later, without losing anything.*

- **SET-3:** The app must keep settings that it doesn't know, and save them unchanged.
- **SET-7:** If the format is newer than the app knows, the app must not change the file and must not unlock. It must go on locking with the settings that it understands, and say that a newer version is needed.

Releases before 0.3.0 don't follow these rules: they drop what they don't know at their next save.

## A setting that the app can't understand

*As a user, I want one damaged or unknown setting to do as little harm as possible.*

- **SET-4:** If the app can't understand one setting, only that one must fall back. Its saved value must stay in the file until the user changes that setting. **Away Below** and **Back Above** count as one setting if they contradict each other, and each device in a list counts as one of its own.
- **SET-5:** If that setting is about unlocking, the app must fall back to the choice that unlocks least, not to the default. **Back Above** falls back to its default: it also decides when the app may lock again (LOCK-13), so a stronger level could keep the computer from ever locking.
