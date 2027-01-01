# Design requirements: architecture

How the code should be built. The principles behind this are MVVM (the views show, the view models decide) and SOLID (small parts with one job each, which depend on interfaces rather than on each other).

These are checked on the pull request. "Must" allows no exception, "should" allows one with a reason, and "prefer" is a preference. More in the [README](../README.md#design-requirements).

[`ARCHITECTURE.md`](../../ARCHITECTURE.md) describes the code as it is. How code is formatted and written is in [`CONTRIBUTING.md`](../../../CONTRIBUTING.md#code-style) and `.editorconfig`.

---

## Shared code and platforms

*One set of rules, texts and tests for every platform.*

- **DES-1:** The model and the view models must build without any platform's own APIs, as plain `net11.0`. (compiler)
- **DES-2:** They should not assume a platform in their names, comments, log lines or tests either: "The system refused the lock", not "Windows refused the lock". Something that really is about one platform may name it, for example a nearby device that is a Windows PC.
- **DES-3:** What shared code needs from the system must go through an interface in the model. The platform's library implements it.
- **DES-4:** References must go one way. The app refers to the view models and to the platform's libraries. Both may refer to the model, but never to each other. A test project should refer only to the project it tests and what that one builds on.

## Views and view models

*Everything the app decides can be tested without a window.*

- **DES-5:** A view should only show what a view model gives it, and pass on what the user does. The menu's entries, their texts, and whether they are ticked or gray are the view model's.
- **DES-6:** Code that only calls the system may be left out of the coverage, with the reason in `Justification`. A decision in it should be moved out and tested.
- **DES-7:** Every text that the app shows must come from `IStrings`, so that it can be translated. The log is the exception, and always in English.

## Parts and how they connect

*One part can be changed without reading all the others.*

- **DES-8:** A class should get what it needs through its constructor. Only the app's composition root (`AppServices`) creates services, and nothing looks them up.
- **DES-9:** An interface should have a reason: the system is behind it, there is more than one implementation, a test needs a stand-in, or its users should see only a part. "Every class has one" isn't a reason.
- **DES-10:** Code that depends on the time should be given its clock and its waiting, so that a test never waits for real time. A default for the real ones is fine.
- **DES-11:** The settings must be changed only through `ISettingsService.Change`, which checks, saves and reports each change.

## The path from a signal to a lock

*One place shows what happens in which order, because a mistake here locks people out or leaves the computer open.*

- **DES-12:** The path must run on one thread and in a written order: monitor, engine, unlocker, and then the parts that react.
- **DES-13:** Prefer one listener, given to a step with `Listen`, to an `event`. An `event` is for news that several parts need and whose order doesn't matter.
- **DES-14:** A new reaction to a lock or unlock should be a class of its own that implements `IAutomationReaction`, and one more entry in the list in `AppServices`. The engine and the unlocker don't change for it.

## Saved settings

*Every version can read what any other version saved. What users can expect is in [`settings.md`](../functional/settings.md).*

- **DES-15:** The name, type, unit and meaning of a saved setting must never change. Something different gets a new name, and `RetiredSettings` converts the old one.
- **DES-16:** The number of a choice, such as one of `OtherLockUnlock`, must never be used again for something else.
- **DES-17:** If a file holds both the old and the new name of a setting, the new one must count.
- **DES-18:** The tests must read a settings file from every release, with made-up devices, and a made-up file from the future. Each release adds its own file to `ReleasedSettings`.
