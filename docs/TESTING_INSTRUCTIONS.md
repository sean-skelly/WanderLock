# Testing Instructions - xUnit v3 MTP with .NET 11

This guide covers testing and code coverage setup, execution, and artifact management for WanderLock using Microsoft Testing Platform (MTP) on .NET 11. For how the tests are designed (real logic, Moq, shared fakes), see [`ARCHITECTURE.md`](./ARCHITECTURE.md) § Testing.

---

## Prerequisites: global.json Configuration

**Important:** This project requires `global.json` at the repository root to enable xUnit v3 to use the MTP runner. Without it, xUnit will fall back to the VSTest runner which is incompatible with the Microsoft.Testing.Extensions.CodeCoverage package.

### What global.json Does

The root `global.json` file configures test execution:

```json
{
    "test": {
        "runner": "Microsoft.Testing.Platform"
    }
}
```

**Key Setting:**
- **`test.runner: Microsoft.Testing.Platform`** - Forces xUnit v3 to use the MTP runner instead of VSTest
- This enables the `--coverage` flag integration with Microsoft.Testing.Extensions.CodeCoverage
- Without this, coverage collection will fail with "incompatible test runner" errors

### Creating global.json (if not exists)

1. Create at: `global.json`
2. Add only the test runner configuration above
3. SDK version section (`sdk.version`) is optional

---

## Test Execution

### Run Tests (No Coverage)

Each project has its tests beside it, in `src/<project>/Test`:

| Test project | Target | What it tests |
|--------------|--------|---------------|
| `WanderLock.Model.Test` | `net11.0` (no Windows) | The model |
| `WanderLock.ViewModel.Test` | `net11.0` (no Windows) | The view models |
| `WanderLock.Windows.Test` | `net11.0-windows10.0.19041.0` | The Windows library |
| `WanderLock.Windows.CredentialProvider.Test` | `net11.0-windows` | The sign-in plug-in |
| `WanderLock.Wpf.Test` | `net11.0-windows10.0.19041.0` | The WPF app |

All at once, through the solution:

```bash
dotnet test --solution src\WanderLock.slnx --verbosity minimal
```

Or one project:

```bash
dotnet test src\WanderLock.Model\Test\WanderLock.Model.Test.csproj --verbosity minimal
```

**Expected:** `Test run summary: Passed!`, with `failed: 0` and at most one test skipped, in a few seconds per project. The one that may be skipped checks the native build of the sign-in plug-in; it runs once `dotnet publish src/WanderLock.Windows.CredentialProvider/Lib -c Release -r win-x64` has been run. These commands do not create artifact files.

Run them from PowerShell or a command prompt. Started from Git Bash, the two cases of `UnlockSupportInstallerTests.Install_ReplacesTheOtherKindOfRegistration` have failed although the code is right (seen 2026-12-28; cause not found).

### Run One Test Class

After a build, the test assembly can be run directly with an xUnit filter:

```bash
dotnet exec src\WanderLock.Model\Test\bin\Debug\net11.0\WanderLock.Model.Test.dll -class "WanderLock.Test.Proximity.ProximityMonitorTests"
```

### XML Format (Human-Readable)

For direct XML output without external tools, from the repository root (where `coverage.config` is; it leaves generated code out, see Coverage below):

```bash
dotnet test --solution src\WanderLock.slnx --coverage --coverage-output-format cobertura --coverage-settings coverage.config
```

**Output:**
- **Location:** `TestResults/<uuid>.cobertura.xml` under the folder the command runs from, one per test project, and `TestResults/merged/merged-<id>.cobertura.xml` combining them
- **Format:** Human-readable Cobertura XML
- **Includes:** Line and branch coverage per class/method

### Coverage Commands Reference

| Command | Purpose |
|---------|---------|
| `dotnet test --solution src\WanderLock.slnx --verbosity minimal` | Run tests (no coverage) |
| `dotnet test --solution src\WanderLock.slnx --coverage --coverage-settings coverage.config` | Run with binary coverage collection |
| `dotnet test --solution src\WanderLock.slnx --coverage --coverage-output-format cobertura --coverage-settings coverage.config` | Run with XML coverage output |

### Troubleshooting: Smart App Control

If Windows Smart App Control is on, it can block a freshly built, unsigned file. The block is logged in **Event Viewer → Applications and Services Logs → Microsoft → Windows → CodeIntegrity → Operational** (events 3033/3077).

- **`dotnet test` reports "total: 0"** with "an Application Control policy has blocked this file": the new test runner `.exe` was blocked. Run the same build through the `dotnet` host instead: `dotnet exec <path>\WanderLock.Model.Test.dll` (and the same for the other test projects).
- **A library is blocked** (`WanderLock.Model.dll`, `WanderLock.Windows.dll`, `WanderLock.dll` or a translation's `WanderLock.Model.resources.dll`; tests fail to load it, or the app exits at startup): rebuilding the same source produces the identical file, which stays blocked. Any source change, even a comment, gives a new file that usually loads.

---

## Viewing Coverage

### Option 1: ReportGenerator

Convert binary `.coverage` to readable formats (a global tool; install it only if you want HTML reports):

```bash
dotnet tool install -g dotnet-reportgenerator-globaltool

reportgenerator -reports:"TestResults/*.coverage" `
                 -targetdir:coverage-report `
                 -format:cobertura

start coverage-report\index.html
```

### Option 2: PowerShell (Quick Check)

```powershell
# Overall line coverage from the latest XML report
Get-Content TestResults\*.cobertura.xml | Select-String "line-rate"
```

Cobertura lists compiler-generated classes (lambdas, async state machines) separately, so one source file can appear on several `<class>` rows. Combine them per file to get per-file coverage.

---

## Coverage

The target is **90% or more for each file in `WanderLock.Model` and `WanderLock.ViewModel`**. There is none for the WPF windows and the code left out below. In the other projects, what is missing is mostly error paths of Windows calls, COM error paths that only LogonUI can reach, and the app's wiring.

Measure it with `coverage.config`, as above. The figures aren't kept here, because they change with the code. The Tests check on GitHub shows them on the summary page of each run, and lists any file below the target. A low figure doesn't fail the check.

### What is left out

1. **Generated code.** `coverage.config` leaves out everything under `obj\`: the COM and `LibraryImport` interop, XAML and the test entry points. It is rebuilt on every build and isn't ours to test; counted, it would hide our code's figure.
2. **Code that only calls into Windows**, marked `[ExcludeFromCodeCoverage(Justification = "...")]` where it is written: locking the PC and the display (`WindowsWorkstation`), toasts, the Bluetooth watcher and name reader, the media flyout's sessions, starting processes and URLs, the WPF app's startup, the tray icon itself, the About and Set Password windows, and the dialogs the tray host opens. Running it would lock the test machine, need a radio or real media, or put windows on the desktop.

A decision in such a class is pulled out and tested rather than excluded with it: `WinRtAdvertisementSource.ToAdvertisement` and `FailureOf`, the pause and resume rules of `SmtcMediaSessions` (behind `IMediaSession`), `WindowsToastNotifier.BuildToastXml`, whether a lock really happened (`WindowsWorkstation.CheckLock`, with Windows' part passed in), the tray menu's items (`TrayMenuBuilder`), the update dialog's buttons (`UpdatePrompt`) and the elevated installer's command line (`UnlockSupportCommand.ElevatedArguments`). A new exclusion should say why in its `Justification`, and leave any decision out of it.

### Why WPF windows aren't tested

**WPF windows need an STA thread and show on the desktop.** xUnit MTP runs tests on MTA threads, so constructing a WPF `Window` in a test throws. A test could start its own STA thread, but the window would still need a dispatcher and would appear on screen, so the shell is kept thin instead: the whole tray menu is built by `TrayMenuViewModel`, the open menu's order comes from `TrayMenuReconciler`, and `TrayMenuBuilder` turns the entries into WinForms menu items (those need no STA thread, and are tested; the one test of whether a click closes the menu shows a fully transparent menu for a moment, on an STA thread of its own). `TrayIcon` only shows the icon and the menu, and the windows show their view models.

---

## Artifact Management

### Workflow: Run → View → Clean

1. **Run tests with coverage:**
   ```bash
   dotnet test --solution src\WanderLock.slnx --coverage --coverage-output-format cobertura --coverage-settings coverage.config
   ```

2. **Check coverage** (ReportGenerator or PowerShell above)

3. **Clean up artifacts** once results are saved or viewed (manual only, see AGENTS.md):
   ```powershell
   Remove-Item TestResults\* -Recurse -Force -ErrorAction SilentlyContinue
   Remove-Item src\*\Test\TestResults\* -Recurse -Force -ErrorAction SilentlyContinue
   ```

Running `dotnet test` from a subfolder creates a `TestResults` folder there too.

---

## Test Layout

`src/WanderLock.Model/Test` (the model):

| Folder | Covers |
|--------|--------|
| `Bluetooth/` | Address formatting and device IDs (fixed expected values, so that saved devices are never lost), senders with and without an address, following by name, naming rules, the simulated source |
| `Proximity/` | `ProximityEvidence` (ported from the Mac's `Tests/main.swift`), a walk away from the PC recorded with a real phone (`RecordedWalkTests`), the monitor, the engine, the When Away choices, suspend during sleep or Bluetooth off, the unlock rules (`ProximityUnlocker`), the dry-run workstation |
| `Services/` | `BleService` (scanning, samples, names, followed devices, hidden addresses), settings load/save/change and binding, the settings file (`SettingsFile`), options from older settings files (`RetiredSettings`), settings saved by other versions (`SettingsVersionsTests`, with the files in `ReleasedSettings`), the automation host, notifier, media pauser, event script, updates |
| (root) | `Device`, `Settings` validation, the monotonic clock, tray support (nearby devices) |
| `Localization/` | The string files against the code (every project's code): keys used exist, English is all used, translations keep placeholders and record their English; lookup and fallback |
| `TestDoubles.cs`, `TestStrings.cs`, `TestPaths.cs`, `Deadline.cs` | Shared helpers: hand-written fakes (`FakeAdvertisementSource`, `RecordingWorkstation`, `InMemorySettingsStore`), `TestStrings.English`, the repository's folders and the hang guard; also compiled into the other test projects that use them |

The other test projects:

| Project | Covers |
|---------|--------|
| `WanderLock.ViewModel.Test` | Tray menu (content, actions, live updates, device descriptions), monitoring and following by name, the last-lock and latest-action texts, About, Set Password |
| `WanderLock.Windows.Test` | Win32 idle time, the workstation's lock state, power and session events, display on/off, starting with Windows (registry), the stored password as the app sees it, toast XML and registration, the unlock pipe requester (owner check), installing the sign-in plug-in, the GitHub release source, name reads, the app's file paths, the event script's command |
| `WanderLock.Wpf.Test` | `AppServices` (shared services, dry run and startup switches, reaction order, disposal), startup, the padlock drawings (tray style per state, pixels at known points of the SVG canvas, the .ico format and sizes), the elevated copy's switches (installing, the password), the third-party notices (the repository's file, every package named) |
| `WanderLock.Windows.CredentialProvider.Test` | The sign-in plug-in: the stored passwords (`PasswordVault`: who can open the files, encryption; run without administrator rights, or the test for ordinary programs is skipped), the pipe message, packing the unlock logon, the pipe server (real pipes, caller check), the whole unlock flow (request → credential → packed logon, expiry, failed sign-in, several users), the COM round trip, and the published native DLL (`NativeBuildTests`, skipped until `dotnet publish src/WanderLock.Windows.CredentialProvider/Lib -c Release -r win-x64` has run) |

### Test Isolation

- Tests that need settings keep them in memory (`InMemorySettingsStore`). Only the tests of the file itself (`SettingsFileTests`) and of the whole app (`AppServicesTests`) use a real settings file, in a folder of their own under `%TEMP%` that they delete afterwards. No test reads or writes the real `%APPDATA%\WanderLock\settings.json`.
- Make the temporary folder of a new test with `Directory.CreateTempSubdirectory`, not with `Path.GetTempPath()`: code scanning counts the latter as input from outside, and may report the code that opens files there.
- Registry tests use their own key under `HKCU\Software\WanderLock.Tests\<guid>` and delete only that key.
- Time is injected (`Func<TimeSpan>`), so no test waits on a real clock.
- UI text comes from `TestStrings.English`, so tests assert English on any Windows display language.

---

## Testing Best Practices

- **Write the test first** (red, then green), per AGENTS.md.
- **Use real logic** for the model: the proximity classes and `BleService` are deterministic, so tests run them as they are instead of mocking them.
- **Use Moq for simple doubles:** `Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.Zero)` for stubs, `Verify` or `Invocations` for calls, `Raise` for events.
- **Write a fake by hand only when it holds state** the test drives or inspects; put it in `TestDoubles.cs` if more than one test class uses it.
- **Never construct WPF or WinForms UI** in a test; test the view model that feeds it.

**Example:**
```csharp
[Fact]
public void Lock_WhenAwayAndIdle_LocksOnce()
{
    var workstation = new Mock<IWorkstation>();
    var idle = Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromMinutes(5));
    // ... feed weak samples through the monitor, advance the fake clock, tick the engine ...
    workstation.Verify(w => w.Lock(), Times.Once());
}
```
