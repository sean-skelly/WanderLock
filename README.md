# BLEUnlock for Windows

A Windows system tray application that monitors Bluetooth Low Energy (BLE) devices.

## Overview
Port of macOS BLEUnlock to Windows using .NET 10 and WPF.

## Project Structure
- src/BLEUnlockWin.sln (solution)
- src/BLEUnlockWin/ (main app)
- src/BLEUnlockWin.Tests/ (unit tests)
- docs/ (documentation)
- assets/ (icons, sounds)

## Getting Started
1. Install .NET 10 SDK
2. cd src && dotnet restore BLEUnlockWin.sln
3. dotnet build BLEUnlockWin.sln

## Test Execution (xUnit v3 MTP on .NET 10)
```bash
# Run all tests (minimal output, no artifact files created)
dotnet test src\BLEUnlockWin.Tests\BLEUnlockWin.Tests.csproj --verbosity minimal
```

**Output:** CLI displays pass/fail counts and duration without creating persistent TestResults folders.

**Note:** xUnit v3 v4.0.2 uses Microsoft Testing Platform (MTP) on .NET 10+. The solution includes `global.json` with MTP opt-in and test project configured for MTP runner mode. Tests run successfully with the standard `dotnet test` command.

## Documentation
See [`docs/`](./docs/) folder for:
- **Coverage Setup** - How to configure code coverage (`CHECK_COVERAGE.md`)
- **Coverage Workflow** - Testing and artifact management (`COVERAGE_WORKFLOW.md`)
- **Architecture & API Design** - Technical documentation

## License
MIT

## Credits
- Original: Takeshi Sone / Skyearn (macOS BLEUnlock)
- Windows port: WPF/.NET 10
