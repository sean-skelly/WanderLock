# Testing Instructions - xUnit v3 MTP with .NET 11

This guide covers testing and code coverage setup, execution, and artifact management for BLEUnlockWin using Microsoft Testing Platform (MTP) on .NET 11. For how the tests are designed (real logic, Moq, shared fakes), see [`ARCHITECTURE.md`](./ARCHITECTURE.md) § Testing.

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

```bash
dotnet test src\BLEUnlockWin.Tests\BLEUnlockWin.Tests.csproj --verbosity minimal
```

**Expected output:**
```
Test run summary: Passed!
  total: 653
  failed: 0
  succeeded: 652
  skipped: 1
```

All tests are expected to pass (about 5 seconds). The one skipped test checks the native build of the sign-in plug-in; it runs once `dotnet publish src/BLEUnlockWin.CredentialProvider -c Release -r win-x64` has been run. This command does not create artifact files.

### Run One Test Class

After a build, the test assembly can be run directly with an xUnit filter:

```bash
dotnet exec src\BLEUnlockWin.Tests\bin\Debug\net11.0-windows10.0.19041.0\BLEUnlockWin.Tests.dll -class "BLEUnlockWin.Tests.Model.Proximity.ProximityMonitorTests"
```

### XML Format (Human-Readable)

For direct XML output without external tools:

```bash
dotnet test --coverage --coverage-output-format cobertura
```

**Output:**
- **Location:** `TestResults/<uuid>.cobertura.xml` under the folder the command runs from
- **Format:** Human-readable Cobertura XML
- **Includes:** Line and branch coverage per class/method

### Coverage Commands Reference

| Command | Purpose |
|---------|---------|
| `dotnet test --verbosity minimal` | Run tests (no coverage) |
| `dotnet test --coverage` | Run with binary coverage collection |
| `dotnet test --coverage --coverage-output-format cobertura` | Run with XML coverage output |

### Troubleshooting: Smart App Control

If Windows Smart App Control is on, it can block a freshly built, unsigned file. The block is logged in **Event Viewer → Applications and Services Logs → Microsoft → Windows → CodeIntegrity → Operational** (events 3033/3077).

- **`dotnet test` reports "total: 0"** with "an Application Control policy has blocked this file": the new test runner `.exe` was blocked. Run the same build through the `dotnet` host instead: `dotnet exec <path>\BLEUnlockWin.Tests.dll`.
- **`BLEUnlockWin.dll` itself is blocked** (tests fail to load it, or the app exits at startup): rebuilding the same source produces the identical file, which stays blocked. Any source change, even a comment, gives a new file that usually loads.

---

## Viewing Coverage

### Option 1: ReportGenerator

Convert binary `.coverage` to readable formats (a global tool; install it only if you want HTML reports):

```bash
dotnet tool install -g dotnet-reportgenerator-globaltool

reportgenerator -reports:"src/BLEUnlockWin.Tests/TestResults/*.coverage" `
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

## Coverage (2026-12-12, measured with 414 tests, before the update check and languages)

**Overall: 81.2% line coverage.**

| Area | Line coverage | Notes |
|------|---------------|-------|
| `Model/Bluetooth`, `Model/Proximity` | 95–100% per file | Pure logic with an injected clock |
| `Model/Services` | 92–100% per file | `BleService`, `SettingsService`, `ProximityAutomationHost`, `SettingsBinding` at 100% |
| `ViewModel/` | 92–99% per file | |
| `DependencyInjection.cs` | 95% | |
| `Platform/` | 0–100% | Registry, DPAPI and dry-run classes 100%; Win32 70%; Bluetooth watcher 86%; toasts 30%; media sessions 0% |
| WPF shell: `App.xaml.cs`, `TrayIcon.cs`, `MainWindow.xaml.cs`, `AppTrayHost.cs` | 0–15% | Checked by running the app |

### Why not 90% overall

1. **WPF needs an STA thread.** xUnit MTP runs tests on MTA threads, so constructing a WPF `Window` or the WinForms tray menu in a test throws. The shell is therefore kept thin: the whole tray menu is built by `TrayMenuViewModel` (97%) and the open menu is updated by `TrayMenuReconciler` (96%); `TrayIcon` only renders them.
2. **Some Windows calls must not run in tests.** Locking the PC, turning the display off, the real Bluetooth watcher and pausing real media are behind interfaces (`IWorkstation`, `IAdvertisementSource`, `IMediaSessions`) and are checked by hand.

The working target is **90% or more for each Model and ViewModel file**, and no target for the WPF shell and the Windows calls above.

---

## Artifact Management

### Workflow: Run → View → Clean

1. **Run tests with coverage:**
   ```bash
   dotnet test --coverage --coverage-output-format cobertura
   ```

2. **Check coverage** (ReportGenerator or PowerShell above)

3. **Clean up artifacts** once results are saved or viewed (manual only, see AGENTS.md):
   ```powershell
   Remove-Item TestResults\* -Recurse -Force -ErrorAction SilentlyContinue
   Remove-Item src\BLEUnlockWin.Tests\TestResults\* -Recurse -Force -ErrorAction SilentlyContinue
   ```

Running `dotnet test` from a subfolder creates a `TestResults` folder there too.

---

## Test Layout

| Folder | Covers |
|--------|--------|
| `Model/Bluetooth/` | Address formatting and device IDs, resolvable private addresses (Bluetooth Core sample data), naming rules, the simulated source |
| `Model/Proximity/` | `ProximityEvidence` (ported from the Mac's `Tests/main.swift`), the monitor, the engine, lock strategies, suspend during sleep or Bluetooth off, the unlock rules (`ProximityUnlocker`) |
| `Model/Services/` | `BleService` (scanning, samples, names, paired identities), settings load/save/change and binding, the automation host, notifier, media pauser, event script |
| `Model/` | `Device`, `Settings` validation, tray support (Launch at Login, Lock Screen Now) |
| `Platform/` | Dry-run workstation, Win32 idle time and clock, session events (lock and unlock), display on/off, toast XML and registration, the unlock pipe requester (owner check), installing the sign-in plug-in and the install switches |
| `ViewModel/` | Tray menu (content, actions, live updates), device list, Status Window texts |
| `Localization/` | The string files against the code: keys used exist, English is all used, translations keep placeholders and record their English; lookup and fallback |
| `Icons/` | The padlock drawings: tray style per state, pixels at known points of the SVG canvas, the .ico format and sizes |
| `CredentialProvider/` | The sign-in plug-in: the pipe message, packing the unlock logon, the pipe server (real pipes, caller check), the whole unlock flow (request → credential → packed logon, expiry, failed sign-in, several users), the COM round trip, and the published native DLL (`NativeBuildTests`, skipped until `dotnet publish src/BLEUnlockWin.CredentialProvider -c Release -r win-x64` has run) |
| `DependencyInjectionTests.cs` | Container registrations and shared instances |
| `TestDoubles.cs` | Shared hand-written fakes: `FakeAdvertisementSource`, `RecordingWorkstation`, `XorProtector`; `TestStrings.English` |

### Test Isolation

- Tests that touch settings files use a unique folder under `%TEMP%\BLEUnlockWinTests\<guid>\` and delete it afterwards, so they never read or write the real `%APPDATA%\BLEUnlockWin\settings.json`.
- Registry tests use their own key under `HKCU\Software\BLEUnlockWin.Tests\<guid>` and delete only that key.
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

---

**Last updated:** 2026-12-12
