# WanderLock

**Auto lock and unlock for your computer: it locks when you walk away with your phone, and unlocks when you come back.**

WanderLock works with your phone or another Bluetooth device, and judges how near it is by the strength of its signal. The phone needs no app. Think of Dynamic Lock for Windows, but it can unlock too, or Auto Unlock for macOS, but without the watch.

**Based on [BLEUnlock](https://github.com/Skyearn/BLEUnlock) for macOS.** WanderLock is a separate project that brings the idea to other systems: Windows today, and later a Mac app of its own.

<img src="./docs/images/menu.png" width="540" alt="The WanderLock menu. The first line says that MyPhone is present. When Away is open, with Lock the PC and Show a Notification ticked.">

## What it does

- **Locks your PC when you leave.** It can also turn off the display, pause your media, or [run your own script](./docs/USER_GUIDE.md#run-your-own-script).
- **Wakes the display when you return,** and unlocks the PC if you set that up. Unlocking is optional.
- **Stays out of the way.** It is an icon next to the clock, with every setting in its menu.
- **Leaves you alone while you work.** The PC doesn't lock while you are using it, even if the signal gets weak.
- **Speaks eight languages:** English, Chinese (Simplified), Danish, German, Japanese, Norwegian, Swedish, and Turkish.

## Download

**[Download the latest version](https://github.com/sean-skelly/WanderLock/releases/latest):** the file is `WanderLock.exe`, under **Assets**. There is no installer. If Edge stops the download, see [how to keep it](./docs/USER_GUIDE.md#edge-holds-back-the-download).

This is an early version. It has been tried with an iPhone, on Windows 11. Android phones, watches, and tags may work, but haven't been tried.

You need a PC with Windows 11 and Bluetooth LE. Windows 10 (version 2004 or later) may work too, but hasn't been tried.

## Set it up

1. **Pair your phone** with the PC in Windows' Bluetooth settings.
2. **Move `WanderLock.exe` to a [folder where it can stay](./docs/USER_GUIDE.md#where-to-keep-the-app),** start it, and click its padlock icon next to the clock. Windows may hide the icon behind the **^** arrow.
3. **Open Devices and click your phone.**
4. **Walk away with it.** The PC locks shortly after.

To unlock automatically as well, choose **Setup › Install Unlock Support…**. If the PC locks too early or too late, or something else isn't right, see the [user guide](./docs/USER_GUIDE.md).

## Is it safe?

**Locking is.** The app can lock your PC, but that never gives anyone access.

**Unlocking is a trade-off:**

- Someone who has your phone, or copies its Bluetooth signal, can unlock your PC.
- Your Windows password is stored on the PC. Only Windows itself and administrators can read it.

If that is too much risk, use the app for locking only, and sign in with Windows Hello. [`SECURITY.md`](./SECURITY.md) has the details, and says how to report a problem privately.

The app isn't code-signed yet, so [Windows may warn about it or block it](./docs/USER_GUIDE.md#windows-warns-about-the-app-or-blocks-it).

## Help and contributing

- **Something doesn't work, or you have an idea?** Look in the [user guide](./docs/USER_GUIDE.md) first, then open an [issue](https://github.com/sean-skelly/WanderLock/issues).
- **Do you speak one of the languages?** Most translations are drafts that nobody has checked yet. If a text is wrong or sounds odd, open an issue and suggest a better one.
- **Do you have a fix for the code?** Describe it in an issue. For now, only the maintainer opens pull requests. [`CONTRIBUTING.md`](./CONTRIBUTING.md) says how to build the app, and how changes are made.
- **Coming from the Mac app?** See [what is different](./docs/FEATURE_COMPARISON.md).

## License and credits

WanderLock is available under the [MIT License](./LICENSE). It builds on the work of others:

- [Takeshi Sone](https://github.com/ts1) wrote BLEUnlock for macOS, and [Skyearn](https://github.com/Skyearn/BLEUnlock) continues it. The locking rules come from there.
- Some of the translations come from there too, by [peiit](https://github.com/peiit) (Chinese), [cyberclaus](https://github.com/cyberclaus) (Danish, German, Norwegian, and Swedish), and [alonewolfx2](https://github.com/alonewolfx2) (Turkish), with fixes by [tokfrans03](https://github.com/tokfrans03).
- The padlock icons are based on Google's Material icons, under the Apache License 2.0.
- The names of newer Apple devices come from [AppleDB](https://github.com/littlebyteorg/appledb), under the MIT License.
- The app includes [.NET](https://github.com/dotnet) and the [.NET Community Toolkit](https://github.com/CommunityToolkit/dotnet), under the MIT License, and a few Microsoft files under Microsoft's own terms.

The license texts are in [`THIRD-PARTY-NOTICES.txt`](./THIRD-PARTY-NOTICES.txt), and in the app under **About › Third-Party Notices**.
