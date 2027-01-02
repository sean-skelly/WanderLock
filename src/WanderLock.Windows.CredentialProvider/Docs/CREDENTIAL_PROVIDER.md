# Sign-in Plug-in (Credential Provider)

The plug-in that lets the tray app unlock the PC: how it is built, what it does on the lock screen, how it is installed, and how to try it safely. For the app's side (when it decides to unlock), see [`ARCHITECTURE.md`](../../../docs/ARCHITECTURE.md) § From return to unlock; for why it is built this way, [`DECISIONS.md`](../../../docs/DECISIONS.md) 8, 13, 18 and 19; for the risks, [`SECURITY.md`](../../../SECURITY.md).

---

## Code

```
src/WanderLock.Windows.CredentialProvider/Lib/   a Native AOT DLL (WanderLock.CredentialProvider.dll) loaded by the lock screen (LogonUI.exe)
  Interop/          COM interfaces and types from credentialprovider.h, written by hand
  Protocol/         the pipe message, shared with the tray app
  PasswordVault, MachineSecret      the stored passwords, and their encryption for this PC
  Exports, WanderLockCredentialProvider, PendingPassword, LockedUser, SignedInUser, TimeLimit, KerbUnlockLogon
```

The plug-in has no package references and no reflection, so Native AOT can compile it; it runs as SYSTEM inside LogonUI, so every COM method and entry point catches everything and fails closed with an HRESULT. COM goes through source-generated wrappers (`[GeneratedComInterface]`, `[GeneratedComClass]`, `StrategyBasedComWrappers`).

**No hanging.** LogonUI calls the plug-in on its own thread, so the two Windows lookups made there (who is signed in, and the id of the sign-in package) get 2 seconds each (`TimeLimit`); after that the plug-in does nothing. What no code of ours can catch is a native crash, such as memory corruption: it ends LogonUI. That is why a Debug build registers the plug-in only until the next restart (see Installing).

Its tests are in `../Test`. One of them loads the published native DLL, as the lock screen would; it is skipped until the plug-in has been published (needs the Visual Studio C++ build tools):

```bash
dotnet publish src/WanderLock.Windows.CredentialProvider/Lib -c Release -r win-x64
```

## On the lock screen

The plug-in is the other end of the app's `IUnlockRequester`. It takes part only while the session is locked, and only for the user signed in to it (`SignedInUser` asks Windows who that is), however many accounts the lock screen lists. Windows reports a locked session as `CPUS_UNLOCK_WORKSTATION` or, since Windows 10 (usually with fast user switching on), as `CPUS_LOGON`, which is also the sign-in after a restart. So in `CPUS_LOGON` it does nothing unless someone is signed in. If Windows can't say who is, it still accepts the only user listed in `CPUS_UNLOCK_WORKSTATION`, and otherwise does nothing:

1. Once advised, `WanderLockCredentialProvider` opens the pipe `WanderLock.Unlock.<session>` (`UnlockPipeServer`): owned by SYSTEM, open to SYSTEM and the locked user only, first instance only (a pipe someone else created first makes it give up), and that one instance is kept and reused for every connection so the name is never free. Each caller is identified (`RunAsClient`) and must be the locked user.
2. The app's `PipeUnlockRequester` connects at identification level, checks that the pipe's owner is SYSTEM (so no other program of the user can pretend to be the plug-in), and sends the `UnlockProtocol` message, "please unlock", which holds no password; the reply is one byte, and after a failed sign-in also the two status numbers that Windows gave for it. The app logs them with the reason (`SignInError`).
3. The provider reads the locked user's password from the `PasswordVault`; if there is none it replies `NoPassword`. It holds it for 15 s in `PendingPassword` (a timer wipes it if LogonUI never takes it); the provider tells LogonUI the credentials changed and offers one credential with automatic sign-in.
4. `WanderLockCredential.GetSerialization` packs a `KERB_INTERACTIVE_UNLOCK_LOGON` (`KerbUnlockLogon`) for the Negotiate package (`LsaAuthentication`), with the message type that goes with the scenario (`KerbWorkstationUnlockLogon`, or `KerbInteractiveLogon` in `CPUS_LOGON`); the password is used once and wiped. A failed sign-in removes the credential again, and the provider replies `PasswordRejected` to every later request during that lock.

## Installing

**Install Unlock Support…** restarts the app elevated with `--install-unlock-support`; `UnlockSupportInstaller` writes the native DLL (embedded in the release exe, `BundledUnlockSupport`, or in a Debug build the `native\` folder; the switch takes no path) to `C:\Program Files\WanderLock\` and registers it under HKLM (COM class and credential provider). It refuses the plug-in's .NET build, which must never reach the lock screen. `--uninstall-unlock-support` undoes it, and deletes every user's stored password.

**The password** (DECISIONS.md 18). `PasswordVault` keeps one file per user, `C:\Program Files\WanderLock\data\<SID>.bin`: only SYSTEM and Administrators have access, Administrators own it, and DPAPI encrypts it for this PC. A program without administrator rights can see that there is one, but can't open it. Writing takes an elevated copy of the app: the install asks for the password if none is stored, and **Set Password…** runs `--set-password`, whose dialog can also remove the user's own password. Neither takes a user or a password on the command line: the user is the one signed in to the Windows session, and the password is typed into the elevated copy's own window.

**Until the next restart, or for good.** A release build's registration lasts. A Debug build's keys are volatile: Windows keeps them in memory only, so after a restart it no longer knows the plug-in, and the sign-in screen is the normal one even if the plug-in broke the lock screen. The DLL and the stored passwords stay in Program Files (**Remove Unlock Support…** still shows while your password is stored, and deletes everyone's); **Install Unlock Support…** registers it again. Use **Restart**, not Shut down: with Fast Startup on, a shutdown can keep the keys.

**Updating.** A new exe carries a new plug-in, but the one already in Program Files stays until it is installed again. The plug-in has its own SemVer version, stamped in the DLL (`Version` in its `.csproj`, DECISIONS.md 19), and the app knows the major and minor version it needs (`PlugInVersion.Required`):

| Installed plug-in | What the menu shows |
|---|---|
| Works, and is as new as the carried one | Nothing |
| Works, but the exe carries a newer one | **Setup › Update Unlock Support…**, above **Remove Unlock Support…**. Optional |
| Another major version, or an older minor version than the app needs | The same entry, and **When Back** says **Unlock the PC (needs update)**, in grey, as if the plug-in weren't installed. **Set Password…** is hidden, and the app doesn't ask the plug-in to unlock |

In both cases a notification says so when the app starts, once for each version of the plug-in (`UnlockSupportUpdate`).

Updating runs the same install, which replaces the DLL. A Debug build also offers another build of the same version, compared by SHA-256, for work on the plug-in; for users that would be an update without a change, since any two builds differ. The installed DLL is read again only when its size or time changes. Its product version in the file properties ends with the commit it was built from. `RELEASING.md` says which number to raise.

## Testing unlock in a VM

Real unlock goes through the plug-in on the lock screen, so try it in a virtual machine with a snapshot first (Smart App Control off there), or directly on a PC as described below. In the VM:

1. Give the VM a second administrator account with a password: a way back in, and a test that the plug-in picks the signed-in user when several are listed.
2. Install the .NET 11 Desktop Runtime in the VM and copy in the **Debug** build folder (`src\WanderLock.Wpf\Lib\bin\Debug\net11.0-windows10.0.19041.0\`), with the published plug-in (the `dotnet publish` command under Code) in a `native\` folder inside it. The release exe won't do: it ignores `--live` together with `--simulate`, since Simulated Phone is always close and would unlock the PC whenever it is locked.
3. Start it with `dotnet exec WanderLock.dll --simulate --live`. `--live` locks and unlocks for real for this run only; monitor **Simulated Phone**, never Simulated Tag (it is below the lock threshold and would lock again at once).
4. **Setup › Install Unlock Support…** (one UAC prompt), which also asks for the password: the VM account's.
5. Choose **When Back › If Locked Another Way › Unlock When the Screen Wakes**, then press Win+L. Wait until the display turns off by itself, then press a key: with Simulated Phone close, the PC should unlock within seconds. The display has to go off first, since only someone waking it counts. (By default these locks wait for the device to go away and come back, which Simulated Phone never does.)
6. If it stays locked, sign in and check that **When Back › Unlock the PC** doesn't say "(needs setup)". With simulated devices the app writes no log. With a real phone (start the app without switches), **About › Open Logs** says why, for example that the plug-in didn't answer.

### Directly on a PC

A Debug build's registration ends at the next restart, so a broken lock screen costs a restart and any unsaved work. First:

1. Check that a restart really clears such a key on that PC. In an elevated PowerShell, run `[Microsoft.Win32.Registry]::LocalMachine.CreateSubKey('SOFTWARE\WanderLockRestartCheck', $true, 'Volatile')`, choose **Restart**, then run `Test-Path HKLM:\SOFTWARE\WanderLockRestartCheck`. If it says `True`, don't install the plug-in there.
2. Leave **Settings › Accounts › Sign-in options** as it is. The setting that allows only Windows Hello sign-in for Microsoft accounts didn't stop the plug-in, although it signs in with a password (tried on 2026-12-29, Windows 11).
3. Start with a throwaway local account: a standard one, with a made-up password, so that no real password is involved. Set a wrong password once too: it must be tried only once per lock.
4. Save your work, then follow steps 2 to 6 above in that account, preferably with a real phone instead of the simulated one, for the log. Turning the phone's Bluetooth off in its Settings app and on again can stand in for walking away. Install the plug-in again after each restart.
5. Then your own account, if the test account worked. Afterwards delete the test account's stored password (**Set Password…** › **Remove Password** there, or **Remove Unlock Support…** for everyone's).

### Undoing it

**Remove Unlock Support…**, or `--uninstall-unlock-support` from an elevated prompt. The install switch takes no path: only the plug-in inside the exe (or, in a Debug build, the one in `native\`) can be installed.
