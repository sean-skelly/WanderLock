# Style guide for the docs

This guide is for every Markdown file in the repository, except the published entries in `CHANGELOG.md`, the code of conduct and the license texts. New changelog lines and requirements also have rules of their own, in [`CONTRIBUTING.md`](../CONTRIBUTING.md#changes) and [`docs/requirements/`](./requirements/). If a rule here makes a text harder to read, break it.

## Wording

- **Start with what the document is for,** in one or two sentences.
- **Use short sentences and everyday words.** Explain a technical term where it first appears.
- **Describe how it is now.** The reasons go in [`DECISIONS.md`](./DECISIONS.md), and open work goes in the [issues](https://github.com/sean-skelly/WanderLock/issues).
- **Say it in one place,** and link to it from the others.
- **Leave out numbers that a command can show,** such as how many tests there are.
- **Spelling:** Claude writes American English. People write the way they are used to, and nobody has to change it.

## Names and numbers

- **BLEUnlock** is the macOS app that WanderLock is based on. "The Mac app" is WanderLock's own.
- **"The computer" and "the system"** are for text about every platform. "PC" and "Windows" are for text about Windows.
- **Menu entries** are bold and written as on the screen, with › between the levels: **Setup › Updates**. This also applies when the entry says "PC".
- **File names, commands, switches and names from the code** are in code font: `--dry-run`.
- **Negative numbers** have a plain hyphen: -80 dBm.
- **Dates** are written 2026-12-31.

## Layout

- **Headings** are in sentence case: "Run one test class", not "Run One Test Class". Don't put `---` between sections.
- **Keep the words of a heading that something links to.** Release notes that are already published link to headings in the user guide.
- **Each paragraph is one line in the file,** however long. The editor wraps it.
- **Use a numbered list** only for steps in order, and bullets for other things of the same kind.
- **Use a table** when several things have the same few facts. A cell holds a few words, or two short sentences at most. Anything longer goes in a list or a section.
- **Links** inside the repository are relative. Their text is the file's name or says what is there, never "here".
- **Decisions** are linked with their number after the link: [`DECISIONS.md`](./DECISIONS.md) 20.
- **Code blocks** name their language: `powershell` if the command needs PowerShell, `bash` if it runs in any shell. Paths have forward slashes where the command allows it.
- **Examples** contain no personal details. [`CONTRIBUTING.md`](../CONTRIBUTING.md#personal-details) says what to use instead.

## Shared and platform-specific text

**What is shared comes first,** and is true on every platform. Where the rest goes depends on how much there is:

| Only for one platform | Where it goes |
|---|---|
| A name or a path | In the sentence, with the platform: "on Windows, `%APPDATA%\WanderLock`" |
| A rule, a step or a topic | In a section named "On Windows", at the end of the document |
| A whole document | In the `Docs` folder of that platform's project, with a link from the shared document |

- **Write no section for a platform that has no app yet,** not even an empty one.
- **There is one user guide for all platforms,** [`USER_GUIDE.md`](./USER_GUIDE.md).
- **In [`DECISIONS.md`](./DECISIONS.md),** decisions stay where they are, because the code refers to their numbers. One that is about a single platform starts with "Windows only."

For example, the shared interface `IWorkstation` is described as what the engine needs "from the system", not "from Windows". The class that does it on Windows, `WindowsWorkstation`, belongs under "On Windows".
