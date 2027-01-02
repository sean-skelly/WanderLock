# Releasing

How a release of WanderLock is numbered, built, checked and published. The reasons are in [`DECISIONS.md`](./DECISIONS.md): GitHub releases (11), one exe with no installer (13), code signing (14). What users can expect from updates and version numbers is in the [update rules](./requirements/functional/updates.md). What still has to be done before the first release is in the [issues](https://github.com/sean-skelly/WanderLock/issues).

Releases are built on GitHub, by a workflow that is started by hand. It makes a draft; publishing it is a step by hand too.

**Agents:** creating a tag, pushing, starting the Release workflow, or publishing a GitHub release is outward-facing, and some of it can't be taken back. Do none of it without the user's explicit instruction for that release.

---

## Version numbers and tags

- **Tags are `vMAJOR.MINOR.PATCH`**, for example `v1.3.0`. The version given to the build is the same number without the `v`.
- **Pre-releases** are tagged `vMAJOR.MINOR.PATCH-beta.N` and published as **pre-releases** on GitHub. The app asks GitHub for the latest release, which leaves pre-releases out, so nobody is offered a beta automatically. Build them with the suffix; **About** shows it, and the app needs it to know that it is a beta.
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
| MAJOR | An app and a plug-in from either side of the change don't understand each other: the unlock request, or where or how the password is stored | Raise it to the new version | "Unlock the PC (needs update)", a notification once, and no automatic unlock until they choose **Update Unlock Support…** |
| MINOR | It can do something new, and still works with older apps. | Raise it only if the app can't do without the new part | The same if raised; otherwise the **Update Unlock Support…** entry, and a notification once |
| PATCH | Fixes only, security fixes included: nothing new, nothing broken | Leave it: it has no patch number | The **Update Unlock Support…** entry, and a notification once |

**Raising a number sets the ones after it back to 0:** after 1.4.2 comes 1.4.3, 1.5.0 or 2.0.0.

The numbers say only what works together, not how urgent an update is. When `Required` is raised, say in the changelog that unlock support must be updated; after a security fix, that it should be.

---

## Steps for a release

A normal release is built from `main` and only gets a tag, no branch. For a hot fix, read [Hot fixes](#hot-fixes) first: its `release/` branch takes the place of `main` in these steps.

### 1. Before building

1. Everything for this release is merged into `main`.
2. All tests pass on your own PC, with none skipped. The workflow runs them too, but one of them can't run on GitHub, because everything there has administrator rights. The native plug-in check runs only once the plug-in has been published on its own, so publish it first:
   ```bash
   dotnet publish src/WanderLock.Windows.CredentialProvider/Lib -c Release -r win-x64
   dotnet test --solution src\WanderLock.slnx --verbosity minimal
   ```
3. The README's **Download** section fits this release, and the milestone has no open issues left, except the one for publishing this release.
4. In [`CHANGELOG.md`](../CHANGELOG.md), "Unreleased" has become the version number and the date: `## 1.3.0 (2027-01-15)`. That section names everything users will notice, [sorted under its headings](../CONTRIBUTING.md#changes), and starts with anything they must do, for example choose **Update Unlock Support…** when the plug-in changed. Change it with a pull request, so that it is on `main` before the build. For a beta, leave "Unreleased" as it is.

   If the version also has changes that users don't notice, add this line in the same pull request. It comes last in the version's section, as a paragraph of its own, so that it doesn't look like part of the list above it. Always use these words, and only one such line, however many changes there were:
   ```markdown
   **Behind the scenes:** improvements to the code, tests and tools that don't change how you use the app.
   ```
   It starts with the version after 0.1.0: that one is the first release, so there is nothing earlier to improve on. It never stands in for a security fix or for anything users notice; those have [lines of their own](../CONTRIBUTING.md#changes).
5. [`THIRD-PARTY-NOTICES.txt`](../THIRD-PARTY-NOTICES.txt) fits what is in the exe. Tests check the packages with their versions, and .NET's major version. After a smaller .NET update, compare by hand:
   - part 1 with `THIRD-PARTY-NOTICES.TXT` in the NuGet package `Microsoft.NETCore.App.Runtime.win-x64`;
   - part 2 with [.NET's list of files under other terms](https://github.com/dotnet/core/blob/main/license-information-windows.md).

### 2. Build

On GitHub, open [**Actions › Release**](https://github.com/sean-skelly/WanderLock/actions/workflows/release.yml) and choose **Run workflow**. Or use the GitHub CLI:

```bash
gh workflow run release.yml --ref main -f version=1.3.0
```

- **The version** is without the `v`; for a beta, with its suffix: `1.3.0-beta.2`.
- **If the release fixes a security problem** that an earlier release has, tick that box, or add `-f security=true`.

The workflow (`.github/workflows/release.yml`) builds the newest commit of the branch it is started on. It runs all tests, builds the exe, and records publicly and for good which commit the exe was built from (an attestation). Then it puts the exe in a **draft** release, which only the maintainer sees. It makes no tag and publishes nothing. It stops before building if the number isn't higher than the latest release, or if `CHANGELOG.md` has no section for it.

It uses the latest 11.0.1xx patch of the .NET SDK, because that also decides the .NET runtime built into the exe, with its security fixes.

**Don't publish an exe that you built yourself.** It contains the full path of the folder it was built in, which can include your Windows account name, and nobody can check where it came from.

**To try the workflow** without making a release, run it on `main` with a beta number that no release will get, such as `1.3.0-beta.0`. Look at the draft, then delete it. Only the record of that build stays, which does no harm.

### 3. Check the exe

Download it from the draft, on the [releases page](https://github.com/sean-skelly/WanderLock/releases).

1. **Where it comes from:** this names the repository and the workflow:
   ```bash
   gh attestation verify WanderLock.exe --repo sean-skelly/WanderLock
   ```
2. **The version:** **About** shows 1.3.0 (for a beta the full version, 1.3.0-beta.2).
3. **It starts:** run it with `--simulate`; the tray icon appears and the three simulated devices are listed. Its menu looks like the picture in the README.
4. **The plug-in inside it installs:** **Install Unlock Support…** then **Remove Unlock Support…** both report success. Over a plug-in installed by the previous release, the menu offers **Update Unlock Support…**, and after it only **Remove Unlock Support…**.
5. **The lock screen,** if the sign-in plug-in, its pipe, the installer or the unlock rules changed since the last release: the lock-screen test in [`CREDENTIAL_PROVIDER.md`](../src/WanderLock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md) passes with this exe.

If a check fails, delete the draft, fix the problem, and build again with the same number.

### 4. Check the release notes

The workflow has written them in the draft. If something is missing, add it to the changelog too, not only here.

1. **The line for important updates** is at the top if this release or an earlier one fixes a security problem: `**Important if you have a version before 1.2.1.**` The [update rules](./requirements/functional/updates.md#marking-a-release-as-important) give its exact words. It has this release's number if you ticked the box for a security problem; otherwise it is copied from the latest release. Betas don't get it.
2. **What changed** is this version's section of [`CHANGELOG.md`](../CHANGELOG.md); for a beta, "Unreleased".
3. **Known issues** lists the bugs that this version still has, above "About this exe". The workflow doesn't write this part, and it doesn't go in the changelog. Copy the entries that this version doesn't fix from the latest release, and follow the [rules for known issues](#known-issues).
4. **About this exe** has its SHA-256, the commit and the SDK it was built with, and the note about unsigned builds.

### 5. Publish (only when the user says so)

**A published release can't be changed.** Immutable releases are on in the repository's settings: the exe can't be replaced, and the tag can't be moved or used again. A mistake needs a new version number, so check everything first. Only the title and the notes can still be edited.

1. Open the draft on GitHub and choose **Publish release**. GitHub makes the tag now, on the commit that was built. For a beta, **Set as a pre-release** must be ticked; the workflow has done that.
2. An older build's **Check for Updates…** offers the new release, says that it is important if it should be, and Download opens the exe's link. The update check offers the first `.exe` file of the release (`UpdateChecker.PickDownload`).
3. If this version fixes a known issue, add it to "Fixed in" in the notes of every older release that lists the bug. The [rules for known issues](#known-issues) say how.
4. Unless it is a beta, add this release's settings file to the tests, so that every later version is tested with it ([DES-18](./requirements/design/architecture.md#saved-settings)). The release's own code has to write it:
   1. Copy the file of the release before it from `ReleasedSettings.cs` (in `src/WanderLock.Model/Test/Services`) to a `settings.json` outside the repository. Its devices are made up. Never use your own settings: the repository is public.
   2. Check out the release's tag, save this as `release-settings.cs` in the repository's root, and run `dotnet run release-settings.cs <path of the copy>`:
      ```csharp
      #:project src/WanderLock.Model/Lib/WanderLock.Model.csproj
      #:property PublishAot=false
      using WanderLock.Services;

      var settings = new SettingsService(new SettingsFile(args[0]), NoLog.Instance, "1.3.0"); // the release's version
      settings.Change(s => s.AwayAfter = 30_000); // and each new setting, to something other than its default
      ```
   3. Delete `release-settings.cs`. On a branch from `main`, also after a hot fix, add the result to `ReleasedSettings.cs` as `V1_3_0`, and to `TheSettingsOfEveryRelease_AreRead_AndStillThereAfterASave` in `SettingsVersionsTests.cs`. The files of earlier releases stay as they are.

---

## Hot fixes

A hot fix repairs a problem in the latest release that shouldn't wait for the next normal one: a security problem, or a bug that is serious and has no easy workaround, while the next version isn't close. Any other fix goes into `main` as usual, and comes out with the next normal release. Older releases get no hot fixes, because every release needs a higher number than the one before it.

A hot fix is made on a `release/` branch, which exists only once a fix is needed. It is named after the first two numbers: `release/1.3` is for 1.3.1, 1.3.2 and so on.

1. **Create the branch from the release's tag,** if it isn't there yet:
   ```bash
   git switch -c release/1.3 v1.3.0
   git push -u origin release/1.3
   ```
   Then give it the same protection as `main`, in the repository's settings on GitHub. The Tests and Changelog checks run for pull requests into any branch. The code scan is certain to run only for `main`, so see whether it starts for the first pull request into `release/1.3`.
2. **Make the fix there,** with a branch from `release/1.3` and a pull request into it. The same pull request adds the new version to the top of `CHANGELOG.md`, as `## 1.3.1 (2027-01-20)`, with a line for the fix under "Security" or "Fixed".
3. **Bring the fix into `main` before publishing the hot fix,** so that the next release can't lose it: cherry-pick its commit onto a branch from `main`, and open a second pull request.
   - In `CHANGELOG.md`, the 1.3.1 section goes between "Unreleased" and 1.3.0. Don't repeat the fix under "Unreleased".
   - If `main` doesn't have the problem, bring over only that section.
   - Write `Fixes #12` in this pull request: GitHub closes an issue only when the merge is into `main`.
4. **Release 1.3.1** with the [steps above](#steps-for-a-release), and start the workflow on `release/1.3`. The line for important updates follows the same rule as always: it gets the number 1.3.1 only if the hot fix is for a security problem.

## Known issues

The release notes say which bugs were found in a version after it was published, so that people can see whether a problem is known and what they can do about it.

- **What is listed:** bugs in a published version that users will notice. A security problem stays private until a version with the fix is published.
- **Where:** under "Known issues" in the release notes of every published version that has the bug, above "About this exe".
- **When:** once the bug is confirmed and has an issue.
- **What an entry says:** what happens, the workaround, a link to the issue, and "Fixed in" with one or more versions, or "not fixed yet".
- **When a version with the fix is published,** add it to "Fixed in" on every older release that it fixes. Usually that is one version; it is two if a hot fix brings the fix before the next normal release does. Each version links to its release page, and that link works only once the version is published.
- **Entries are never removed,** not even when the bug is fixed.
- **How:** edit the notes directly on GitHub, without a pull request. Agents show the user the text before they change a published release.

For example, before and after the fix:

```markdown
## Known issues

- The display stays on after the PC locks. Turn it off by hand. ([#12](https://github.com/sean-skelly/WanderLock/issues/12))
  Fixed in: not fixed yet
```

```markdown
## Known issues

- The display stays on after the PC locks. Turn it off by hand. ([#12](https://github.com/sean-skelly/WanderLock/issues/12))
  Fixed in: [1.3.1](https://github.com/sean-skelly/WanderLock/releases/tag/v1.3.1), [1.4.0](https://github.com/sean-skelly/WanderLock/releases/tag/v1.4.0)
```
