# Releasing

How a release of BLE Unlock Win is numbered, built, checked and published, and what still has to be done before the first one. The decisions behind it are in [`PLAN.md`](./PLAN.md) §6: GitHub releases (decision 11), one self-contained exe with no installer (decision 13), code signing at public release (decision 14).

**Agents:** creating a tag, pushing, publishing a GitHub release or uploading a file is outward-facing and can't be taken back once others have downloaded it. Do none of it without the user's explicit instruction for that release. Building and checking a release locally (steps 1–5 below) is fine.

---

## Status (2026-12-28)

- **No release yet:** no tags, no GitHub releases. The repository is private.
- **Automation locks for real** since 2026-12-28; `--dry-run` only reports what it would do.
- **Devices followed by name only lock by default:** the decision 16 setting, *When Back* → *Unlock with Devices Recognised by Name*, is off unless the user turns it on (PLAN.md §6 decision 16).
- **The build works:** `dotnet publish` gives one `BLEUnlockWin.exe` (about 86 MB) with the .NET runtime and the sign-in plug-in inside (README "Release Build").
- **Versions come from publishing:** `-p:Version=1.3.0`; a build not given one reports 0.0.0 (`BLEUnlock.Wpf.csproj`, `BuildInfo.Version`). The sign-in plug-in built into the exe has a version of its own (below).
- **A new exe updates the installed plug-in on request:** when the exe carries a newer plug-in than the installed one, the menu offers **Update Unlock Support…**, which installs the carried one with one UAC prompt.
- **Update checks are built but off** while the repository is private (`AppServices.UpdateChecksEnabled`): GitHub's API answers 404 for a private repository.
- **Not code-signed.** SmartScreen warns; Smart App Control blocks the exe outright.
- **Built by hand** on the developer's PC; there is no CI. The SDK is pinned in `global.json`: 11.0.101, or a later patch in the same band (11.0.1xx).
- **The unlock path works on a real lock screen** with a local and a Microsoft account, from a Debug build (2026-12-29). Not yet tried: the plug-in from a release build ([`CREDENTIAL_PROVIDER.md`](../src/BLEUnlock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md)).

---

## Version numbers and tags

- **Tags are `vMAJOR.MINOR.PATCH`**, for example `v1.3.0`. The version given to the build is the same number without the `v`: `-p:Version=1.3.0`. A `v` there fails the build.
- **Pre-releases** are tagged `vMAJOR.MINOR.PATCH-beta.N` and published as **pre-releases** on GitHub. The app asks GitHub for the latest release, which leaves pre-releases out, so nobody is offered a beta automatically. Build them with the suffix (`-p:Version=1.3.0-beta.2`); the app reports the number alone (1.3.0).
- **The app compares only the number at the start of a tag** (`UpdateChecker.IsNewer`): `v1.3.0-beta` is not newer than 1.3.0, and a tag without a number is never an update. So:
  - a beta must have a higher number than the release before it, and the final release a number of its own or the same one;
  - someone running `1.3.0-beta.2` is **not** offered the final `1.3.0`, since both report 1.3.0. Tell beta users directly.
- **Never reuse or move a tag** once it has been pushed: the update check and anyone's download refer to it.
- **What the parts mean,** for the app: MAJOR for a change that needs the user to act (settings that don't carry over, a new plug-in that must be installed again); MINOR for new features; PATCH for fixes.

### The sign-in plug-in's own version

The plug-in follows [SemVer](https://semver.org) separately from the app (PLAN.md §6 decision 19), so that a new app doesn't ask everyone to update a plug-in that still works. **Raise its version in every release that changes it,** in `BLEUnlock.Windows.CredentialProvider.csproj`; without that, nobody is offered the new one.

| Raise | When | `PlugInVersion.Required` | What users see |
|---|---|---|---|
| MAJOR | An app and a plug-in from either side of the change don't understand each other: the unlock request, or where or how the password is stored | Raise it to the new version | "Unlock the PC (needs update)", and no automatic unlock until they choose **Update Unlock Support…** |
| MINOR | It can do something new, and still works with older apps. | Raise it only if the app can't do without the new part | The same if raised; otherwise only the **Update Unlock Support…** entry |
| PATCH | Fixes only, security fixes included: nothing new, nothing broken | Leave it: it has no patch number | Only the **Update Unlock Support…** entry |

**Raising a number sets the ones after it back to 0:** after 1.4.2 comes 1.4.3, 1.5.0 or 2.0.0.

The numbers say only what works together, not how urgent an update is. When `Required` is raised, say in the release notes that unlock support must be updated; after a security fix, that it should be.

---

## Steps for a release

### 1. Before building

1. `main` is clean (`git status`) and up to date.
2. All tests pass, with none skipped. The native plug-in check runs only once the plug-in has been published on its own, so publish it first:
   ```bash
   dotnet publish src/BLEUnlock.Windows.CredentialProvider/Lib -c Release -r win-x64
   dotnet test --solution src\BLEUnlock.slnx --verbosity minimal
   ```
3. If the sign-in plug-in, its pipe, the installer or the unlock rules changed since the last release: the VM test in [`CREDENTIAL_PROVIDER.md`](../src/BLEUnlock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md) passes, with the build being released.
4. The README's status lines and PLAN.md's phase notes describe this release.

### 2. Tag (locally)

```bash
git tag -a v1.3.0 -m "BLE Unlock Win 1.3.0"
```

Push it only in step 6.

### 3. Build

Needs the .NET 11 SDK that `global.json` names (11.0.101, or a later 11.0.1xx patch) and the Visual Studio C++ build tools (for the plug-in's Native AOT build). The SDK's patch also decides the .NET runtime built into the exe, so build releases with the latest 11.0.1xx patch, for its security fixes. From the repository root:

```bash
dotnet publish src/BLEUnlock.Wpf/Lib -c Release -r win-x64 -p:Version=1.3.0
```

The exe is `src/BLEUnlock.Wpf/Lib/bin/Release/net11.0-windows10.0.19041.0/win-x64/publish/BLEUnlockWin.exe`. Always **Release**: test-only switches such as `--simulate --live` work only in Debug builds (`BuildInfo.IsDevelopmentBuild`).

### 4. Check the exe

1. **The version:** the exe's Properties › Details show 1.3.0.0, and **About** shows 1.3.0.
2. **It starts:** run it with `--simulate`; the tray icon appears and the three simulated devices are listed.
3. **The plug-in inside it installs:** in the VM, **Install Unlock Support…** then **Remove Unlock Support…** both report success. Over a plug-in installed by the previous release, the menu offers **Update Unlock Support…**, and after it only **Remove Unlock Support…**.
4. **The checksum**, for the release notes:
   ```powershell
   Get-FileHash .\BLEUnlockWin.exe -Algorithm SHA256
   ```

### 5. Release notes

What changed for users, anything they must do (for example choose **Update Unlock Support…** when the plug-in changed), the SHA-256 of the exe, the SDK it was built with (`dotnet --version`, so it can be rebuilt the same way), and the unsigned-build note from the README while builds aren't signed.

### 6. Publish (only when the user says so)

1. Push the tag: `git push origin v1.3.0`.
2. Create the GitHub release from the tag, in the web page or with the GitHub CLI:
   ```bash
   gh release create v1.3.0 BLEUnlockWin.exe --title "BLE Unlock Win 1.3.0" --notes-file notes.md
   ```
   Add `--prerelease` for a beta. The asset must end in `.exe`: the update check offers the first `.exe` asset as the download (`UpdateChecker.PickDownload`).
3. Once update checks are on: an older build's **Check for Updates…** offers the new release, and Download opens the exe's link.

---

## To do before the first release

In order of importance. Code changes are test-first, as everywhere in this project.

1. ✅ **Replacing a plug-in the lock screen has used** works (2026-12-29, PLAN.md check H3). Not tried: while another user of the PC is at the lock screen.
2. ✅ **The port's own copyright line** (2026-12-29): in `LICENSE` and `AppInfo.License`, which the About window shows; a test compares the two. The macOS authors' two lines must stay as they are (the MIT License requires it).
3. **Going public** (decision 11): make the repository public, set `AppServices.UpdateChecksEnabled` to `true`, and check that an older build finds the release.
4. **Code signing** (decision 14), before announcing the app: likely Microsoft's Trusted Signing (Artifact Signing), signing the exe and the plug-in DLL inside it. Until then Smart App Control blocks the app.

---

## Decisions still open

| Question | Options | Recommendation |
|----------|---------|----------------|
| Where releases are built | By hand on the developer's PC (as now); or a GitHub Actions workflow on a Windows runner, started by pushing a tag | By hand for the first releases. A workflow once signing is set up: the signing service works from a workflow, and a build from a public workflow can be traced to its source. |
| The first version number | `0.1.0` (not ready for everyone), or `1.0.0` | `0.1.0` until the unlock path has passed the VM test and signing is in place. |
| Release notes | Written for each GitHub release only, or also kept in a `CHANGELOG.md` | GitHub releases only: the update dialog's Open Releases button goes there. |
