# Localization - BLEUnlock Windows Port

How the app's text is organised, and how to add or update a language.

---

## How it works

| Part | Where | What it does |
|------|-------|--------------|
| English text | `src/BLEUnlock/Lib/Localization/Strings.resx` | Every string the app shows, by key, with a note for translators (where it appears, what `{0}` stands for) |
| Translations | `src/BLEUnlock/Lib/Localization/Strings.<language>.resx` | One file per language; built into a satellite assembly (`<language>/BLEUnlock.resources.dll`) |
| `IStrings` / `ResourceStrings` | `src/BLEUnlock/Lib/Localization/` | Looks up text by key: `_strings[Text.WhenAway]`, `_strings.Format(Text.UpdateAvailableMessage, version)` |
| `Text` | `src/BLEUnlock/Lib/Localization/Text.cs` | One typed key per entry in `Strings.resx`, named after it (`when_away` is `Text.WhenAway`) |
| Export / import scripts | `tools/Export-Strings.ps1`, `tools/Import-Strings.ps1` | Move text between the `.resx` files and CSV files for translators |

- **Language choice:** the Windows display language, as the macOS app follows macOS. Anything not translated shows in English.
- **Keys** are the macOS app's own (`do_not_lock`, `update_available_message`, …) where the string exists there, so the Mac's translations were imported directly. Windows-only strings have their own keys.
- **Code:** classes that show text take `IStrings` in their constructor; `AppServices` passes them `ResourceStrings`, for the Windows display language. Nothing reads it statically; windows get their text through their view models.
- **Numbers** in the text are formatted for the language (Swedish writes `−52`, with a real minus sign).

### Status (2026-12-29)

Every language has all 156 strings. Two kinds of translation:

- **Done:** the macOS app's human translations (its `Localizable.strings` and About box), imported wherever its English matches this app's English.
- **Draft:** AI translations of everything else, made on 2026-12-12, 2026-12-13, from 2026-12-22 to 2026-12-24, and on 2026-12-28 and 2026-12-29, and not yet checked by a speaker of the language. They show in the app like any other translation; the export lists them as `draft` so a reviewer can find them. Also drafts: the Mac translations corrected on 2026-12-24 (see below).

| Language | Done | Draft | Of |
|----------|-----:|------:|---:|
| Chinese, Simplified (`zh-Hans`) | 39 | 117 | 156 |
| Japanese (`ja`) | 32 | 124 | 156 |
| Danish (`da`) | 23 | 133 | 156 |
| Swedish (`sv`) | 20 | 136 | 156 |
| Norwegian Bokmål (`nb`) | 19 | 137 | 156 |
| German (`de`) | 17 | 139 | 156 |
| Turkish (`tr`) | 16 | 140 | 156 |

On 2026-12-13 the Status Window's 22 strings were removed, along with 3 status lines only it showed ("Waiting for device...", "Reading the name of …", "Stopped monitoring …"), and 13 were added for following devices by name and describing devices without a name. On 2026-12-22 one was added: "Not seen since wake", the tray status after the PC wakes (or Bluetooth comes back) until a monitored device has been seen close again; every language has a draft of it. Later that day another: "Update Unlock Support…", the tray menu item shown when the installed sign-in plug-in came from an older copy of the app; every language has a draft of it too. On 2026-12-23 two were added: "Unlock with Devices Recognised by Name", an Unlock Settings checkbox, and its tooltip; every language has drafts of both. On 2026-12-24 five were added for the screensaver used instead of a lock ("Started the screensaver", "Screensaver last started" and the notifications), which is no longer called a lock; every language has drafts of them.

On 2026-12-28 the tray menu was regrouped (PLAN §6 decision 17). 27 strings were taken out and 24 put in; four of those keep the key of a string they replace. The new ones have drafts in every language. Most of the menu names that went were human translations from the Mac app, so each language has 13 to 15 fewer of those. Lines that show a value are one string each, so a translation can put the value and the brackets where its language wants them. Later that day two were added for identifying nearby devices ("Identify Nearby Devices", "Stop Identifying (1 of 3)"); every language has drafts of both. Then one for unnamed Windows devices, "Windows PC", also with drafts, five for the log, and "Unlock the PC (once the display is on)".

On 2026-12-29 three were added for removing the stored password ("Remove Password", a button in the Set Password dialog, and its two messages), and the note in the Set Password dialog changed, since only Windows and administrators can read the password now; every language has drafts of all four. Later that day three more: "No signal for {0} s", the tray status while a monitored device is silent, "Last unlock", and "Unlock the PC (needs update)"; also drafts in every language.

On 2026-12-24 the drafts were checked against the terms Windows uses in each language, and 100 strings were corrected, all left as drafts. Where Windows and the Mac translations differ, the app now uses Windows' word in every string, the Mac translations included:

- **German** "Kennwort" (not the Mac's "Passwort"); the menu item is "Kennwort festlegen…".
- **Japanese** ロック解除 (not the Mac's アンロック), in every string.
- **Turkish** "cihaz" (not "aygıt"), "parola" (not "şifre", which also clashed with "şifrelenerek", encrypted) and "güncelleştirme" (not "güncelleme").

The same check corrected mistakes in the Mac translations: typos and untranslated words (Norwegian "minutn", "kcanning…"; German "seconds", "Scanning"; Danish and Norwegian "seconder"; Swedish "updatering"), wrong meanings (Swedish "Signal not detected" read "no device detected"; Chinese 未检测到信息 read "no information detected"; Turkish "Wake on Proximity"), and two Japanese notifications that said "Mac" instead of PC.

The drafts keep Windows' own terms elsewhere too (German "Infobereich der Taskleiste", Japanese "タスクバーの通知領域"). Points a reviewer should look at:

- **German** "Testlauf" for dry run.
- **Japanese** keeps the Mac's 画面復帰 for waking the screen; the dry-run "Would …" lines read "… (ドライラン)".
- **Turkish** About credits put the names in brackets ("BLEUnlock (Takeshi Sone)") to avoid suffixes on them.
- **"Away Below" and "Back Above"** in every language: whether they read naturally as "counts as away below this signal level" and "counts as back above it".
- **"Find My accessory"** uses Apple's own name for Find My in each language (German „Wo ist?“, Japanese 「探す」, Chinese “查找”, Danish Find, Swedish Hitta, Norwegian Hvor er, Turkish Bul); "Fast Pair" and "Tile" stay in English.

Run `./tools/Export-Strings.ps1` for the current figures.

---

## Translating

The scripts need PowerShell 7 (`pwsh`). Run them from the repository root.

### Update an existing language

1. **Export** what still needs work:
   ```powershell
   ./tools/Export-Strings.ps1 -Language de -ToDo
   ```
   This writes `Strings.de.csv` in the current folder: with `-ToDo`, the missing, outdated and draft strings; without it, every string.

2. **Translate** in Excel (save as *CSV UTF-8*) or any text editor. Only fill in or correct the **Translation** column.

   | Column | Meaning |
   |--------|---------|
   | Key | The string's key; don't change it |
   | English | The English text |
   | Translation | The translation; empty means "show English" |
   | Status | `missing` (not translated), `outdated` (the English changed since it was translated), `draft` (a machine or AI translation nobody has checked yet), `done` (checked) |
   | Note | Where the string appears and what `{0}`, `{1}`… stand for |

   Keep every `{0}`, `{1}`… placeholder; they can move within the sentence.

   **Reviewing drafts:** correct the Translation if needed, then change its Status to `done`. A row left as `draft` stays a draft after the import.

3. **Import** the CSV:
   ```powershell
   ./tools/Import-Strings.ps1 ./Strings.de.csv
   ```
   Rows with a translation are written to `Strings.de.resx`; empty rows leave it unchanged. A row is skipped, with a warning, if its key is unknown or its placeholders differ from the English.
   To import machine or AI translations, add `-Draft`: every imported row is then marked as a draft, whatever its Status column says.

4. **Check** with the tests, then rebuild:
   ```powershell
   dotnet test src\BLEUnlock\Test\BLEUnlock.Test.csproj --verbosity minimal
   ```

### Add a new language

The same steps with the new language's name (a .NET culture name such as `fr`, `es`, `pt-BR`):

```powershell
./tools/Export-Strings.ps1 -Language fr      # every string "missing"
# translate Strings.fr.csv
./tools/Import-Strings.ps1 ./Strings.fr.csv  # creates Strings.fr.resx
```

No code changes are needed: the build picks up the new file. Add the language to `Translations_ExistForTheMacLanguages` in `StringsTests.cs`, which lists the expected languages.

### Outdated translations

Each translated entry records the English it was translated from (its `.resx` comment starts with `en: `). A draft also ends the comment with a `[draft]` line. When a developer changes the English, the export marks that translation `outdated`; it is still shown until it is updated.

To see the app in another language, change the Windows display language (Settings › Time & language › Language & region) and restart the app.

---

## For developers

- **Adding text:** add a key to `Strings.resx` (English text plus a note for translators) and a matching line to `Localization/Text.cs` (`public static readonly TextKey LockNow = new("when_away");`), then use `_strings[Text.WhenAway]` in code, or `_strings.Format(Text.Key, …)` when the text has `{0}` placeholders (a window gets it through its view model). Never write UI text as a literal. If you forget the `Text.cs` line, the tests print it for you.
- **Changing English:** edit `Strings.resx`. Existing translations become `outdated` in the export.
- **Removing text:** remove the key from `Strings.resx`, from every `Strings.<language>.resx` and from `Text.cs`.
- **Tests** (`src/BLEUnlock/Test/Localization/StringsTests.cs`) fail when:
  - `Text.cs` and `Strings.resx` don't list the same keys, or a key in `Text.cs` isn't named after its `.resx` key;
  - a key in `Text.cs` isn't used anywhere in the code (every project's `Lib` folder);
  - a translation uses a key that isn't in `Strings.resx`, or changes the `{0}` placeholders;
  - a translation doesn't record the English it was made from.
- **Tests and language:** tests pass `TestStrings.English` (in `TestDoubles.cs`), so they assert English text on any Windows language.

---

Last updated: 2026-12-24
