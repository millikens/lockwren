# Translations

Lockwren's text in other languages. Each language is one file here, named
by its code (`de.json`, `pt-BR.json`, `zh-Hans.json`), and built into the app.
Lockwren follows the system's language unless another is chosen in
Settings. Running it with `--lang=de` tries a language without changing
the setting.

## The files

The English text is the key, and the translation is the value:

```json
{
  "Cancel": "Abbrechen",
  "Couldn't save: {0}": "Speichern fehlgeschlagen: {0}",
  "{0} entries": { "one": "{0} Eintrag", "other": "{0} Einträge" }
}
```

- **`{0}`, `{1}`…** stand for things filled in, such as a file name or a
  count. Keep every one of them, in whatever order the sentence needs.
- **Counts** have one form for each plural category of the language, keyed
  by the English "other" form. English and most European languages use
  `one` and `other`; Czech, Slovak, Croatian and Romanian `one`, `few` and
  `other`; Polish, Russian and Ukrainian `one`, `few` and `many`; Japanese,
  Chinese and Klingon only `other` (see `Lang.PluralCategories`).
- **Missing text** shows in English, so a language can be partly done.
- Keep **names** as they are: Lockwren, KeePass, KeePassXC,
  KeePassXC-Browser, Windows. Keep the auto-type codes such as `{TAB}`.
- Write **keys** as the language's keyboards print them, as KeePass does:
  Strg, Umschalt and Entf in German, Suppr in French. The shortcut box in
  Settings reads the English names and the German ones (`WinHotkey.Parse`);
  another language that names Ctrl, Shift or Alt differently needs adding
  there too.
- Quotation marks are the language's own: „…“ in German, « … » in French.
- **Icons** have texts such as `Garage, garage door, carport`: the icon's name,
  then other words for it. An entry with one of these words in its title gets
  the icon, and users can search for them. The words don't have to match the
  English ones, and there can be more or fewer. Leave out words that often mean
  something else, and separate them with a comma and a space.
- Keys starting with `_` are notes for translators, not text.

`en.json` lists every text in the app. It's made from the code: after
changing any text, run

```
dotnet run --project Tools/Lockwren.Strings
```

to update `en.json` and check every language file: missing and leftover
texts, `{0}` placeholders that don't match, and plural forms. The tests in
CI run the same check (`-- --check`), which fails on any problem.

## Writing text in the code

The code is written in English, with each text the user sees wrapped so it
can be translated:

```csharp
using static Lockwren.Services.Lang;

Title = T("Settings");
error.Text = T("Couldn't read the key file: {0}", ex.Message);
status.Text = N(nCount, "{0} entry", "{0} entries");
```

and in XAML, with `xmlns:l="using:Lockwren.Services"`:

```xml
<TextBlock Text="{l:T 'Master password'}" />
<Button Content="{l:T 'Don\'t save'}" />
```

- Give `T` and `N` one plain string literal: not `$"..."`, not `"a" + "b"`.
  Put what's filled in as `{0}`, `{1}`... arguments.
- Translate whole sentences. Never glue translated pieces together: word
  order differs between languages.
- Use `N` for every count, even if the text reads fine in English for most
  numbers. Where English says something else for none ("No entries"), use
  `T` for that.
- Don't translate what isn't shown to people: file names, settings, field
  names stored in databases (`Title`, `UserName`...), auto-type
  placeholders, CSV column names, messages to the browser extension.
- Shortcuts go through `Keys("Ctrl+N")`, or `{l:Keys 'Ctrl+N'}` in XAML, so
  German shows Strg+N.
- Dates go through `ShortDate(dt)`, which follows the system's order of
  day, month and year.
- Names Lockwren writes into a new database (its first groups, the recycle
  bin) are in the user's language, as KeePass does. Nothing finds them by
  name.
- Don't compare what's on screen with English text. If code checks which
  button was clicked, compare with the same `T("...")` it put on the button.

## Who translated what

The first translations were made with AI help in December 2026, checked
against the translations of KeePass and KeePassXC, so the same things have
the same names as in the apps people know. KeePass and KeePassXC have no
Swahili, Esperanto or Klingon: Swahili was checked against the translations
of Wikipedia's software (MediaWiki) and Firefox, Esperanto against
KeePassDX, Bitwarden, Firefox and MediaWiki, and every Klingon word against
the boQwI' dictionary. Corrections from people who speak the language are
very welcome: open an issue or a pull request.
