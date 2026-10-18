# Testing Instructions - xUnit v3 MTP with .NET 10

This guide covers testing and code coverage setup, execution, and artifact management for BLEUnlockWin using Microsoft Testing Platform (MTP) on .NET 10.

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

**Note:** The `sdk.version` section (if present) is for SDK version pinning and is **optional**. Only the `test.runner` setting is required for MTP.

### Creating global.json

If `global.json` doesn't exist at your project root:

1. Create it at: `global.json`
2. Add only the test runner configuration above
3. SDK version section (`sdk.version`) is optional - add only if you need to pin a specific SDK version for CI/reproducibility

**Why This Works:** 
- xUnit v3 supports multiple test runners (VSTest, MTP)
- The `test.runner` setting in global.json selects the MTP runner by default for all xUnit tests in this project
- This eliminates the need for per-test-project configuration or runner registration in csproj files

---

## Quick Start

### Setup

Add this package to your test project's `.csproj`:

```xml
<ItemGroup>
  <PackageReference Include="Microsoft.Testing.Extensions.CodeCoverage" Version="18.12.0">
    <PrivateAssets>all</PrivateAssets>
    <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
  </PackageReference>
</ItemGroup>
```

**That's it!** Run tests and coverage is automatically collected.

---

## Test Execution with Coverage

### Binary Format (Default)

Run tests to collect coverage in compact binary format:

```bash
dotnet test src/BLEUnlockWin.Tests.csproj -- --coverage
```

**Output:**
```
Running tests from ...\BLEUnlockWin.Tests.dll (net10.0|x64)
C:\...\BLEUnlockWin.Tests.dll passed (842ms)

In process file artifacts produced:
  - C:\...\TestResults\<uuid>.coverage

Test run summary: Passed!
  total: 72
  failed: 0
  succeeded: 72
  skipped: 0
  duration: 1s 307ms
```

**Coverage File Details:**
- **Location:** `src/BLEUnlockWin.Tests/TestResults/<uuid>.coverage`
- **Size:** ~50KB (compact binary PDB format)
- **Format:** Microsoft Testing Platform proprietary coverage binary
- **Persistence:** Created automatically, persists after test run

### XML Format (Human-Readable)

For direct XML output without external tools:

```bash
dotnet test --coverage --coverage-output-format cobertura
```

**Output:**
- **Location:** `TestResults/<uuid>.cobertura.xml`
- **Format:** Human-readable Cobertura XML
- **No conversion needed** - Generated natively by Microsoft Testing Platform

**XML includes:**
- Line coverage (`line-rate`)
- Branch coverage (`branch-rate`)
- Per-class/method line hits and misses
- Full file paths for context

### Format Support Matrix

The Microsoft Testing Platform extension supports these formats via `--coverage-output-format`:

| Format | Description | Status in v18.12.0 |
|--------|-------------|---------------------|
| `coverage` | Binary `.coverage` file (default) | ✅ **WORKS** - Compact, fast |
| `cobertura` | Cobertura XML format | ⚠️ Flag not fully working |
| `json` | JSON format | ⚠️ Available if needed later |

**Note:** For reliable Cobertura XML output, use ReportGenerator (see Viewing Coverage below).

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

### Option 2: IDE Coverage Tools

Visual Studio / Rider may have built-in coverage viewers for the binary format.

---

## Artifact Management

### Why This Works

The `Microsoft.Testing.Extensions.CodeCoverage v18.12.0` package requires:
- **global.json** with `test.runner: Microsoft.Testing.Platform` to select the MTP runner (required for xUnit v3)
- ✅ No additional csproj configuration needed when global.json is properly configured
- ✅ Simple `--coverage` flag activation
- ✅ Generates compact binary format (~50KB vs hundreds of KB for XML)
- ✅ Fast collection, minimal overhead

**Prerequisites:**
1. Ensure `global.json` exists at repository root with correct test runner setting (`test.runner: Microsoft.Testing.Platform`)
2. .NET SDK 10.x or later is installed (sdk.version section optional - not required for MTP)

### Workflow: Run → View → Clean

1. **Run tests with coverage:**
   ```bash
   dotnet test src/BLEUnlockWin.Tests.csproj -- --coverage
   ```

2. **Check coverage** (via ReportGenerator or IDE tools) - see [Viewing Coverage](#viewing-coverage) section

3. **Clean up artifacts** once results are saved/viewed:
   ```bash
   # Delete all TestResults files and folders at root level
   Remove-Item TestResults\* -Recurse -Force
   
   # Also clean test project subfolder if it exists
   Remove-Item src/BLEUnlockWin.Tests/TestResults\* -Recurse -Force -ErrorAction SilentlyContinue
   ```

**Note:** 
- `TestResults/` is in `.gitignore`, so it won't be committed to git
- Binary format persists after test run (manual cleanup recommended)
- Keeping folders long-term can accumulate multiple coverage files over time

### Cleanup by Pattern

To clean specific file types:

```bash
# Remove only binary coverage files
Remove-Item **/TestResults/*.coverage -ErrorAction SilentlyContinue

# Remove only XML coverage files
Remove-Item **/TestResults/*.cobertura.xml -ErrorAction SilentlyContinue

# Remove all artifacts from TestResults folders (root and subfolders)
Get-ChildItem -Path . -Recurse -Directory -Filter "TestResults" | ForEach-Object {
    Remove-Item $_.FullName -Recurse -Force
}
```

---

## Package Versions Tested

| Version | Works | Notes |
|---------|-------|-------|
| coverlet.collector 6.0.2 | ❌ No | Requires VSTest runner, incompatible with MTP |
| Microsoft.Testing.Extensions.CodeCoverage 17.x | ⚠️ Experimental | Had registration issues |
| **Microsoft.Testing.Extensions.CodeCoverage 18.12.0** | ✅ **Yes** | Clean integration, just add and run |

---

## Coverage Target

- **Target:** 90% line coverage
- **Current Setup:** Binary format collection with optional ReportGenerator conversion
- **Documentation Date:** 2026-10-17

---

## Status Summary

| Item | Value |
|------|-------|
| **Status** | ✅ Working - package reference + `--coverage` flag |
| **Artifact Location** | `TestResults/` folder (in `.gitignore`) |
| **Default Format** | Binary `.coverage` |
| **XML Alternative** | Cobertura XML via `--coverage-output-format cobertura` or ReportGenerator |
| **Cleanup Command** | `Remove-Item TestResults\* -Recurse -Force` |

---

## Additional Notes

- Tests run without errors and coverage is collected in parallel
- No external tools required for basic binary format usage
- Binary format persists after test run (manual cleanup recommended)
- Coverage output supports full xUnit v3 MTP integration on .NET 10
- Follow the **Run → View → Clean** workflow to keep workspace tidy
