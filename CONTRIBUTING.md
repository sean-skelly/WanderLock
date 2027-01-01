# Contributing

**For now, only the maintainer opens pull requests,** because the app is still at an early stage. Problems, ideas and better translations are welcome: open an [issue](https://github.com/sean-skelly/WanderLock/issues). The rest of this page says how changes are made, and how to build the app yourself.

## Issues

Work is tracked in [GitHub Issues](https://github.com/sean-skelly/WanderLock/issues). Search before opening a new one. Every pull request refers to an issue; only a small fix, such as a typo, can go without one.

| Type | For |
|---|---|
| **Bug** | Something doesn't work as it should |
| **Feature** | Something new, or something that works better |
| **Task** | Other work: a check, a release step, a clean-up |

Milestones group what should be in a release, for example `0.1.0`. Issues hold open work and open questions. Once a question is decided and the code doesn't show why, the reason goes in [`docs/DECISIONS.md`](./docs/DECISIONS.md).

## Changes

Nothing is committed directly to `main`; every change goes through a pull request.

1. **Branch** from an up-to-date `main`. The name is a prefix, the issue's number if there is one, and a few words: `bug/12-startup-switch`.

   | Prefix | For |
   |---|---|
   | `bug/` | Bug fixes |
   | `feature/` | Anything new or different for users |
   | `docs/` | Only documentation |
   | `chore/` | What users don't notice: tests, build, clean-up, tools, workflow |

   If more than one fits, use the first that does. A bug fix that also updates the docs is `bug/`.
2. **If it changes what the app does, start with the requirement.** Agree in the issue on which [functional requirement](./docs/requirements/README.md) is broken, missing or has to change, before any code is written. The requirement, its tests and the code change in the same pull request. Some areas have no requirements yet ([#93](https://github.com/sean-skelly/WanderLock/issues/93)); there, the issue describes the behavior.
3. **Write a failing test first,** then the code. A test for a functional requirement names it: `// LOCK-7`. [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) says how to run the tests.
4. **If the menu looks different, replace its picture in the README** in the same pull request. `dotnet run tools/MakeMenuPicture.cs` draws it anew, with made-up devices. The same goes for any other picture the change makes out of date: never show your own devices in one.
5. **If users will notice the change, add a line to [`CHANGELOG.md`](./CHANGELOG.md)** in the same pull request, under "Unreleased" and the heading that fits. Add a heading that isn't there yet; "Unreleased" goes at the top. The others always come in this order, and a version has only those it needs:

   | Heading | For |
   |---|---|
   | `### Security` | Fixes for security problems |
   | `### New` | Something users couldn't do before |
   | `### Improved` | Something that already worked, and is now better or different |
   | `### Fixed` | Something that didn't work as it should |

   - If users must do something, or a feature goes away, say so in a sentence above the first of these headings.
   - Write in English only, in plain language, and say what is different for the user: "A video in Edge continues after the PC unlocks", not "Look for media sessions again".
   - Docs, tests, and clean-up add nothing. Neither does a fix for something that no release has had.
   - A fix for a security problem that a release has had always gets its own line, even if users notice nothing.
   - Don't add the "Behind the scenes" line yourself. It is one line that tells users a version also has changes they won't notice, and it is added [when the release is prepared](./docs/RELEASING.md#1-before-building).
   - Use full addresses for links, because the text is also used as the release notes on GitHub.
   - The Changelog check fails if the app's code changed (`src/<project>/Lib/`) and `CHANGELOG.md` didn't. If the change needs no line, add the label `no-changelog` to the pull request, and the check passes.
6. **Open a pull request.** With `Fixes #12` in its description, merging it closes the issue; write `Part of #12` if more is to come.
7. **The Tests check must pass.**
8. **The maintainer reviews it,** also against the [design requirements](./docs/requirements/design/). If it changes a functional requirement, they approve that with the label `requirements-approved`.
9. **It is squash-merged,** so `main` gets one commit for it. The title becomes that commit's first line, so make it say what changed. GitHub adds the pull request's number to it, such as `(#12)`; leave it there. GitHub takes the rest of the commit text from the pull request's description: delete the checklist from it. Then the branch is deleted.

**Don't put numbers in the docs that a command can show,** such as how many tests there are. They are soon out of date.

Releases are tags on `main`. Only a hot fix is made on a branch of its own, `release/1.3` for example, and its changes go through pull requests too; see [`docs/RELEASING.md`](./docs/RELEASING.md#hot-fixes).

## Building

You need Windows and the .NET SDK named in `global.json` (11.0.101, or a later 11.0.1xx). The sign-in plug-in and the single exe also need the Visual Studio C++ build tools.

```powershell
# Run the app from the source
dotnet run --project src/WanderLock.Wpf/Lib

# Run it with three made-up devices, without locking anything
dotnet run --project src/WanderLock.Wpf/Lib -- --simulate

# Run all tests
dotnet test --solution src/WanderLock.slnx --verbosity minimal

# Build the single exe, with the sign-in plug-in inside
dotnet publish src/WanderLock.Wpf/Lib -c Release -r win-x64
```

The exe is then in `src/WanderLock.Wpf/Lib/bin/Release/net11.0-windows10.0.19041.0/win-x64/publish/`.

## Code style

[`.editorconfig`](./.editorconfig) has most of it, and the build shows where code differs. What it can't say:

- **Null checks:** `x is null` and `x is not null`, not `== null`. Raw pointers in the sign-in plug-in are the exception.
- **Nullable only if null means something of its own.** Otherwise use an empty string, or a `None` value in the enum.

## Technical documentation

| | |
|---|---|
| [`docs/ARCHITECTURE.md`](./docs/ARCHITECTURE.md) | How the code is put together |
| [`docs/DECISIONS.md`](./docs/DECISIONS.md) | Why it is the way it is |
| [`docs/TESTING_INSTRUCTIONS.md`](./docs/TESTING_INSTRUCTIONS.md) | Tests and coverage |
| [`docs/RELEASING.md`](./docs/RELEASING.md) | Versions and releases |
| [`docs/STYLE_GUIDE.md`](./docs/STYLE_GUIDE.md) | How the docs are written and organized |
| [`CREDENTIAL_PROVIDER.md`](./src/WanderLock.Windows.CredentialProvider/Docs/CREDENTIAL_PROVIDER.md) | The sign-in plug-in, and testing it safely |
| [`LOCALIZATION.md`](./src/WanderLock.Model/Docs/LOCALIZATION.md) | Languages and translating |

## Conduct

Everyone who takes part follows the [Code of Conduct](./CODE_OF_CONDUCT.md). It also says how to report a problem privately.

## Personal details

Issues, pull requests, commits and branch names are public, or will be. Leave out Bluetooth addresses, device names, email addresses, account and computer names, passwords and local paths. Use "MyPhone" and `00:11:22:33:44:55` in examples, and a GitHub no-reply address for commits.

## Security problems

Don't describe them in a public issue; see [`SECURITY.md`](./SECURITY.md).
