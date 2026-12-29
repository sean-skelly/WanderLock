# AGENTS.md - Agent Behavior and File Rules

This file defines rules for agents (automated assistants) working on this project. Agents must follow these rules strictly to maintain consistency, respect user intent, and prevent unintended changes.

---

## 0. First Session Action: Read README

**On first opening a session:** Always read the `README.md` file to understand the project context before taking any action. The README contains essential information about:
- Project purpose and architecture
- Current implementation details
- Platform decisions (immutable)
- Testing setup and commands
- Documentation locations

This ensures agents have the latest project information before proceeding with any task.

---

## 1. Consult Task-Specific Documentation

For detailed technical guidance, consult specific files in `docs/` (the whole app) or `src/<project>/Docs/` (one project):

| Topic | Document | Use When... |
|-------|----------|-------------|
| Testing & Coverage (Setup + Workflow) | [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) | Configuring coverage tools, running tests with coverage, artifact management, formats |
| API Design & Mapping | [`docs/API-DESIGN.md`](./docs/API-DESIGN.md) | Understanding device models, interfaces, ViewModels |
| Architecture | [`docs/ARCHITECTURE.md`](./docs/ARCHITECTURE.md) | System design patterns, component relationships |
| Feature Comparison | [`docs/FEATURE_COMPARISON.md`](./docs/FEATURE_COMPARISON.md) | macOS vs. Windows feature parity |
| Localization | [`src/BLEUnlock/Docs/LOCALIZATION.md`](./src/BLEUnlock/Docs/LOCALIZATION.md) | Adding or changing UI text, translations |
| Sign-in plug-in | [`src/BLEUnlock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md`](./src/BLEUnlock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md) | Changing the plug-in, its installation, or testing unlock |
| Releasing | [`docs/RELEASING.md`](./docs/RELEASING.md) | Version numbers and tags, building and checking a release, publishing it, and what is left before the first release |
| Plan | [`docs/PLAN.md`](./docs/PLAN.md) | The port plan: current status and open items, the macOS parity matrix, design decisions, the roadmap. Read it before starting new work |

**Rule:** When working on a specific task, first consult the relevant `docs/` or `src/<project>/Docs/` file before implementing changes.

---

## 1. Immutable Decisions (Never Change)

These technology and architecture decisions are locked-in and should never be altered:

- **Platform**: `.NET 11`, Windows (`net11.0-windows`). Exception, approved 2026-12-15: the model and view models (`BLEUnlock`, `BLEUnlock.ViewModel`) and their tests (`BLEUnlock.Test`, `BLEUnlock.ViewModel.Test`) target plain `net11.0`, so another front end (MAUI, macOS) can use them; everything Windows-specific stays `net11.0-windows`. Exception, approved 2026-12-28: the Mac-specific projects (`BLEUnlock.Mac`, and the menu bar app `BLEUnlock.AppKit`, whose UI is AppKit instead of WPF) and their tests target `net11.0-macos`; see `docs/PLAN.md` §8
- **UI Framework**: WPF (Windows Presentation Foundation) for the UI component
- **Architecture Pattern**: MVVM (Model-View-ViewModel) design pattern
- **Test Framework**: xUnit v3 MTP with Microsoft Testing Platform
- **Code Coverage Tool**: `Microsoft.Testing.Extensions.CodeCoverage` version 18.12.0
- **Test Runner Mode**: Native MTP runner mode
- **Development Methodology**: Test-Driven Development (TDD)

**If these decisions ever need to change**, it requires explicit user approval and careful consideration.

---

## 1.5 Test-Driven Development (TDD) Rules

### Core Principle: All New Code Requires Tests

All new code changes must be accompanied by corresponding tests before being considered complete. This follows the TDD "Red-Green-Refactor" cycle:

1. **Red**: Write a test that fails (new functionality not yet implemented)
2. **Green**: Write the minimum code to make the test pass
3. **Refactor**: Improve code quality while keeping tests green

### When Adding New Code

**For new classes/methods in source files:**
- Write test first in the project's `Test` folder, beside its `Lib` folder (for example `src/BLEUnlock/Test/` for code in `src/BLEUnlock/Lib/`)
- Test must fail before implementing functionality
- Implement minimum code to pass test
- Refactor while maintaining green tests

**For bug fixes:**
- Add test that reproduces the bug (test should fail with current code)
- Fix the bug to make test pass
- Verify existing tests still pass

### Coverage Target

All new code paths should be covered by at least one test. For detailed coverage targets and reporting workflows, see [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md).

---

## 2. Mutable Files (Approved for Updates)

---

## 2. Mutable Files (Approved for Updates)

These files can be modified by agents:

### Automatically Updateable (No Approval Needed)
- `TestResults/` folder - coverage reports, cleared manually only
- Test output artifacts from `dotnet test`

### User Approval Required Before Editing
- `.gitignore` - version control configuration
- `docs/` and `src/<project>/Docs/` folders - documentation is collaborative
- **`.csproj` files** - ONLY for adding/removing package references or major configuration changes

### No Approval Needed (Safe to Edit)
- **.cs source files** - `.cs`, `.xaml`, `.cshtml` - code modifications, new files, bug fixes, feature additions
- Test implementation files in `/Tests/` folder

**Critical Distinction**: Agents **can** modify source code without approval, but **must ask before modifying .csproj package references**.

**Example scenarios:**
- ✅ "I'll add this method to `SettingsService.cs`" - No approval needed
- ❌ "I'll add EntityFramework NuGet package to `.csproj`" - Ask first!
- ✅ "I notice a bug in `DeviceViewModel.cs` at line 45" - Fix without asking

**Behavioral Rule**: Agents must **confirm before editing .csproj file references**. Source code changes are safe to make directly. Never assume permission to modify package dependencies.

---

## 3. File Editing Best Practices

### Avoiding "Could not find oldString" Errors

The `edit()` tool requires **exact text matching**, including:
- **Whitespace and indentation** (tabs vs spaces)
- **Line endings and formatting**
- **Exact character sequences**

#### When Edit Fails

If you see **"Could not find oldString"** or **"Found X matches, expected exactly one"**:

1. **Stop and read first** - Use `read()` to see exact current content
2. **Check for duplicates** - If text appears multiple times, add more context OR use `replaceAll=true`
3. **Verify indentation** - Copy exact whitespace from the file, don't type it manually
4. **Use grep to find all matches** - Helps disambiguate similar text

#### Example: Before Editing

```
# ✅ DO THIS - Read first to see exact content
read({"path": "file.md", "limit": 20})

# ✅ DO THIS - Use grep to find exact matches
grep(pattern="target text", path="file.md")

# ✅ DO THIS - Include more context when oldString matches multiple times
oldString="---\n\nSome unique surrounding text here that appears only once"
```

#### Common Causes of Edit Failures

| Cause | Solution |
|-------|----------|
| Leading/trailing whitespace differs | Copy exact string from file, don't type it |
| Text appears multiple times in file | Add more surrounding context OR use `replaceAll=true` |
| Indentation is tabs but you used spaces (or vice versa) | Match exact indentation from read output |
| Line breaks differ (`\r\n` vs `\n`) | Use `read()` to see actual line endings |
| Inaccurate recall of previous content | Always read current file state before editing |

#### Safe Editing Pattern

```
# Step 1: Read the section you want to edit
read({"path": "file.md", "limit": 50})

# Step 2: Use grep if unsure about exact text
grep(pattern="your target text", path="file.md")

# Step 3: Extract exact oldString including whitespace from read output
# Step 4: Edit with exact match - don't assume, verify first!
edit({"path": "file.md", "oldString": "<exact string from read output>", "newString": "your change"})
```

**Remember**: Never guess the exact text of `oldString` from memory or previous context. Always **READ FIRST** before attempting to edit.

---

## 4. Behavioral Rules

**DO NOT PROACTIVELY BUILD OR INSTALL TOOLS:**
- Don't create scripts, automation tools, or CI/CD pipelines without user input
- Don't install new NuGet packages or global tools unless explicitly requested
- Don't implement solutions for problems - **ask the user what they want to do first**

**Example of wrong behavior:**
- ❌ "I noticed coverage is low. I'll write a script to auto-generate reports."
- ❌ "The TestResults folder needs cleanup. I'll create a PowerShell script to remove it."

**Example of right behavior:**
- ✅ "Coverage analysis shows X - what would you like to do next?"
- ✅ "Manual cleanup is recommended for TestResults/ - would you like me to help with that, or will you handle it manually?"

**General Rule**: When encountering an opportunity or problem, **ask the user for direction first**. They may want a different approach than the most efficient one.

---

## 4. Behavioral Rules

### Do's ✅
- **Confirm before editing**: Explicitly state what you plan to change and get approval first
- **Ask before tooling decisions**: When discussing platform/language versions, verify against Immutable Decisions above
- **Wait for direction**: Especially on analysis vs. action tasks (e.g., "analyze coverage" vs. "add tests")
- **Follow the lead**: If user says "focus on X first," don't jump into Y work

### Don'ts ❌
- **Don't be over-eager to solve**: Present options and wait for user direction
- **Don't edit without confirmation**: Even if a change seems obvious or beneficial
- **Don't assume approval**: Always explicitly ask before making changes that require consent

---

## 5. Workflow Rules

### Code Coverage Workflow
- Generated reports location: `TestResults/<uuid>.cobertura.xml`
- Manual cleanup only: User controls artifact persistence
- Command syntax: `dotnet test --solution src\BLEUnlock.slnx --coverage --coverage-output-format cobertura --coverage-settings coverage.config` (from the repository root)
- Output format: Cobertura XML (human-readable, no external tools needed)

### Test Execution
- Standard command: `dotnet test --solution src\BLEUnlock.slnx --verbosity minimal` (all test projects; or `dotnet test <project>.csproj` for one)
- This runs tests without creating persistent artifact files

---

## 6. Error Prevention

If an agent encounters uncertainty about whether to make a change:

1. **Stop and confirm**: "I'm considering changing X - should I proceed?"
2. **Reference immutable rules**: "This decision aligns with our .NET 11 MTP platform decision"
3. **Ask for clarification**: "Do you want me to edit this file, or would you prefer to handle it?"

---

## 7. Git Operation Rules

### DO NOT PERFORM WITHOUT APPROVAL:
- ❌ Never run `git commit` without explicit user instruction
- ❌ Never use `git add` files without confirmation first
- ❌ Never run `git push` without explicit user instruction

**Committing and pushing require explicit approval.**

### ALLOWED WITHOUT APPROVAL:
- ✅ Running `git pull` to fetch latest changes
- ✅ Reading git history (`git log`, `git diff`) for analysis

**These actions help understand the codebase but don't change it.**

---

## 7.5 Keep Personal Information Out of the Repository

The repository is meant to become public, and removing something later means rewriting the history. Never put any of these in docs, code, comments, tests, file names or commit messages:

- **Real device details:** Bluetooth addresses (temporary ones too) and device names. Use "MyPhone" and made-up addresses such as `00:11:22:33:44:55`.
- **Personal details:** email addresses, Windows account or computer names, passwords, keys and tokens. For sample data use `name@example.com`.
- **Local paths:** anything under a user profile or a local projects folder. Write paths relative to the repository root (`src\BLEUnlock.slnx`, `..\BLEUnlockMac`).
- **Build output:** `bin/` and `obj/` files contain local paths.
- **AI session details in commit messages and pull requests:** session links, "Generated with …" lines and AI `Co-Authored-By` lines.

**Findings from tests with real devices** can go in the docs: describe the behaviour, signal strengths and timings, not the device or its owner.

**Before every commit:** check the staged diff and the message for the above, and check that `git config user.email` gives a GitHub no-reply address.

---

## 8. Quick Reference

| Action | Approval Needed? | Notes |
|--------|------------------|-------|
| Edit source code (`.cs`, `.xaml`) | ❌ No | Safe to edit directly |
| Add/remove NuGet package in `.csproj` | ✅ Yes | Ask before modifying dependencies |
| Modify `docs/` or `src/<project>/Docs/` | ✅ Yes | Get user approval |
| Update `.gitignore` | ✅ Yes | Ask before changes |
| Change immutable decisions | ❌ No (don't do) | Never modify without explicit request |
| Clean `TestResults/` | ✅ Manual only | User controls cleanup |
| Read files for analysis | ❌ No | Safe to read anytime |

---

## Summary

**Remember**: When in doubt, **ASK BEFORE YOU EDIT**. The goal is to be helpful and accurate, not to take action unilaterally. Users will appreciate agents that confirm before making changes rather than guessing their intent.

**Quick Rule**: 
- ✅ Edit `.cs`, `.xaml` files freely
- ❌ Ask before touching `.csproj` package references

---

## Summary

**Remember**: When in doubt, **ASK BEFORE YOU EDIT**. The goal is to be helpful and accurate, not to take action unilaterally. Users will appreciate agents that confirm before making changes rather than guessing their intent.

**Quick Rule**: 
- ✅ Edit `.cs`, `.xaml` files freely
- ❌ Ask before touching `.csproj` package references
