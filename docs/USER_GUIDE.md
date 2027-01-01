# User guide

For a first setup, see the [README](../README.md#set-it-up). Everything here is in the menu of the padlock icon next to the clock.

- [Where to keep the app](#where-to-keep-the-app)
- [How it decides](#how-it-decides)
- [Settings](#settings)
- [Unlocking](#unlocking)
- [Updates](#updates)
- [If something isn't right](#if-something-isnt-right)
- [If the lock screen stops working](#if-the-lock-screen-stops-working)
- [Run your own script](#run-your-own-script)
- [Files, and removing the app](#files-and-removing-the-app)

## Where to keep the app

There is no installer: the app is one file, `WanderLock.exe`. Put it in a folder where it can stay, not in Downloads. A good place is `%LOCALAPPDATA%\Programs\WanderLock`: make the folder, and move the file there.

**Start with Windows** remembers where the file is. If you move it later, start it from the new place, then turn **Setup › Start with Windows** off and on again.

To [update](#updates) the app, quit it and replace the file.

## How it decides

The first line of the menu shows your phone's signal, for example "MyPhone: -52 dBm · Present". The number is always negative, and **closer to 0 means a stronger signal**: about -50 on your desk, and -80 or less in another room. Walls, pockets, and your own body weaken it, so it is a rough guide to distance.

- **Away:** the signal stays below **Away Below** for as long as **Away After** says, or there is no signal at all for the **No-Signal Timeout**.
- **Back:** the signal is above **Back Above** again.

## Settings

| Setting | What it does | At first |
|---|---|---|
| **Devices** | The devices to watch. Click one to start or stop | None |
| **Devices › Minimum RSSI** | Hides devices with a weaker signal from the list | -70 dBm |
| **Devices › Identify Nearby Devices** | Asks nearby devices for their name and model | |
| **Away Below** | How weak the signal must be to count as away | -80 dBm |
| **Back Above** | How strong it must be to count as back | -60 dBm |
| **Away After** | How long the signal must stay weak | 15 seconds |
| **No-Signal Timeout** | How long without any signal counts as away, or **Do Not Lock** | 1 minute |

With two or more devices, **Away Below** and **Back Above** also let you choose between any device and all devices.

| When Away | | At first |
|---|---|---|
| **Lock the PC** | | On |
| **Turn Off the Display** | Also works without locking | Off |
| **Pause Media While Locked** | Continues after you unlock | Off |
| **Show a Notification** | | On |
| **Prevent Locking While PC Is in Use** | Prevents false locks while you are at the PC. When the signal gets weak, the PC still waits until nobody has used the keyboard or mouse for this long, or for as long as **Away After** says if that is longer. It isn't meant to decide how fast the PC locks after you leave, so its times are short. Turn it off if someone else could take over your PC | 15 seconds |

| When Back | | At first |
|---|---|---|
| **Wake the Display** | | On |
| **Unlock the PC** | Needs unlock support, see below | On |
| **If Locked Another Way** | What happens after Win+L, or when Windows locked the PC by itself | Unlock after you leave and come back |
| **Unlock with Devices Recognized by Name** | Anyone can give a device the same name, so this is less safe | Off |

**Setup** has **Start with Windows**, [your own script](#run-your-own-script), unlock support, the log, when the PC was last locked and unlocked, and [updates](#updates).

## Unlocking

Read [`SECURITY.md`](../SECURITY.md) first: unlocking makes your phone a key to your PC. Unlock support adds a plug-in to Windows' lock screen, so also open [If the lock screen stops working](#if-the-lock-screen-stops-working) on your phone before you install it, just in case.

1. Choose **Setup › Install Unlock Support…** and approve the administrator prompt.
2. Enter your **Windows password, not your PIN**. If you sign in with a Microsoft account, it is that account's password.
3. Lock the PC by walking away, and come back.

- **If your Windows password changes,** enter the new one under **Setup › Set Password…**.
- **To delete the stored password,** click **Remove Password** in the same window. **Remove Unlock Support…** deletes it for everyone who uses the PC.
- **A new version of the app can bring new unlock support.** The app tells you once with a notification: click it, or choose **Setup › Update Unlock Support…**, and approve the administrator prompt.
- **After a restart,** you always sign in yourself. The app only unlocks a PC that you are already signed in to.
- **The PC can unlock with nobody in front of it,** if your phone counts as back from the next room. Set **Back Above** closer to 0 to make that less likely.

## Updates

The app can tell you about a new version, but it never downloads or installs one by itself.

- **To look now,** choose **Setup › Updates › Check for Updates…**. It always shows a result.
- **To hear about new versions,** turn on **Automatically Check for Updates** in the same place. It is off at first. The app then looks when it starts and after the PC is unlocked, at most once a day. When there is a new version, you get a notification, and the menu shows **Updates (Available)**. Click the notification to do the same as **Check for Updates…**.

**While automatic checks are off, the app can't tell you about a security fix.** If you leave them off, look for updates yourself now and then.

**An important update shouldn't wait.** The app calls an update important if it fixes a security problem that your version has, or if you have a beta and the final version is out. It never offers a beta.

**What a check sends:** the app asks GitHub, and only for the latest version. The request gives the app's name, and nothing about you, your PC, your devices or your settings. GitHub also sees your PC's IP address, as every website does.

## If something isn't right

It may be a bug that is already known. Find your version on the [releases page](https://github.com/sean-skelly/WanderLock/releases), and look for "Known issues" in its notes: it says what you can do, and which version fixes the bug. **About WanderLock** shows which version you have.

### My phone isn't in the list
- Bring it closer. Weak devices are hidden; **Devices › Minimum RSSI › No Minimum** shows them all.
- Check that Bluetooth is on, on the phone and on the PC.
- It may be listed as "Apple iPhone, iPad or Mac". Choose **Identify Nearby Devices** to see its name.

### My phone is gray, with "changing address"
Most phones change their Bluetooth address all the time. Windows recognizes a phone that is paired with the PC, but not every pairing is enough for that. It can help to remove the phone from Windows' Bluetooth settings and pair it again.

If that doesn't help, click it anyway. The app then recognizes it by its name, and such a device only locks the PC unless you allow more under **When Back**.

### It locks too early, or while I'm here
- If it locks while you are reading, choose a longer time under **When Away › Prevent Locking While PC Is in Use**. The longest is 1 minute.
- Move **Away Below** further from 0, for example from -80 to -85, or choose a longer **Away After**.
- If **Setup** says "lost" next to the last lock, the phone went silent. Choose a longer **No-Signal Timeout**, or **Do Not Lock**.

### It locks too late, or not at all
- Look at the signal in the menu from where you want the PC to lock, and set **Away Below** a little closer to 0 than that number.
- The PC doesn't lock while it is in use, see **Prevent Locking While PC Is in Use**.

### It doesn't unlock
- **When Back** shows "(needs setup)" until unlock support is installed and a password is stored, and "(needs update)" when you have to choose **Setup › Update Unlock Support…**.
- After Win+L, you have to walk away and come back first. **If Locked Another Way** changes that.
- If the stored password was wrong, the app doesn't try again until the next lock. Enter the right one under **Set Password…**.
- A phone recognized by its name doesn't unlock by default.

### Edge holds back the download
Edge warns about files that few people have downloaded yet. WanderLock is new and isn't code-signed, so Edge may stop the download and wait for your decision. Until then, the file in your Downloads folder can have a name like "Unconfirmed 12345.crdownload".

1. Make sure that the file comes from [WanderLock's releases page](https://github.com/sean-skelly/WanderLock/releases).
2. Open Edge's downloads page with **Ctrl+J**, and find `WanderLock.exe`.
3. Choose **Keep** in the file's **…** menu, and then **Keep anyway**. You may have to open **Show more**, or the arrow next to **Delete**, to see it.

These names and places can differ between versions of Edge. **If a click deletes the file,** download it again and use the keyboard: **Tab** and the arrow keys move between the choices, and **Enter** picks one.

### Check your download
To check that you got the right file, open PowerShell in its folder and run the line below. The result must be the same as the SHA-256 in the release's notes.
```powershell
Get-FileHash .\WanderLock.exe
```

Versions after 0.1.0 are built on GitHub, which records the source code that each one was built from. If you have the [GitHub CLI](https://cli.github.com) and a GitHub account, you can check that too:
```powershell
gh attestation verify .\WanderLock.exe --repo sean-skelly/WanderLock
```

### Windows warns about the app, or blocks it
The app isn't code-signed yet, so Windows doesn't know who made it.

- **"Windows protected your PC":** choose **More info**, then **Run anyway**.
- **Smart App Control** blocks unsigned apps, and you can't make an exception. Don't turn it off for this app: you may have to reset Windows to turn it on again. Wait for a signed release instead.

### Something else
Choose **About WanderLock › Open Logs**. The log says why the PC was locked, or why it stayed locked. If that doesn't explain it, set **Setup › Log Detail** to **Detailed**, let it happen again, and attach that day's log to an [issue](https://github.com/sean-skelly/WanderLock/issues). The log contains no passwords, device names, or addresses, but have a look before you share it.

You can also start the app with `--dry-run`. It then only shows what it would do, without locking anything.

## If the lock screen stops working

Unlock support is a plug-in for Windows' lock screen, and it stays there after a restart. If the plug-in ever broke the lock screen, these steps would take it out again. You need one of the two ways, not both.

**Have ready:** your PIN and your Windows password, and the recovery key if your drive is encrypted (**Settings › Privacy & security › Device encryption**, or BitLocker). For a Microsoft account, the key is usually at [aka.ms/myrecoverykey](https://aka.ms/myrecoverykey).

### Open the recovery menu

On the lock or sign-in screen, hold **Shift** and choose **Power › Restart**. Keep holding Shift until a blue menu appears.

If you can't use that screen at all, hold the PC's power button until it turns off, and turn it on again. When the Windows logo appears, turn it off the same way, and do that once more. The next start shows **Automatic Repair**; choose **Advanced options** there.

### Way 1: in Safe Mode

Windows doesn't use the plug-in in Safe Mode.

1. Choose **Troubleshoot › Advanced options › Startup Settings › Restart**, then press **4**.
2. Sign in. If your PIN doesn't work there, use your password.
3. Press Win+R, type `powershell`, press **Ctrl+Shift+Enter**, and approve the prompt.
4. Run this line. It shows nothing if it worked:
   ```powershell
   Remove-Item 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{BE90E997-BF1B-434F-B174-792A82582517}' -Recurse
   ```
5. Restart the PC.

### Way 2: without signing in

1. Choose **Troubleshoot › Advanced options › Command Prompt**. That isn't the "Safe Mode with Command Prompt" in the Startup Settings, where you have to sign in.
2. Type this line. It shows nothing if it worked. If it can't find the path, try `D:` or `E:` instead of `C:`.
   ```bat
   ren "C:\Program Files\WanderLock\WanderLock.CredentialProvider.dll" off.dll
   ```
3. Type `exit`, and choose **Continue**.

### Afterwards

Windows starts without the plug-in, and **When Back › Unlock the PC** says "(needs setup)".

- Choose **Setup › Remove Unlock Support…** to delete the rest, with the stored password.
- After way 2, also delete `off.dll` in `C:\Program Files\WanderLock`. The app leaves it there.
- Please [report it](https://github.com/sean-skelly/WanderLock/issues), with that day's log from **About WanderLock › Open Logs**.

## Run your own script

The app can run your own PowerShell script when it locks the PC, when you come back, and so on. Choose **Setup › Edit Event Actions…** to open the script in Notepad. The first time, the app creates it with an example that is switched off, so nothing happens until you change it.

The script is `%APPDATA%\WanderLock\event-actions.ps1`. The app runs it, hidden, each time one of these things happens:

| `$args[0]` | What happened |
|---|---|
| `away` | You walked away, and the app locked the PC or turned off the display |
| `lost` | The same, because the signal was lost |
| `back` | Your device is close again after `away` or `lost`. The PC may still be locked |
| `unlocked` | The app unlocked the PC. `back` comes first |
| `unlocked-manually` | Someone unlocked the PC by hand while **Unlock the PC** was on. That can be you |

`back` works without unlock support, and runs once for each time you were away. If you sign in by hand before your phone is close enough, it comes after that. **It only means that the device is near, not who has it or that you are at the PC.** So use it for things like the lights, not for anything that should stay closed to others.

| Argument | Value, or empty if there is none |
|---|---|
| `$args[1]` | The strongest signal among your devices |
| `$args[2]` | The device's name |
| `$args[3]` | Its address |
| `$args[4]` | Its signal |

This is the example. It writes each event to `events.txt`, in the same folder as the script:

```powershell
$list = "$PSScriptRoot\events.txt"
$time = Get-Date -Format s

switch ($args[0]) {
    'away'              { Add-Content $list "$time Walked away with $($args[2])" }
    'lost'              { Add-Content $list "$time Lost the signal of $($args[2])" }
    'back'              { Add-Content $list "$time Came back with $($args[2])" }
    'unlocked'          { Add-Content $list "$time The app unlocked the PC with $($args[2])" }
    'unlocked-manually' { Add-Content $list "$time Someone unlocked the PC by hand" }
}
```

To try it, delete the line with `<#` and the line with `#>` in the script, and save it. Walk away, come back, and open `events.txt`. You can leave out the events you don't need.

## Files, and removing the app

| What | Where |
|---|---|
| Settings and your script | `%APPDATA%\WanderLock` |
| Logs, kept for 31 days | `%LOCALAPPDATA%\WanderLock\logs` |
| Unlock support, with the stored password | `C:\Program Files\WanderLock` |

To remove the app:

1. Choose **Setup › Remove Unlock Support…**, if you installed it.
2. Turn off **Setup › Start with Windows**.
3. Choose **Quit WanderLock**, and delete the exe.
4. Delete the folders `%APPDATA%\WanderLock` and `%LOCALAPPDATA%\WanderLock`.
