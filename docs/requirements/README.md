# Requirements

What WanderLock must do, and how its code should be built. There are two kinds, and they are written and checked differently:

| | Functional | Design |
|---|---|---|
| Says | What the app must do. This includes limits, such as security and disk use | How the code should be built |
| It belongs here if | a user would notice or care when it breaks | only someone who works on the code would |
| Wording | Always "must" or "must not" | As firm as it needs to be: "must", "should" or "prefer" |
| Leads to | Tests | Checks on the pull request |
| If the code differs | It is a bug | It is clean-up work, or an exception with a reason |
| Files | [`functional/`](./functional/), one for each area | [`design/`](./design/) |

Why something was decided is in [`DECISIONS.md`](../DECISIONS.md), and work to do is in the [issues](https://github.com/sean-skelly/WanderLock/issues). Neither is repeated here. The app can lag behind a new requirement; an issue then says what is missing.

**Both kinds have IDs,** made of the area and a number, such as `LOCK-1` or `DES-1`. A new one gets the area's next free number, wherever it stands in the file. A number is never changed or used again. A requirement that no longer applies stays in a line that says "Retired", and why.

**Both apply to every platform,** unless they say otherwise. What applies to one platform goes in a section named after it, at the end of the file.

---

## Functional requirements

The requirement comes first, then a failing test, then the code.

### Writing one

- **Always use "must" or "must not",** for one behavior at a time, so that a test can fail. Give real numbers where they matter.
- **Use plain words.** Name no classes, and call a setting what the menu calls it.
- **Put it under a user story:** "As a user, I want…" says what the group is for.

> **LOCK-7:** Without a chosen device, the app must never lock the computer.

### Testing it

- **Every functional requirement leads to at least one test.** If no automatic test is possible, a person tests it, and the requirement ends with "(manual)".
- **The test names the ID** in a comment on the line of the test's name, or of the test case: `// LOCK-7`. A test can check several requirements.
- **A test without an ID is fine** if it checks something purely technical.

### If the app does something else

A functional requirement is never changed only to match the code. That would hide a bug.

| | What to do |
|---|---|
| The requirement is right, the code is wrong | Fix the code, and add the missing test |
| No requirement covers it | Agree on the behavior in the issue, then add the requirement |
| The requirement is wrong | Agree on the new behavior in the issue, then change the requirement, the tests and the code |

---

## Design requirements

They guide whoever writes or reviews code. They don't need a test.

### Writing one

- **Choose how firm it is:**
  - **"Must"** if there is no good reason to do it differently.
  - **"Should"** if there can be one. The pull request then gives it.
  - **"Prefer"** if it is a matter of taste, or depends on the case.
- **Be concrete enough to help in a review.** "Be as SOLID as possible" only leads to debates. "A class should get what it needs through its constructor" can be answered with yes or no.
- **Name classes, interfaces and projects** where that makes it clearer.
- **Say what it is good for,** if that isn't obvious.

> **DES-9:** An interface should have a reason: the system is behind it, there is more than one implementation, a test needs a stand-in, or its users should see only a part.

### Checking it

- **It is checked on the pull request,** by whoever reviews it. Where the compiler, an analyzer or a script can check it, that is better, and the requirement says so in brackets.
- **A test is welcome but not needed.**
- **Code from before the requirement** doesn't have to change at once. It gets an issue, or changes when someone works on it anyway.

---

## Changing a requirement

1. **The issue says which functional requirement is affected** before any code is written: it is broken, missing, or needs to change. Whoever reports a bug doesn't have to know this. A design requirement can also come out of a review.
2. **A functional requirement changes in the same pull request as its tests and the code,** on any kind of branch. Only the ones that the issue is about change. A design requirement can change on its own.
3. **The pull request lists each requirement** that is added, changed or retired, with the old and the new words, and why.
4. **The maintainer approves it** with the label `requirements-approved`, and by merging. Agents never do either without the maintainer's OK.

Typos and clearer words are fine at any time, as long as the meaning stays the same.
