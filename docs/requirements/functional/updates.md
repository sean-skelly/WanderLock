# App updates and version numbers

How people hear about a new version of WanderLock, and what its number tells them. How a release is made is in [`RELEASING.md`](../../RELEASING.md).

These rules apply from 0.1.0 on. The first betas, up to 0.1.0-beta.2, had no update checks.

A rule's number is never changed or used again. Tests name the rule they check; "manual" means that a person checks it.

---

## Checking

*As a user, I want to decide whether the app looks for new versions.*

- **UPD-1:** Automatic checks must be off until the user turns them on. The app must not ask about them at the first start.
- **UPD-2:** The switch must be in the menu: **Setup › Updates › Automatically Check for Updates**.
- **UPD-3:** **Check for Updates…**, in the same place, must work at any time, whether or not automatic checks are on. It must always show a result: a newer version, no newer version, or that the check failed.
- **UPD-4:** Automatic checks must run when the app starts and after the PC is unlocked, but at most once a day. A failed check must show nothing. It doesn't count as that day's check, so the app may try again after the next unlock.

## Hearing about a new version

*As a user, I want to hear about a new version, and install it myself when it suits me.*

- **UPD-5:** The app must offer only a version that is newer than its own.
- **UPD-6:** The app must never offer a beta, not even to someone who already has one. Beta users are told about the next beta directly.
- **UPD-7:** When an automatic check finds a new version, the app must show a notification and mark **Updates** in the menu. It must not repeat the notification until it is started again.
- **UPD-8:** The app must not download or install anything by itself. It opens the download or the release's page only when the user chooses that.
- **UPD-9:** The app must open only links that lead to GitHub over HTTPS.
- **UPD-25:** Clicking the notification about a new version must do the same as **Check for Updates…**. It asks GitHub again, because the notification can be days old.
- **UPD-26:** The notification must go away when the app quits, because only the running app can answer a click. If one is left from an earlier run, the app must remove it when it starts.

## Important updates

*As a user, I want to know when an update shouldn't wait.*

- **UPD-10:** An update must be marked as important if the user's version has a security problem that the update fixes. This also applies if the fix came in a version that the user skipped.
- **UPD-11:** A final release must be marked as important for everyone who has an older beta. A beta is older than the final release with the same number: 0.1.0-beta.2 is older than 0.1.0.
- **UPD-12:** The notification, the menu and the result of **Check for Updates…** must all say that an update is important.
- **UPD-13:** An important update must get its own notification, even if the app has already shown one for an ordinary update since it started.
- **UPD-14:** **About** must show a beta's full version, such as 0.1.0-beta.2, so that it can be told apart from the final release.

## Privacy

*As a user, I want to know what a check gives away.*

- **UPD-15:** The app must ask only GitHub, and only for the latest release. It must send nothing about the user, the PC, the devices or the settings. The request gives the app's name. GitHub also sees the PC's IP address, as every website does.
- **UPD-16:** The [user guide](../../USER_GUIDE.md) must say what a check sends, and that the app can't tell anyone about a security fix while automatic checks are off. (manual)

## Version numbers

*As a user, I want the number to tell me what to expect.*

- **UPD-17:** A version must have three numbers. When one goes up, the ones after it go back to 0. (manual)

  | Goes up | Example | What it means for the user |
  |---|---|---|
  | First | 1.4.2 to 2.0.0 | You have to do something, such as install unlock support again |
  | Second | 1.4.2 to 1.5.0 | There is something new, or there are small fixes that could wait |
  | Third | 1.4.2 to 1.4.3 | Only fixes that shouldn't wait |

- **UPD-18:** Every release must have a higher number than the one before it. (manual)
- **UPD-19:** A beta must have a higher number than the last release, followed by `-beta.` and a count: 0.1.0-beta.2. (manual)

The app doesn't follow [SemVer](https://semver.org), which is meant for libraries that other programs build on. Only the sign-in plug-in does, because the app and the plug-in have to understand each other.

## Marking a release as important

*As the maintainer, I want to mark a security fix so that both people and the app understand it.*

The mark is a line in the release notes on GitHub:

> **Important if you have a version before 0.1.2.**

- **UPD-20:** If a release fixes a security problem in the app or in the sign-in plug-in, its notes must start with this line, with the release's own number. (manual)
- **UPD-21:** Every later release must keep the line and its number, until another security fix puts a higher number in it. One line is enough: whoever has a version before the older fix also has one before the newer fix. Betas can leave it out, because the app never reads their notes. (manual)
- **UPD-22:** The app must compare its own version with the number in the line:

  | The notes have | The update is |
  |---|---|
  | The line, and the user's version is older than its number | Important |
  | The line, and the user's version is the same or newer | Ordinary |
  | No such line | Ordinary |
  | The line without a number that the app can read | Important for everyone: a false alarm is better than a missed security fix |
  | Several such lines | Important if any of them makes it so |

  UPD-11 still applies in every case.
- **UPD-23:** The line must stand on its own, in English, with exactly these words and all three numbers. Bold type, capitals, spaces around it and the period at the end make no difference.
- **UPD-24:** The app must use nothing else from the notes, and must not show their text. What it says about an update is its own text, in the user's language.

If the words are misspelled, the app sees no line at all. The notes can still be corrected after publishing, and the next check then reads the corrected line.

## Unlock support

*As a user who unlocks the PC with the phone, I want to know when unlock support needs an update too.*

A new version of the app can bring a new sign-in plug-in. The app can't replace the installed one by itself: that needs administrator rights, so the user has to choose **Update Unlock Support…**.

- **UPD-27:** If the app has a newer plug-in than the installed one, it must show a notification when it starts, but only once for each version of the plug-in. The notification must say if unlocking doesn't work until the update. The menu entry must stay until then.
- **UPD-28:** Clicking this notification must do the same as **Setup › Update Unlock Support…**, unless there is nothing left to update.

UPD-26 applies to this notification too. It doesn't depend on automatic checks, because the app compares only what is on the PC.
