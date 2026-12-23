# Localization - BLEUnlock Windows Port

How the app's text is organised, and how to add or update a language.

---

## How it works

| Part | Where | What it does |
|------|-------|--------------|
| English text | `src/BLEUnlock/Lib/Localization/Strings.resx` | Every string the app shows, by key, with a note for translators (where it appears, what `{0}` stands for) |
| Translations | `src/BLEUnlock/Lib/Localization/Strings.<language>.resx` | One file per language; built into a satellite assembly (`<language>/BLEUnlock.resources.dll`) |
| `IStrings` / `ResourceStrings` | `src/BLEUnlock/Lib/Localization/` | Looks up text by key: `_strings[Text.LockNow]`, `_strings.Format(Text.UpdateAvailableMessage, version)` |
| `Text` | `src/BLEUnlock/Lib/Localization/Text.cs` | One typed key per entry in `Strings.resx`, named after it (`lock_now` is `Text.LockNow`) |
| Export / import scripts | `tools/Export-Strings.ps1`, `tools/Import-Strings.ps1` | Move text between the `.resx` files and CSV files for translators |

- **Language choice:** the Windows display language, as the macOS app follows macOS. Anything not translated shows in English.
- **Keys** are the macOS app's own (`lock_now`, `update_available_message`, …) where the string exists there, so the Mac's translations were imported directly. Windows-only strings have their own keys.
- **Code:** classes that show text take `IStrings` in their constructor; `AppServices` passes them `ResourceStrings`, for the Windows display language. Nothing reads it statically; windows get their text through their view models.
- **Numbers** in the text are formatted for the language (Swedish writes `−52`, with a real minus sign).

### Status (2026-12-22)

Every language has all 137 strings. Two kinds of translation:

- **Done:** the macOS app's human translations (its `Localizable.strings` and About box), imported wherever its English matches this app's English.
- **Draft:** AI translations of everything else, made on 2026-12-12, 2026-12-13 and 2026-12-22 and not yet checked by a speaker of the language. They show in the app like any other translation; the export lists them as `draft` so a reviewer can find them.

| Language | Done | Draft | Of |
|----------|-----:|------:|---:|
| Chinese, Simplified (`zh-Hans`) | 55 | 82 | 137 |
| Japanese (`ja`) | 49 | 88 | 137 |
| Danish (`da`), German (`de`), Norwegian Bokmål (`nb`), Swedish (`sv`), Turkish (`tr`) | 39 | 98 | 137 |

On 2026-12-13 the Status Window's 22 strings were removed, along with 3 status lines only it showed ("Waiting for device...", "Reading the name of …", "Stopped monitoring …"), and 13 were added for following devices by name and describing devices without a name. On 2026-12-22 one was added: "Not seen since wake", the tray status after the PC wakes (or Bluetooth comes back) until a monitored device has been seen close again; every language has a draft of it. Later that day another: "Update Unlock Support…", the tray menu item shown when the installed sign-in plug-in came from an older copy of the app; every language has a draft of it too.

The drafts reuse the Mac translations' wording where the meaning is the same (German "Passwort setzen…", Japanese アンロック and 画面復帰) and Windows' own terms elsewhere (German "Infobereich der Taskleiste", Japanese "タスクバーの通知領域"). Points a reviewer should look at:

- **German** uses "Passwort", as the Mac translations do, rather than Windows' "Kennwort"; "Testlauf" for dry run.
- **Japanese** keeps the Mac's アンロック rather than Windows' ロック解除; the dry-run "Would …" lines read "… (ドライラン)".
- **Turkish** About credits put the names in brackets ("BLEUnlock (Takeshi Sone)") to avoid suffixes on them.
- **"Lock Settings"** is still English in Danish, Norwegian, Swedish and Turkish: the Mac translations left it untranslated, and it was imported as done.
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

- **Adding text:** add a key to `Strings.resx` (English text plus a note for translators) and a matching line to `Localization/Text.cs` (`public static readonly TextKey LockNow = new("lock_now");`), then use `_strings[Text.LockNow]` in code, or `_strings.Format(Text.Key, …)` when the text has `{0}` placeholders (a window gets it through its view model). Never write UI text as a literal. If you forget the `Text.cs` line, the tests print it for you.
- **Changing English:** edit `Strings.resx`. Existing translations become `outdated` in the export.
- **Removing text:** remove the key from `Strings.resx`, from every `Strings.<language>.resx` and from `Text.cs`.
- **Tests** (`src/BLEUnlock/Test/Localization/StringsTests.cs`) fail when:
  - `Text.cs` and `Strings.resx` don't list the same keys, or a key in `Text.cs` isn't named after its `.resx` key;
  - a key in `Text.cs` isn't used anywhere in the code (every project's `Lib` folder);
  - a translation uses a key that isn't in `Strings.resx`, or changes the `{0}` placeholders;
  - a translation doesn't record the English it was made from.
- **Tests and language:** tests pass `TestStrings.English` (in `TestDoubles.cs`), so they assert English text on any Windows language.

---

Last updated: 2026-12-12
