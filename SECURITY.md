# Security

## Reporting a problem

WanderLock can unlock a PC, so please don't describe a security flaw in a public issue. Report it privately: on the repository's **Security** tab, choose **Report a vulnerability**. Say which version you use and how to reproduce it. Leave out passwords, Bluetooth addresses and device names.

Problems with someone's behavior can be reported in the same place: start the title with "Code of conduct". The [Code of Conduct](./CODE_OF_CONDUCT.md) says what happens then.

Only the latest release gets security fixes.

## What the app protects, and what it can't

**Your phone's signal is the key, and it can be copied.** Bluetooth advertisements are public and not encrypted. Someone nearby could record your device's address and send the same signal, or relay your phone's signal to the PC. Someone who has your phone can unlock the PC, because the app can't tell whether the phone itself is locked. Every tool that goes by signal strength has this limit.

**Your Windows password** is needed only for unlocking:

| | |
|---|---|
| Where it is | A file in `C:\Program Files\WanderLock\data` that only Windows itself (SYSTEM) and administrators can open, encrypted for this PC |
| Who can read it | Programs with administrator rights. An ordinary program running as you can't |
| What the app gets | Nothing: it only asks the sign-in plug-in to unlock |
| With a Microsoft account | The same password opens your email and files. Turn on two-step verification |
| How to delete it | **Setup › Set Password… › Remove Password**. **Remove Unlock Support…** deletes everyone's |

**The sign-in plug-in** runs on the lock screen as SYSTEM:

- Installing, updating and removing it takes an administrator prompt.
- It accepts requests only from the locked user, through a pipe that belongs to SYSTEM, and the app sends only to such a pipe.
- If anything goes wrong it does nothing, and the usual ways to sign in still work.
- It uses the password once per request and wipes it after 15 seconds at the latest.
- After one failed sign-in it refuses until the next lock, so a wrong password can't lock the account out.

**Known and accepted:**

- A program running as you can ask for an unlock while the PC is locked. It gets no password, and it already runs in your session.
- **Install Unlock Support…** runs as administrator from wherever you keep the exe, which is often a folder that other programs can change.
- Releases aren't code-signed yet, so Windows can't confirm who made the exe. Compare its SHA-256 with the one in the release notes.

The reasons behind the design are in [`docs/DECISIONS.md`](./docs/DECISIONS.md), numbers 8, 13, 15, 16 and 18. The project reviewed its own security in December 2026; nobody independent has done so yet.

## If you need more security

Untick **When Back › Unlock the PC** and don't install unlock support. The app can then only lock your PC, never open it. Windows Hello is the secure way to sign in quickly; with **Wake the Display** ticked, the screen is on when you sit down, so that Hello can recognise you.
