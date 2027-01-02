# AGENTS.md

Rules for AI agents working on this project.

**Start each session** with `README.md` (what the app is) and `CONTRIBUTING.md` (how work is done), then read the document for the task:

| Topic | Document |
|---|---|
| How the code is put together | [`docs/ARCHITECTURE.md`](./docs/ARCHITECTURE.md) |
| What the app must do, how its code should be built, and how requirements change | [`docs/requirements/README.md`](./docs/requirements/README.md) |
| Why it is that way; read it before changing a design | [`docs/DECISIONS.md`](./docs/DECISIONS.md) |
| Tests and coverage | [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) |
| Compared with the macOS app | [`docs/FEATURE_COMPARISON.md`](./docs/FEATURE_COMPARISON.md) |
| UI text and translations | [`src/WanderLock.Model/Docs/LOCALIZATION.md`](./src/WanderLock.Model/Docs/LOCALIZATION.md) |
| The sign-in plug-in and testing unlock | [`src/WanderLock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md`](./src/WanderLock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md) |
| Versions and releases | [`docs/RELEASING.md`](./docs/RELEASING.md) |
| How the docs are written and organized | [`docs/STYLE_GUIDE.md`](./docs/STYLE_GUIDE.md) |
| Open work | [GitHub Issues](https://github.com/sean-skelly/WanderLock/issues) |

---

## 1. Fixed decisions

Never change these without the user's explicit approval:

- **Platform:** .NET 11.
  - `WanderLock.Model`, `WanderLock.ViewModel` and their tests: plain `net11.0`, so that other front ends can use them.
  - Everything specific to Windows: `net11.0-windows`.
  - The Mac projects (`WanderLock.Mac`, and the menu bar app `WanderLock.AppKit`) and their tests: `net11.0-macos`.
- **UI:** WPF on Windows, AppKit on the Mac
- **Pattern:** MVVM
- **Tests:** xUnit v3 on Microsoft Testing Platform, in native MTP runner mode
- **Coverage:** `Microsoft.Testing.Extensions.CodeCoverage` 18.12.0
- **Method:** test-driven development

---

## 2. Requirements and tests first

**When what the app does changes,** start with the [functional requirements](./docs/requirements/README.md):

- Before writing code, find the requirement that the issue is about, and tell the user its ID and whether the app breaks it, it has to change, or none covers the case.
- Agree on new or changed words with the user. Never change a requirement only to match the code.
- The requirement, its tests and the code change in the same pull request, which lists each requirement added, changed or retired.
- If the area has no file yet, don't write one unasked. Say so, and go on with the tests.

**All new code needs tests,** written before the code:

1. **Red:** write a test and see it fail. For a bug, the test reproduces it. If it checks a functional requirement, name the ID on the line of the test's name: `// LOCK-7`.
2. **Green:** write the least code that makes it pass.
3. **Refactor** while all tests stay green. The [design requirements](./docs/requirements/design/) say what to aim for.

Tests go in the project's `Test` folder, beside its `Lib` folder.

---

## 3. What needs approval

| Action | Approval |
|---|---|
| Edit source code and tests (`.cs`, `.xaml`) | Not needed |
| Read files, git history, issues, pull requests and check results; `git pull` | Not needed |
| Edit documentation: `docs/`, `src/<project>/Docs/` and the `.md` files in the root | **Ask first** |
| Add a line to `CHANGELOG.md` for a change that users notice (section 4) | Not needed |
| Edit `.csproj` files: package references or major configuration | **Ask first** |
| Edit `.gitignore` or `.github/` | **Ask first** |
| Add NuGet packages, global tools, scripts, automation or CI | **Ask first** |
| Correct details in an existing issue: typos, links, file names, outdated facts | Not needed; say what changed |
| Comment on an issue, or change its ordinary labels | Not needed; say what changed |
| Create, close or reopen an issue, change its goal, scope or milestone, or tick a test box | **Ask first** |
| `git add`, `git commit`, `git push` | **Only when the user says so** |
| Open, change or merge a pull request; add the `requirements-approved` label | **Only when the user says so** |
| Releases, tags, repository settings, visibility | **Only when the user says so** |
| Delete `TestResults/` | The user does it |

- An approval covers only what it names. "Commit and push" doesn't include opening a pull request, and opening one doesn't include merging it.
- When you notice a problem or an improvement outside the task, describe it and ask; don't fix it unasked.
- When unsure, ask.

---

## 4. Branches, pull requests and issues

[`CONTRIBUTING.md`](./CONTRIBUTING.md) describes the workflow, and the branch prefixes `bug/`, `feature/`, `docs/` and `chore/`.

- Never commit on `main` or push to it. Create the branch before the first edit.
- A change that users notice adds a line to `CHANGELOG.md` in the same pull request. `CONTRIBUTING.md` says how to write it, and what to leave out.
- Never merge while the **Tests** check is failing or still running.

**Spelling:** write American English by default, in docs, code, issues and pull requests. Leave other people's spelling alone: don't change it, and don't ask them to.

---

## 5. Keep personal information out of the repository

The repository is meant to be public, and removing something later means rewriting the history. Never put any of these in docs, code, comments, tests, file names, branch names, commit messages, issues or pull requests:

- **Real device details:** Bluetooth addresses (temporary ones too) and device names. Use "MyPhone" and made-up addresses such as `00:11:22:33:44:55`.
- **Personal details:** email addresses, Windows account or computer names, passwords, keys and tokens. For sample data use `name@example.com`.
- **Local paths:** anything under a user profile or a local projects folder. Write paths relative to the repository root.
- **Build output:** `bin/` and `obj/` files contain local paths.
- **AI session details in commit messages and pull requests:** session links, "Generated with …" lines and AI `Co-Authored-By` lines.

Findings from tests with real devices can go in the docs: describe the behaviour, signal strengths and timings, not the device or its owner.

**Before every commit,** check the staged diff and the message for the above, and check that `git config user.email` gives a GitHub no-reply address. `dotnet run tools/FindPersonalDetails.cs -- --message "<the commit message>"` helps, but it can't recognise everything, so read the diff too.
