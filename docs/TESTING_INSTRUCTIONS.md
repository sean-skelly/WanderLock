# Testing Instructions - xUnit v3 MTP with .NET 11

This guide covers testing and code coverage setup, execution, and artifact management for BLEUnlockWin using Microsoft Testing Platform (MTP) on .NET 11.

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
Running tests from .../BLEUnlockWin.Tests.dll (net11.0|x64)
C:\...\BLEUnlockWin.Tests.dll (net11.0|x64) passed (~3s)

Test run summary: Passed!
  total: 118
  failed: 0
  succeeded: 118
  skipped: 0
```

All tests are expected to pass. This command does not create artifact files.

### XML Format (Human-Readable)

For direct XML output without external tools:

```bash
dotnet test --coverage --coverage-output-format cobertura
```

**Output:**
- **Location:** `TestResults/<uuid>.cobertura.xml`
- **Format:** Human-readable Cobertura XML
- **Includes:** Line and branch coverage per class/method

### Coverage Commands Reference

| Command | Purpose |
|---------|---------|
| `dotnet test --verbosity minimal` | Run tests (no coverage) |
| `dotnet test --coverage` | Run with binary coverage collection |
| `dotnet test --coverage --coverage-output-format cobertura` | Run with XML coverage output |

### Troubleshooting: Smart App Control

If Windows Smart App Control is on, it can occasionally block the test host from loading a freshly built, unsigned `BLEUnlockWin.dll` and show a Windows Defender signing warning. The block is logged in **Event Viewer → Applications and Services Logs → Microsoft → Windows → CodeIntegrity → Operational** (events 3033/3077). Re-running usually succeeds once Defender has checked the new file.

---

## Viewing Coverage

### Option 1: ReportGenerator (Recommended)

Convert binary `.coverage` to readable formats:

```bash
# Install the tool
dotnet tool install -g dotnet-reportgenerator-globaltool

# Convert binary .coverage to Cobertura XML  
reportgenerator -reports:"src/BLEUnlockWin.Tests/TestResults/*.coverage" `
                 -targetdir:coverage-report `
                 -format:cobertura

# View HTML report
start coverage-report\index.html
```

### Option 2: PowerShell Script (Quick Check)

```powershell
# Quick line coverage summary from XML
Get-Content TestResults\*.cobertura.xml | Select-String "line-rate"
```

Note that Cobertura lists compiler-generated classes (lambdas, async state machines) separately, so one source file can appear on several `<class>` rows. Combine them per file to get per-file coverage.

---

## Coverage Limitations ⚠️ WPF Architecture Constraint

### Why Overall Coverage is ~77% (Not 90%)

#### 1. **WPF STA Thread Model Blocks UI Testing** 🔴

- **Problem:** WPF requires Single-Threaded Apartment (STA) threading model
- **Test Runner:** xUnit MTP runs tests on Multi-Threaded Apartment (MTA) threads
- **Result:** Constructing a WPF `Window` in a test throws `InvalidOperationException`

**Impact on Coverage:**
| Component | Testable? | Line coverage |
|-----------|-----------|---------------|
| `MainWindow.xaml.cs` | ❌ No (STA) | 0% |
| `App.xaml.cs` | ❌ No (needs a running `Application`) | 0% |

To keep this gap small, both files contain almost no logic: `App` only builds the DI container and shows `MainWindow`, and `MainWindow` only sets its `DataContext` and triggers the first scan. All behavior is in the view models and services. `DependencyInjectionTests.MainWindow_IsRegistered` checks that `MainWindow` is registered without constructing it.

#### 2. **Non-UI Code**

| Component | Line coverage | Notes |
|-----------|---------------|-------|
| DependencyInjection.cs | 100% | |
| NotificationService.cs | 92% | Stub implementation |
| SettingsService.cs | 88% | |
| DeviceViewModel.cs | 88% | |
| SettingsViewModel.cs | 77% | Mostly the untested fire-and-forget wrappers (`Save()`, `ResetToDefaults()`, `SaveSettings()`) |
| BleService.cs | 76% | |
| Device.cs | 72% | |
| EventManager.cs | 69% | |
| Settings.cs | 50% | `Validate()` untested |

---

## Coverage Target Reality Check

| Metric | Target | Actual (2026-12-12) | Notes |
|--------|--------|---------------------|-------|
| Overall Line Coverage | 90% | 76.9% | WPF UI files are 0% |
| Overall Branch Coverage | 90% | 67.1% | |
| Non-UI code | 90% | 50–100% per file | See the table above |

### Options for the Target

**Option A: Lower the overall target to ~75%**
- Accepts the WPF STA limitation
- Focus on non-UI code quality

**Option B: Split Targets**
- Non-UI code: 90% line
- WPF UI code: no target (kept thin instead)

**Option C: Create WPF Test Host** (4-6 hours effort)
- Significant work to create STA-compliant test environment
- Not recommended unless strict coverage mandates exist

---

## Artifact Management

### Workflow: Run → View → Clean

1. **Run tests with coverage:**
   ```bash
   dotnet test --coverage
   ```

2. **Check coverage** (via ReportGenerator or PowerShell)

3. **Clean up artifacts** once results are saved/viewed:
   ```powershell
   # Delete all TestResults files at root level
   Remove-Item TestResults\* -Recurse -Force
   
   # Also clean test project subfolder if it exists
   Remove-Item src/BLEUnlockWin.Tests/TestResults\* -Recurse -Force -ErrorAction SilentlyContinue
   ```

**Note:** 
- `TestResults/` should be in `.gitignore` (not committed to git)
- Binary format persists after test run (manual cleanup recommended)

---

## Expected Test Results

### All 118 Tests Pass ✅

| Test file | Covers |
|-----------|--------|
| `DependencyInjectionTests.cs` | Container registrations, shared singletons, settings path, `MainWindow` registration |
| `Model/DeviceTests.cs` | Device identity and MAC handling |
| `Model/Services/BleServiceTests.cs` | Monitored set, MAC→UUID map, simulated scan (stable IDs, monitored flags, scan never clears monitoring) |
| `Model/Services/SettingsServiceTests.cs` | Load/save round-trips, corrupt files, monitored-device persistence, shared vs. owned `BleService`, default path |
| `Model/Services/NotificationServiceTests.cs` | Stub behavior |
| `ViewModel/DeviceViewModelTests.cs`, `DeviceViewModelIntegrationTests.cs` | Commands, selection, status text |
| `ViewModel/DeviceViewModelMonitoringTests.cs` | Scan → select → monitor flow, change notifications, persistence via `SettingsService` |
| `ViewModel/SettingsViewModelTests.cs` | Loading saved values, saving without clobbering other settings, reset, disposal |
| `EventManagerTests.cs` | Pub/sub behavior |

### Test Isolation

Tests that touch settings files use a unique folder under `%TEMP%\BLEUnlockWinTests\<guid>\` and delete it afterwards, so they never read or write the real `%APPDATA%\BLEUnlockWin\settings.json`. Tests that scan use `new BleService(TimeSpan.Zero)` to skip the simulated scan delay.

---

## Stub Method Status

| Search Pattern | Results |
|----------------|---------|
| `throw new NotImplementedException()` | 0 matches |
| Placeholder bodies | `SettingsViewModel.OpenDeviceView()`, `NotificationService.RemoveNotification()`, `NotificationService.Dispose()` |

### ⚠️ Simulated vs Real Operations

| Method | Current Behavior | Replaced in |
|--------|-----------------|-------------|
| `BleService.ScanForDevices()` | Configurable delay (default 1.5 s), three fixed devices | Phase 5 |
| `BleService.Unlock(Guid)` | Logs, `Thread.Sleep(500)`, returns true | Phase 6 |
| `BleService.Lock(Guid)` | Logs, `Thread.Sleep(300)`, returns true | Phase 6 |
| `NotificationService.ShowAsync()` | Waits 10 ms, shows nothing | Not yet scheduled |

---

## Test Coverage Summary (2026-12-12)

```
===================================
BLEUnlockWin Code Coverage Report
===================================

OVERALL METRICS:
  Line Coverage:    76.9%  (Target: 90%)
  Branch Coverage:  67.1%  (Target: 90%)

NON-UI CODE (line coverage):
  DependencyInjection.cs:    100%
  NotificationService.cs:     92%
  SettingsService.cs:         88%
  DeviceViewModel.cs:         88%
  SettingsViewModel.cs:       77%
  BleService.cs:              76%
  Device.cs:                  72%
  EventManager.cs:            69%
  Settings.cs:                50%

WPF UI CODE (not unit-testable):
  App.xaml.cs, MainWindow.xaml.cs: 0%

TOTAL TESTS: 118
PASSING:     118 ✅
FAILING:       0
```

---

## Testing Best Practices

### For Non-UI Code

Write tests that:
- Test business logic, not UI behavior
- Use a unique temp settings path per test, never the default path
- Verify state changes and side effects

**Example:**
```csharp
// Good: tests view model logic with real, isolated services
var ble = new BleService(TimeSpan.Zero);
var viewModel = new DeviceViewModel(ble);
await viewModel.ScanAsync();
viewModel.Device = viewModel.Devices[0];
viewModel.ToggleMonitoringCommand.Execute(null);
Assert.True(ble.IsMonitoring(viewModel.Devices[0].Uuid));

// Bad: constructs a WPF window (fails on MTA test threads)
var mainWindow = new MainWindow(viewModel);
```

### For Simulated Operations

Test the simulation's contract (what callers rely on), not its timing:

```csharp
[Fact]
public async Task ScanForDevices_ReturnsStableIdsAcrossScans()
{
    var ble = new BleService(TimeSpan.Zero);

    var first = await ble.ScanForDevices();
    var second = await ble.ScanForDevices();

    Assert.Equal(first.Select(d => d.Uuid), second.Select(d => d.Uuid));
}
```

---

## Next Steps After Testing

### Phase 5: Hardware Integration Tests
Once real BLE hardware is available:
1. Add tests for real discovery and RSSI paths behind an injectable abstraction
2. Test timeout scenarios (connection timeouts, device busy)
3. Verify error handling maps to appropriate exceptions

### Phase 6: Automation Engine
The proximity engine is pure logic over an RSSI sample stream (PLAN §4 "TDD note"), so it can be developed test-first now against simulated samples.

---

**Last updated:** 2026-12-12  
**Phase Status:** Phases 1–4 complete — simulation mode  
**Coverage Target Note:** Actual figures measured with `--coverage-output-format cobertura`
