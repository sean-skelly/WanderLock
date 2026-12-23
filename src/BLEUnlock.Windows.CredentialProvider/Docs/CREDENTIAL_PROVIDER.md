# Sign-in Plug-in (Credential Provider)

The plug-in that lets the tray app unlock the PC: how it is built, what it does on the lock screen, how it is installed, and how to try it safely in a virtual machine. For the app's side (when it decides to unlock), see [`ARCHITECTURE.md`](../../../docs/ARCHITECTURE.md) § From return to unlock; for why it exists and its security review, [`PLAN.md`](../../../docs/PLAN.md) §4 Risk 1, §6 decision 13 and §7. What users should know about the risks is in the [README's Security Notice](../../../README.md#-security-notice).

---

## Code

```
src/BLEUnlock.Windows.CredentialProvider/Lib/   a Native AOT DLL (BLEUnlockWin.CredentialProvider.dll) loaded by the lock screen (LogonUI.exe)
  Interop/          COM interfaces and types from credentialprovider.h, written by hand
  Protocol/         the pipe message, shared with the tray app
  Exports, BleUnlockCredentialProvider, LockedUser, KerbUnlockLogon
```

The plug-in has no package references and no reflection, so Native AOT can compile it; it runs as SYSTEM inside LogonUI, so every COM method and entry point catches everything and fails closed with an HRESULT. COM goes through source-generated wrappers (`[GeneratedComInterface]`, `[GeneratedComClass]`, `StrategyBasedComWrappers`).

Its tests are in `../Test`. One of them loads the published native DLL, as the lock screen would; it is skipped until the plug-in has been published (needs the Visual Studio C++ build tools):

```bash
dotnet publish src/BLEUnlock.Windows.CredentialProvider/Lib -c Release -r win-x64
```

## On the lock screen

The plug-in is the other end of the app's `IUnlockRequester`. It takes part only in `CPUS_UNLOCK_WORKSTATION`, and only when the lock screen lists exactly one user:

1. Once advised, `BleUnlockCredentialProvider` opens the pipe `BLEUnlockWin.Unlock.<session>` (`UnlockPipeServer`): owned by SYSTEM, open to SYSTEM and the locked user only, first instance only (a pipe someone else created first makes it give up), and that one instance is kept and reused for every connection so the name is never free. Each caller is identified (`RunAsClient`) and must be the locked user.
2. The app's `PipeUnlockRequester` connects at identification level, checks that the pipe's owner is SYSTEM (so no other program of the user can collect the password), and sends the `UnlockProtocol` message; the reply is one byte.
3. An accepted request is held for 15 s (a timer wipes it if LogonUI never takes it); the provider tells LogonUI the credentials changed and offers one credential with automatic sign-in.
4. `BleUnlockCredential.GetSerialization` packs a `KERB_INTERACTIVE_UNLOCK_LOGON` (`KerbUnlockLogon`) for the Negotiate package (`LsaAuthentication`); the password is used once and wiped. A failed sign-in removes the credential again, and the provider replies `PasswordRejected` to every later request during that lock.

## Installing

PLAN §6 decision 13: **Install Unlock Support…** restarts the app elevated with `--install-unlock-support`; `UnlockSupportInstaller` writes the native DLL (embedded in the release exe, `BundledUnlockSupport`, or in a Debug build the `native\` folder; the switch takes no path) to `C:\Program Files\BLEUnlockWin\` and registers it under HKLM (COM class and credential provider). It refuses the plug-in's .NET build, which must never reach the lock screen. `--uninstall-unlock-support` undoes it.

**Updating.** A new exe carries a new plug-in, but the one already in Program Files stays until it is installed again. When the installed DLL isn't the one the exe carries (`UnlockSupportInstaller.IsOutdated`, comparing SHA-256), the tray menu adds **Update Unlock Support…** above **Remove Unlock Support…**; it runs the same install, which replaces the DLL. The carried DLL is hashed once, the installed one again only when its size or time changes. Each published plug-in is stamped with the app's version (its file properties show the release it came from).

## Testing unlock in a VM

Real unlock goes through the plug-in on the lock screen, so try it in a virtual machine with a snapshot first (Smart App Control off there). In the VM:

1. Install the .NET 11 Desktop Runtime in the VM and copy in the **Debug** build folder (`src\BLEUnlock.Wpf\Lib\bin\Debug\net11.0-windows10.0.19041.0\`), with the published plug-in (the command above) in a `native\` folder inside it. The release exe won't do: it ignores `--live` together with `--simulate`, since Simulated Phone is always close and would unlock the PC whenever it is locked.
2. Start it with `dotnet exec BLEUnlockWin.dll --simulate --live`. `--live` locks and unlocks for real for this run only; monitor **Simulated Phone**, never Simulated Tag (it is below the lock threshold and would lock again at once).
3. **Install Unlock Support…** (one UAC prompt), then **Set Password…** with the VM account's password.
4. Choose **Win+L and Idle Locks › Unlock After 30 Seconds**, then press Win+L. With Simulated Phone close, the PC should unlock about 30 seconds later. (By default these locks, like Lock Screen Now, wait for the device to go away and come back.)

To undo: **Remove Unlock Support…**, or `--uninstall-unlock-support` from an elevated prompt. The install switch takes no path: only the plug-in inside the exe (or, in a Debug build, the one in `native\`) can be installed.
