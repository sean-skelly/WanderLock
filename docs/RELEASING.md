# Releasing

How a release of WanderLock is numbered, built, checked and published. The reasons are in [`DECISIONS.md`](./DECISIONS.md): GitHub releases (11), one exe with no installer (13), code signing (14). What users can expect from updates and version numbers is in the [update rules](./requirements/functional/updates.md). What still has to be done before the first release is in the [issues](https://github.com/sean-skelly/WanderLock/issues).

Releases are built by hand; GitHub Actions only runs the tests.

**Agents:** creating a tag, pushing, publishing a GitHub release or uploading a file is outward-facing and can't be taken back once others have downloaded it. Do none of it without the user's explicit instruction for that release. Building and checking a release locally (steps 1–4 below) is fine.

---

## Version numbers and tags

- **Tags are `vMAJOR.MINOR.PATCH`**, for example `v1.3.0`. The version given to the build is the same number without the `v`: `-p:Version=1.3.0`. A `v` there fails the build.
- **Pre-releases** are tagged `vMAJOR.MINOR.PATCH-beta.N` and published as **pre-releases** on GitHub. The app asks GitHub for the latest release, which leaves pre-releases out, so nobody is offered a beta automatically. Build them with the suffix (`-p:Version=1.3.0-beta.2`); **About** shows it, and the app needs it to know that it is a beta.
- **The app compares the numbers, and knows a beta from a final release** (`UpdateChecker.IsNewer`). A tag without a number is never an update. So:
  - a beta must have a higher number than the release before it, and the final release a number of its own or the same one;
  - someone running `1.3.0-beta.2` is offered the final `1.3.0`, as an important update, but never `1.3.0-beta.3`: tell beta users about the next beta directly.
- **Never reuse or move a tag** once it has been pushed: the update check and anyone's download refer to it.
- **What the parts mean,** for the app, which doesn't follow SemVer: MAJOR for a change that needs the user to act (settings that don't carry over, a new plug-in that must be installed again); MINOR for new features; PATCH for a hot fix.
- **A normal release never raises PATCH,** so that this number stays free for [hot fixes](#hot-fixes). After 1.3.0 comes 1.4.0, even if it has only small fixes.

### The sign-in plug-in's own version

The plug-in follows [SemVer](https://semver.org) separately from the app (DECISIONS.md 19), so that a new app doesn't ask everyone to update a plug-in that still works. **Raise its version in every release that changes it,** in `WanderLock.Windows.CredentialProvider.csproj`; without that, nobody is offered the new one.

| Raise | When | `PlugInVersion.Required` | What users see |
|---|---|---|---|
| MAJOR | An app and a plug-in from either side of the change don't understand each other: the unlock request, or where or how the password is stored | Raise it to the new version | "Unlock the PC (needs update)", and no automatic unlock until they choose **Update Unlock Support…** |
| MINOR | It can do something new, and still works with older apps. | Raise it only if the app can't do without the new part | The same if raised; otherwise only the **Update Unlock Support…** entry |
| PATCH | Fixes only, security fixes included: nothing new, nothing broken | Leave it: it has no patch number | Only the **Update Unlock Support…** entry |

**Raising a number sets the ones after it back to 0:** after 1.4.2 comes 1.4.3, 1.5.0 or 2.0.0.

The numbers say only what works together, not how urgent an update is. When `Required` is raised, say in the changelog that unlock support must be updated; after a security fix, that it should be.

---

## Steps for a release

A normal release is built from `main` and only gets a tag, no branch. For a hot fix, read [Hot fixes](#hot-fixes) first: its `release/` branch takes the place of `main` in these steps.

### 1. Before building

1. `main` is clean (`git status`) and up to date.
2. All tests pass, with none skipped. The native plug-in check runs only once the plug-in has been published on its own, so publish it first:
   ```bash
   dotnet publish src/WanderLock.Windows.CredentialProvider/Lib -c Release -r win-x64
   dotnet test --solution src\WanderLock.slnx --verbosity minimal
   ```
3. The README's **Download** section fits this release, and the milestone has no open issues left, except the one for publishing this release.
4. In [`CHANGELOG.md`](../CHANGELOG.md), "Unreleased" has become the version number and the date: `## 1.3.0 (2027-01-15)`. That section names everything users will notice, and starts with anything they must do, for example choose **Update Unlock Support…** when the plug-in changed. Change it with a pull request, so that it is on `main` before the build. For a beta, leave "Unreleased" as it is.

   If the version also has changes that users don't notice, add this line in the same pull request, last in the version's list. Always use these words, and only one such line, however many changes there were:
   ```markdown
   - **Behind the scenes:** improvements to the code, tests and tools that don't change how you use the app.
   ```
   It starts with the version after 0.1.0: that one is the first release, so there is nothing earlier to improve on. It never stands in for a security fix or for anything users notice; those have [lines of their own](../CONTRIBUTING.md#changes).
5. [`THIRD-PARTY-NOTICES.txt`](../THIRD-PARTY-NOTICES.txt) fits what is in the exe. Tests check the packages with their versions, and .NET's major version. After a smaller .NET update, compare by hand:
   - part 1 with `THIRD-PARTY-NOTICES.TXT` in the NuGet package `Microsoft.NETCore.App.Runtime.win-x64`;
   - part 2 with [.NET's list of files under other terms](https://github.com/dotnet/core/blob/main/license-information-windows.md).

### 2. Build

Build in a new clone, in a folder whose path says nothing about you, such as `C:\WanderLock-build`. The exe contains the full path of the folder it was built in, so a build under your user profile would publish your Windows account name.

Needs the .NET 11 SDK that `global.json` names (11.0.101, or a later 11.0.1xx patch) and the Visual Studio C++ build tools (for the plug-in's Native AOT build). The SDK's patch also decides the .NET runtime built into the exe, so build releases with the latest 11.0.1xx patch, for its security fixes. From the repository root:

```bash
dotnet publish src/WanderLock.Wpf/Lib -c Release -r win-x64 -p:Version=1.3.0
```

The exe is `src/WanderLock.Wpf/Lib/bin/Release/net11.0-windows10.0.19041.0/win-x64/publish/WanderLock.exe`. Always **Release**: test-only switches such as `--simulate --live` work only in Debug builds (`BuildInfo.IsDevelopmentBuild`).

### 3. Check the exe

1. **The version:** the exe's Properties › Details show 1.3.0.0, and **About** shows 1.3.0 (for a beta the full version, 1.3.0-beta.2). The product version ends with the commit it was built from, which has to be on `main`. Step 5 tags that commit:
   ```powershell
   (Get-Item .\WanderLock.exe).VersionInfo.ProductVersion   # 1.3.0+<commit>
   ```
2. **It starts:** run it with `--simulate`; the tray icon appears and the three simulated devices are listed. Its menu looks like the picture in the README.
3. **The plug-in inside it installs:** **Install Unlock Support…** then **Remove Unlock Support…** both report success. Over a plug-in installed by the previous release, the menu offers **Update Unlock Support…**, and after it only **Remove Unlock Support…**.
4. **The lock screen,** if the sign-in plug-in, its pipe, the installer or the unlock rules changed since the last release: the lock-screen test in [`CREDENTIAL_PROVIDER.md`](../src/WanderLock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md) passes with this exe.
5. **No account name in it:** this prints nothing. Searching `WanderLock.exe` itself isn't enough, because the files inside it are compressed.
   ```powershell
   Select-String -Path src\WanderLock.Wpf\Lib\bin\Release\net11.0-windows10.0.19041.0\win-x64\WanderLock*.dll -Pattern $env:USERNAME -SimpleMatch -List
   ```
6. **The checksum**, for the release notes:
   ```powershell
   Get-FileHash .\WanderLock.exe -Algorithm SHA256
   ```

### 4. Release notes

Put them in `notes.md`, outside the repository:

1. **The line for important updates,** at the top, if this release or an earlier one fixes a security problem: `**Important if you have a version before 1.2.1.**` The [update rules](./requirements/functional/updates.md#marking-a-release-as-important) give its exact words.
   - If this release fixes a security problem, the line gets this release's number.
   - Otherwise, copy the line unchanged from the latest release's notes. If they have none, leave it out:
     ```bash
     gh release view --json body --jq .body
     ```
2. **What changed:** this version's section of [`CHANGELOG.md`](../CHANGELOG.md), copied without its heading. For a beta, copy "Unreleased". If something is missing, add it to the changelog first, not only here.
3. **About this exe:** its SHA-256, the SDK it was built with (`dotnet --version`, so it can be rebuilt the same way), and the note about unsigned builds from the user guide while builds aren't signed.

### 5. Tag (locally)

Only now, when the exe has passed its checks: a failed check would leave the tag on the wrong commit. Tag the commit that the exe records (step 3), not simply the latest one:

```bash
git tag -a v1.3.0 -m "WanderLock 1.3.0" <commit>
```

Push it only in step 6.

### 6. Publish (only when the user says so)

**A published release can't be changed.** Immutable releases are on in the repository's settings: the exe can't be replaced, and the tag can't be moved or used again. A mistake needs a new version number, so check everything first. Only the title and the notes can still be edited.

1. Push the tag: `git push origin v1.3.0`.
2. Create the GitHub release from the tag, in the web page or with the GitHub CLI:
   ```bash
   gh release create v1.3.0 WanderLock.exe --title "WanderLock 1.3.0" --notes-file notes.md
   ```
   Add `--prerelease` for a beta. The asset must end in `.exe`: the update check offers the first `.exe` asset as the download (`UpdateChecker.PickDownload`).
3. An older build's **Check for Updates…** offers the new release, says that it is important if it should be, and Download opens the exe's link. For 0.1.0, the last beta is the older build, if it has the Updates menu.

---

## Hot fixes

A hot fix repairs a problem in the latest release that shouldn't wait for the next normal one, such as a security problem. A small fix that can wait goes into `main` as usual, and comes out with the next normal release. Older releases get no hot fixes, because every release needs a higher number than the one before it.

A hot fix is made on a `release/` branch, which exists only once a fix is needed. It is named after the first two numbers: `release/1.3` is for 1.3.1, 1.3.2 and so on.

1. **Create the branch from the release's tag,** if it isn't there yet:
   ```bash
   git switch -c release/1.3 v1.3.0
   git push -u origin release/1.3
   ```
   Then give it the same protection as `main`, in the repository's settings on GitHub. The Tests and Changelog checks run for pull requests into any branch. The code scan is certain to run only for `main`, so see whether it starts for the first pull request into `release/1.3`.
2. **Make the fix there,** with a branch from `release/1.3` and a pull request into it. The same pull request adds the new version to the top of `CHANGELOG.md`, as `## 1.3.1 (2027-01-20)`, with a line for the fix.
3. **Bring the fix into `main` before publishing the hot fix,** so that the next release can't lose it: cherry-pick its commit onto a branch from `main`, and open a second pull request.
   - In `CHANGELOG.md`, the 1.3.1 section goes between "Unreleased" and 1.3.0. Don't repeat the fix under "Unreleased".
   - If `main` doesn't have the problem, bring over only that section.
   - Write `Fixes #12` in this pull request: GitHub closes an issue only when the merge is into `main`.
4. **Release 1.3.1** with the [steps above](#steps-for-a-release). The line for important updates follows the same rule as always: it gets the number 1.3.1 only if the hot fix is for a security problem.
