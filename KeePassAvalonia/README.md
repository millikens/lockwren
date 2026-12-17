# Lockwren

Lockwren is a cross-platform KeePass front end (Windows, macOS, Linux) built with
[Avalonia](https://avaloniaui.net/) 12 on .NET 11, following the
modernization comps. Lockwren 26.1.0 uses the KeePass 2.62 core library (`KeePassLib`, with
small changes for .NET 11 and safer saving), built without WinForms as
`KeePassLib/KeePassLib_Core.csproj`, and reads and writes standard `.kdbx` files.

Avalonia is built from source in `ThirdParty/`; there are no NuGet packages.
See `ThirdParty/README.md` for licences, changes and known vulnerabilities.

The app icon is `Assets/lockwren.ico`, copied from `branding/lockwren/`, where
`make-icons.ps1` draws it and the macOS `.icns` and PNG sizes. The project,
assembly and settings folder keep the `KeePassAvalonia` name, so existing
settings still load.

## Build and run

```
dotnet build KeePassAvalonia.slnx -c Release
dotnet KeePassAvalonia\bin\Release\net11.0\KeePassAvalonia.dll [database.kdbx] [--theme=system|light|dark]
```

`KeePassAvalonia.Tests` holds the security and data-safety tests (Windows only):
`dotnet run --project KeePassAvalonia.Tests -c Release`. They use made-up data,
their own settings and their own clipboard.

`Tools/SampleDb` writes a throwaway database with made-up entries for trying
the UI: `dotnet Tools\SampleDb\bin\Release\net11.0\SampleDb.dll test.kdbx <password>`.

## What it does

- Unlock with master password and/or key file; create new databases
  (Argon2id, KeePass's default parameters)
- Sidebar with groups and smart views: expiring soon, weak and reused passwords
- Search as you type across title, username, website, notes, tags and group
- Details panel with copy buttons; Open website only for http(s) links
- Clipboard is cleared after 12 s if it still holds the copied value; on
  Windows, copied values are kept out of clipboard history and cloud sync.
  This includes Ctrl+C in text boxes
- Saves write a new file and then swap it in, so a crash or a full disk leaves
  the old one intact. If the file was changed elsewhere it asks first, and can
  merge both versions
- Offers stronger key settings when a database has weak ones
  (`WarnWeakKeySettings` in the settings file)
- Entry editor with inline password generator and strength meter; edits
  keep the previous version in the entry's history
- Delete to the recycle bin (permanent delete asks first)
- Auto-lock after 5 minutes without input (`AutoLockMinutes`), and on Windows
  also when Windows is locked or the computer sleeps (`LockWithSystem`). Changes
  that aren't saved yet are kept behind the lock screen
- Follows the OS light/dark setting, or `Theme` in
  `%APPDATA%\KeePassAvalonia\settings.json`

## Not yet

Compared with classic KeePass this does not yet have: auto-type, attachments
and custom-field editing (they are preserved), group editing, OTP codes,
import/export, triggers, plugins, database settings
(changing the master key or KDF), and translations.
