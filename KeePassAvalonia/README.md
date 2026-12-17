# KeePass (Avalonia)

A cross-platform KeePass front end (Windows, macOS, Linux) built with
[Avalonia](https://avaloniaui.net/) 12 on .NET 11, following the
modernization comps. It uses the unchanged KeePass 2.62 core library
(`KeePassLib`), built without WinForms as `KeePassLib/KeePassLib_Core.csproj`,
and reads and writes standard `.kdbx` files.

Only MIT-licensed Avalonia packages are used (no Avalonia Accelerate
components), so the app stays GPL-compatible.

## Build and run

```
set AVALONIA_TELEMETRY_OPTOUT=1
dotnet build KeePassAvalonia.slnx -c Release
dotnet KeePassAvalonia\bin\Release\net11.0\KeePassAvalonia.dll [database.kdbx] [--theme=system|light|dark]
```

`AVALONIA_TELEMETRY_OPTOUT=1` turns off Avalonia's anonymous build-time
telemetry (the `Avalonia.BuildServices` package); it has no effect on the
built app.

`Tools/SampleDb` writes a throwaway database with made-up entries for trying
the UI: `dotnet Tools\SampleDb\bin\Release\net11.0\SampleDb.dll test.kdbx <password>`.

## What it does

- Unlock with master password and/or key file; create new databases
  (Argon2id, KeePass's default parameters)
- Sidebar with groups and smart views: expiring soon, weak and reused passwords
- Search as you type across title, username, website, notes, tags and group
- Details panel with copy buttons; Open website only for http(s) links
- Clipboard is cleared after 12 s if it still holds the copied value; on
  Windows, copied values are kept out of clipboard history and cloud sync
- Entry editor with inline password generator and strength meter; edits
  keep the previous version in the entry's history
- Delete to the recycle bin (permanent delete asks first)
- Auto-lock after 5 minutes without input (not while there are unsaved
  changes); follows the OS light/dark setting, or `Theme` in
  `%APPDATA%\KeePassAvalonia\settings.json`

## Not yet

Compared with classic KeePass this does not yet have: auto-type, attachments
and custom-field editing (they are preserved), group editing, OTP codes,
import/export, synchronisation, triggers, plugins, database settings
(changing the master key or KDF), and translations.
