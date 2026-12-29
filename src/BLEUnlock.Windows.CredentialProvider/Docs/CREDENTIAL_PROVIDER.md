# Sign-in Plug-in (Credential Provider)

The plug-in that lets the tray app unlock the PC: how it is built, what it does on the lock screen, how it is installed, and how to try it safely in a virtual machine. For the app's side (when it decides to unlock), see [`ARCHITECTURE.md`](../../../docs/ARCHITECTURE.md) § From return to unlock; for why it exists and its security review, [`PLAN.md`](../../../docs/PLAN.md) §4 Risk 1, §6 decision 13 and §7. What users should know about the risks is in the [README's Security Notice](../../../README.md#-security-notice).

---

## Code

```
src/BLEUnlock.Windows.CredentialProvider/Lib/   a Native AOT DLL (BLEUnlockWin.CredentialProvider.dll) loaded by the lock screen (LogonUI.exe)
  Interop/          COM interfaces and types from credentialprovider.h, written by hand
  Protocol/         the pipe message, shared with the tray app
  Exports, BleUnlockCredentialProvider, PendingPassword, LockedUser, SignedInUser, TimeLimit, KerbUnlockLogon
```

The plug-in has no package references and no reflection, so Native AOT can compile it; it runs as SYSTEM inside LogonUI, so every COM method and entry point catches everything and fails closed with an HRESULT. COM goes through source-generated wrappers (`[GeneratedComInterface]`, `[GeneratedComClass]`, `StrategyBasedComWrappers`).

**No hanging.** LogonUI calls the plug-in on its own thread, so the two Windows lookups made there (who is signed in, and the id of the sign-in package) get 2 seconds each (`TimeLimit`); after that the plug-in does nothing. What no code of ours can catch is a native crash, such as memory corruption: it ends LogonUI. That is why a Debug build registers the plug-in only until the next restart (see Installing).

Its tests are in `../Test`. One of them loads the published native DLL, as the lock screen would; it is skipped until the plug-in has been published (needs the Visual Studio C++ build tools):

```bash
dotnet publish src/BLEUnlock.Windows.CredentialProvider/Lib -c Release -r win-x64
```

## On the lock screen

The plug-in is the other end of the app's `IUnlockRequester`. It takes part only while the session is locked, and only for the user signed in to it (`SignedInUser` asks Windows who that is), however many accounts the lock screen lists. Windows reports a locked session as `CPUS_UNLOCK_WORKSTATION` or, since Windows 10 (usually with fast user switching on), as `CPUS_LOGON`, which is also the sign-in after a restart. So in `CPUS_LOGON` it does nothing unless someone is signed in. If Windows can't say who is, it still accepts the only user listed in `CPUS_UNLOCK_WORKSTATION`, and otherwise does nothing:

1. Once advised, `BleUnlockCredentialProvider` opens the pipe `BLEUnlockWin.Unlock.<session>` (`UnlockPipeServer`): owned by SYSTEM, open to SYSTEM and the locked user only, first instance only (a pipe someone else created first makes it give up), and that one instance is kept and reused for every connection so the name is never free. Each caller is identified (`RunAsClient`) and must be the locked user.
2. The app's `PipeUnlockRequester` connects at identification level, checks that the pipe's owner is SYSTEM (so no other program of the user can collect the password), and sends the `UnlockProtocol` message; the reply is one byte.
3. An accepted request is held for 15 s in `PendingPassword` (a timer wipes it if LogonUI never takes it); the provider tells LogonUI the credentials changed and offers one credential with automatic sign-in.
4. `BleUnlockCredential.GetSerialization` packs a `KERB_INTERACTIVE_UNLOCK_LOGON` (`KerbUnlockLogon`) for the Negotiate package (`LsaAuthentication`), with the message type that goes with the scenario (`KerbWorkstationUnlockLogon`, or `KerbInteractiveLogon` in `CPUS_LOGON`); the password is used once and wiped. A failed sign-in removes the credential again, and the provider replies `PasswordRejected` to every later request during that lock.

## Installing

PLAN §6 decision 13: **Install Unlock Support…** restarts the app elevated with `--install-unlock-support`; `UnlockSupportInstaller` writes the native DLL (embedded in the release exe, `BundledUnlockSupport`, or in a Debug build the `native\` folder; the switch takes no path) to `C:\Program Files\BLEUnlockWin\` and registers it under HKLM (COM class and credential provider). It refuses the plug-in's .NET build, which must never reach the lock screen. `--uninstall-unlock-support` undoes it.

**Until the next restart, or for good.** A release build's registration lasts. A Debug build's keys are volatile: Windows keeps them in memory only, so after a restart it no longer knows the plug-in, and the sign-in screen is the normal one even if the plug-in broke the lock screen. The DLL stays in Program Files; **Install Unlock Support…** registers it again. Use **Restart**, not Shut down: with Fast Startup on, a shutdown can keep the keys.

**Updating.** A new exe carries a new plug-in, but the one already in Program Files stays until it is installed again. When the installed DLL isn't the one the exe carries (`UnlockSupport.NeedsUpdate`, comparing SHA-256), the tray menu adds **Update Unlock Support…** above **Remove Unlock Support…**; it runs the same install, which replaces the DLL. The carried DLL is hashed once, the installed one again only when its size or time changes. Each published plug-in is stamped with the app's version (its file properties show the release it came from).

## Testing unlock in a VM

Real unlock goes through the plug-in on the lock screen, so try it in a virtual machine with a snapshot first (Smart App Control off there), or directly on a PC as described below. In the VM:

1. Give the VM a second administrator account with a password: a way back in, and a test that the plug-in picks the signed-in user when several are listed.
2. Install the .NET 11 Desktop Runtime in the VM and copy in the **Debug** build folder (`src\BLEUnlock.Wpf\Lib\bin\Debug\net11.0-windows10.0.19041.0\`), with the published plug-in (the command above) in a `native\` folder inside it. The release exe won't do: it ignores `--live` together with `--simulate`, since Simulated Phone is always close and would unlock the PC whenever it is locked.
3. Start it with `dotnet exec BLEUnlockWin.dll --simulate --live`. `--live` locks and unlocks for real for this run only; monitor **Simulated Phone**, never Simulated Tag (it is below the lock threshold and would lock again at once).
4. **Setup › Install Unlock Support…** (one UAC prompt), then **Setup › Set Password…** with the VM account's password.
5. Choose **When Back › If Locked Another Way › Unlock When the Screen Wakes**, then press Win+L. Wait until the display turns off by itself, then press a key: with Simulated Phone close, the PC should unlock within seconds. The display has to go off first, since only someone waking it counts. (By default these locks wait for the device to go away and come back, which Simulated Phone never does.)
6. If it stays locked, sign in and look at **About › Open Logs**: the log says why, for example that the plug-in didn't answer.

### Directly on a PC

A Debug build's registration ends at the next restart, so a broken lock screen costs a restart and any unsaved work. First:

1. Check that a restart really clears such a key on that PC. In an elevated PowerShell, run `[Microsoft.Win32.Registry]::LocalMachine.CreateSubKey('SOFTWARE\BLEUnlockWinRestartCheck', $true, 'Volatile')`, choose **Restart**, then run `Test-Path HKLM:\SOFTWARE\BLEUnlockWinRestartCheck`. If it says `True`, don't install the plug-in there.
2. Look at **Settings › Accounts › Sign-in options**: if only Windows Hello sign-in is allowed for Microsoft accounts, that may block the plug-in, which signs in with a password.
3. Save your work, then follow steps 2 to 6 above on that PC. Install the plug-in again after each restart.

### Undoing it

**Remove Unlock Support…**, or `--uninstall-unlock-support` from an elevated prompt. The install switch takes no path: only the plug-in inside the exe (or, in a Debug build, the one in `native\`) can be installed.
