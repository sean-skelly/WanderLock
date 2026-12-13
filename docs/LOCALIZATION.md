# Localization - BLEUnlock Windows Port

How the app's text is organised, and how to add or update a language.

---

## How it works

| Part | Where | What it does |
|------|-------|--------------|
| English text | `src/BLEUnlockWin/Localization/Strings.resx` | Every string the app shows, by key, with a note for translators (where it appears, what `{0}` stands for) |
| Translations | `src/BLEUnlockWin/Localization/Strings.<language>.resx` | One file per language; built into a satellite assembly (`<language>/BLEUnlockWin.resources.dll`) |
| `IStrings` / `ResourceStrings` | `src/BLEUnlockWin/Localization/` | Looks up text by key: `_strings.T("lock_now")`, `_strings.T("update_available_message", version)` |
| `TExtension` | `src/BLEUnlockWin/Localization/TExtension.cs` | The same text in XAML: `Text="{loc:T heading_status}"` |
| Export / import scripts | `tools/Export-Strings.ps1`, `tools/Import-Strings.ps1` | Move text between the `.resx` files and CSV files for translators |

- **Language choice:** the Windows display language, as the macOS app follows macOS. Anything not translated shows in English.
- **Keys** are the macOS app's own (`lock_now`, `update_available_message`, …) where the string exists there, so the Mac's translations were imported directly. Windows-only strings have their own keys.
- **Code:** classes that show text take `IStrings` in their constructor; the container provides `ResourceStrings` for the Windows display language. Only the XAML extension reads it statically, set once at startup.
- **Numbers** in the text are formatted for the language (Swedish writes `−52`, with a real minus sign).

### Status (2026-12-12)

The macOS app's human translations (its `Localizable.strings` and About box) were imported wherever its English matches this app's English. The rest shows in English until translated.

| Language | Translated | Of |
|----------|-----------:|---:|
| Chinese, Simplified (`zh-Hans`) | 55 | 147 |
| Japanese (`ja`) | 49 | 147 |
| Danish (`da`), German (`de`), Norwegian Bokmål (`nb`), Swedish (`sv`), Turkish (`tr`) | 39 | 147 |

Run `./tools/Export-Strings.ps1` for the current figures.

---

## Translating

The scripts need PowerShell 7 (`pwsh`). Run them from the repository root.

### Update an existing language

1. **Export** what still needs work:
   ```powershell
   ./tools/Export-Strings.ps1 -Language de -ToDo
   ```
   This writes `Strings.de.csv` in the current folder. Without `-ToDo` every string is listed.

2. **Translate** in Excel (save as *CSV UTF-8*) or any text editor. Only fill in or correct the **Translation** column.

   | Column | Meaning |
   |--------|---------|
   | Key | The string's key; don't change it |
   | English | The English text |
   | Translation | The translation; empty means "show English" |
   | Status | `missing` (not translated), `outdated` (the English changed since it was translated), `done` |
   | Note | Where the string appears and what `{0}`, `{1}`… stand for |

   Keep every `{0}`, `{1}`… placeholder; they can move within the sentence.

3. **Import** the CSV:
   ```powershell
   ./tools/Import-Strings.ps1 ./Strings.de.csv
   ```
   Rows with a translation are written to `Strings.de.resx`; empty rows leave it unchanged. A row is skipped, with a warning, if its key is unknown or its placeholders differ from the English.

4. **Check** with the tests, then rebuild:
   ```powershell
   dotnet test src\BLEUnlockWin.Tests\BLEUnlockWin.Tests.csproj --verbosity minimal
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

Each translated entry records the English it was translated from (its `.resx` comment starts with `en: `). When a developer changes the English, the export marks that translation `outdated`; it is still shown until it is updated.

To see the app in another language, change the Windows display language (Settings › Time & language › Language & region) and restart the app.

---

## For developers

- **Adding text:** add a key to `Strings.resx` (English text plus a note for translators), then use `_strings.T("key")` in code or `{loc:T key}` in XAML. Never write UI text as a literal.
- **Changing English:** edit `Strings.resx`. Existing translations become `outdated` in the export.
- **Removing text:** remove the key from `Strings.resx` and from every `Strings.<language>.resx`.
- **Tests** (`src/BLEUnlockWin.Tests/Localization/StringsTests.cs`) fail when:
  - code uses a key that has no English text;
  - an English key isn't used anywhere in the code;
  - a translation uses a key that isn't in `Strings.resx`, or changes the `{0}` placeholders;
  - a translation doesn't record the English it was made from.
- **Tests and language:** tests pass `TestStrings.English` (in `TestDoubles.cs`), so they assert English text on any Windows language.

---

Last updated: 2026-12-12
