<p align="center">
  <img src="branding/lockwren/png/lockwren-128.png" width="96" height="96" alt="Lockwren icon: a white wren with a keyhole on a blue tile">
</p>

<h1 align="center">Lockwren</h1>

<p align="center">
  The KeePass engine you already trust, with a modern, easier and better-looking app around it.<br>
  Windows, macOS and Linux · .NET 11 · Avalonia · opens and saves standard <code>.kdbx</code> files
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/main-dark.png">
    <img src="docs/screenshots/main-light.png" width="860" alt="Lockwren's main window: groups and smart views in a sidebar, the entry list, and the selected First Example Bank entry with its username, a strong password, website, expiry date, tags, notes and a hidden PIN field">
  </picture>
</p>

<p align="center">
  <b><a href="https://lockwren.org">🌐 lockwren.org</a></b>: the website, with downloads for every platform.<br>
  <b><a href="https://lockwren.org/guide/">📖 Read the user guide</a></b>: how to use every feature, step by step, with pictures.
</p>

---

## Why Lockwren

I've trusted KeePass with my passwords for years. It's open source, it works
offline, nobody holds my vault but me, and its encryption has stood up to
scrutiny for over two decades. I didn't want to give any of that up.

But the app around that engine shows its age: a Windows Forms window built on
the .NET Framework, dense menus and dialogs, and no real home on macOS or
Linux. Lockwren keeps KeePass's core and replaces everything you look at:

- **The same security.** The encryption, key derivation and `.kdbx` file
  format come from KeePass's own library, `KeePassLib` 2.62, not a
  reimplementation. Your existing databases open as they are, and KeePass and
  other KeePass apps can still open them.
- **Easier to use.** One window with a sidebar, search as you type, and an
  entry panel you view and edit in place. Changes save on their own. Common
  jobs take one click instead of a trip through menus and dialogs.
- **Nicer to look at.** A clean Windows 11-style design that follows your
  light or dark setting, with a calm unlock screen.
- **Up to date.** .NET 11 and the Avalonia UI toolkit, so one codebase runs on
  Windows, macOS and Linux.

I started Lockwren because I couldn't find what I wanted out there: KeePass's
security in an app that feels like it belongs on a computer today. So I'm
building it. I hope someone else finds it useful too.

## A look around

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/unlock.png" alt="The unlock screen: the Lockwren logo on a blue panel beside the database picker and master password field"></td>
    <td width="50%"><img src="docs/screenshots/weak-passwords.png" alt="The Weak passwords view listing three entries, with the selected one rated weak"></td>
  </tr>
  <tr>
    <td><b>Unlock</b> with your master password, a key file or both. Recent databases are one click away.</td>
    <td><b>Needs attention:</b> smart views find weak, reused and expiring passwords for you.</td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/screenshots/main-light.png" alt="The main window in the light theme"></td>
    <td width="50%"><img src="docs/screenshots/main-dark.png" alt="The main window in the dark theme"></td>
  </tr>
  <tr>
    <td><b>Light</b> and <b>dark</b> themes follow your system setting, or pick one yourself.</td>
    <td>Copy usernames and passwords in one click. The clipboard clears itself after 12 seconds.</td>
  </tr>
</table>

<sub>Screenshots show a sample database with made-up entries.</sub>

## What stays from KeePass

Lockwren 27.1.0 is built on **KeePass 2.62** by Dominik Reichl.

- `KeePassLib/` is the KeePass 2.62 source, imported unmodified in the first
  commit (`0f0dbde`). Since then it has changed in 21 files: about 670 lines
  added, and about 830 removed, nearly all of them network code. The changes:
  - Replace .NET Framework and Windows Forms pieces that don't exist on .NET 11.
  - Let a slow key derivation be cancelled, in place of `Thread.Abort`.
  - Make saving safer: write a new file, then swap it in. A save works on its
    own copy of the data, checks once more just before the swap that nobody
    else saved meanwhile, and on Linux and macOS keeps the file's permissions.
  - Fix findings from security reviews: a damaged or crafted file could make
    the reader set aside far more memory than the file holds.
  - Remove the code that opened and saved databases over the network (HTTP,
    WebDAV and FTP).

  The encryption ciphers, key derivation and file format code are KeePass's.
  To see every line that changed, run `git diff 0f0dbde -- "KeePassLib/*.cs"`.
- Everything else from KeePass 2.62 (the classic app, its solutions, docs,
  build scripts and translations) is in [KeePass-2.62/](KeePass-2.62/README.md),
  kept for reference and comparison. Lockwren doesn't build or use it.
- Like KeePass, the app uses **no NuGet packages**. The UI toolkit is built
  here from source, with its network code removed. See
  [ThirdParty/README.md](ThirdParty/README.md) for what is bundled, the
  licenses, and the few prebuilt native graphics libraries, with their
  checksums.

## What Lockwren adds

- Unlock with a master password, a key file or both, or create a new database
  with Argon2id and KeePass's default settings.
- A sidebar of groups, plus smart views for entries that are expiring soon,
  weak, or reused.
- Search as you type across title, username, website, notes, tags and group.
- An entry panel that views and edits in place, with a password generator and
  strength meter. Every edit keeps the previous version in the entry's history,
  where you can look back at it and restore it.
- Auto-save, with Undo for moves and deletes. If the file changed somewhere
  else, it asks first and can merge both versions.
- Copied passwords are cleared from the clipboard after 12 seconds. On
  Windows they also stay out of clipboard history and cloud clipboard sync,
  and on a Mac they stay off Universal Clipboard.
- Locks after 5 minutes without input, counting time asleep, and also when
  the computer locks or sleeps. Unsaved changes wait
  behind the lock screen. On Windows and Mac, its windows are also hidden
  from screenshots and screen sharing, and on a Mac other apps can't read
  what's typed into a password box.
- Unlock with Windows Hello or Touch ID, once switched on in Settings and
  the master password has opened the database on that computer. The key is
  kept encrypted for Windows Hello or Touch ID to give back, never the
  password, and the master password is asked for again every two weeks.
  On a Mac the kept key is protected by the Mac's password until Lockwren
  is signed for Mac ([why](docs/user-guide/locking-and-security.md#whats-kept-and-how-safe-it-is)).
- Offers stronger key settings when a database has weak ones.
- Browser integration through the KeePassXC-Browser extension (Chrome, Edge,
  Brave, Vivaldi, Firefox), switched on under Database › Browser
  integration. Lockwren answers the extension in KeePassXC's place and asks
  before a site gets a login.
- Several databases open at once, such as your own and your team's, each
  with its own file and master password. Search and Needs attention cover
  them all, and one unlock can open them together, compatible with
  KeePassXC's AutoOpen ([how](docs/user-guide/several-databases.md)).
- Passkeys, through the same extension, once passkeys are turned on in its
  settings ([how](docs/user-guide/browsers-and-passkeys.md#turn-on-passkeys-in-the-extension)):
  sites can create them in Lockwren and sign you in with them, and they're
  kept in the database the way KeePassXC keeps them.
- 28 languages: most of Europe's, plus Swahili, Japanese, Chinese,
  Esperanto and Klingon. Lockwren follows the system's language or the one
  chosen in Settings. Where KeePass and KeePassXC have the language, the
  wording was checked against their own translations, so terms match what
  their users already know.
- Also there, as in classic KeePass: one-time codes, auto-type with a global
  shortcut, attachments and custom fields, changing the master key or key
  file, importing from CSV or another KeePass database, and exporting to CSV.

## User guide

The [user guide](https://lockwren.org/guide/) covers every feature in plain
language, with pictures:

- [Installing Lockwren](https://lockwren.org/guide/installing.html) ·
  [Getting started](https://lockwren.org/guide/getting-started.html) ·
  [A tour of the main window](https://lockwren.org/guide/main-window.html) ·
  [Working with entries](https://lockwren.org/guide/entries.html)
- [Groups, search and Needs attention](https://lockwren.org/guide/groups-and-search.html) ·
  [One-time codes](https://lockwren.org/guide/one-time-codes.html) ·
  [Auto-type](https://lockwren.org/guide/auto-type.html) ·
  [Browsers and passkeys](https://lockwren.org/guide/browsers-and-passkeys.html)
- [Locking and security](https://lockwren.org/guide/locking-and-security.html) ·
  [Importing and exporting](https://lockwren.org/guide/import-export.html) ·
  [Saving and syncing](https://lockwren.org/guide/saving-and-sync.html) ·
  [Several databases at once](https://lockwren.org/guide/several-databases.html)
- [Sharing one database](https://lockwren.org/guide/sharing.html) ·
  [Settings](https://lockwren.org/guide/settings.html) ·
  [Keyboard shortcuts](https://lockwren.org/guide/keyboard-shortcuts.html) ·
  [Questions and problems](https://lockwren.org/guide/troubleshooting.html)

You can also read it here on GitHub, in [docs/user-guide](docs/user-guide/README.md).

## Status

Lockwren is new, so set your expectations accordingly:

- **Mac and Linux have had less use than Windows.** Their tests run after
  every change, and each Mac and Linux download is installed and started
  before it's published, but nobody has checked everything on a real Mac or
  Linux desktop yet. Auto-type works on Windows only.
- **It hasn't had an independent security audit.** The database engine is
  KeePass's, but the app around it is new code. An in-house review in
  December 2026 found 52 problems, now fixed or explained:
  [docs/security-review-2026-12.md](docs/security-review-2026-12.md).
- **The translations are new.** Native speakers haven't reviewed them yet.
  If something reads wrong in your language, please
  [open an issue](https://github.com/millikens/lockwren/issues).
- **Keyboard and screen readers:** every window is checked automatically, in
  every language, for text that's cut off, controls Tab can't reach and
  controls without a name for screen readers, but it has only been tried
  briefly with a real screen reader (Narrator):
  [docs/accessibility-and-languages.md](docs/accessibility-and-languages.md).
- **Not there yet:** auto-type outside Windows and code-signed installers.
  Plugins are left out on purpose.

Keep a backup of your database, and keep classic KeePass at hand while
Lockwren matures.

## Download

On Windows, Lockwren is in the
[Microsoft Store](https://apps.microsoft.com/detail/9NB09HKF92HL), which
updates it for you.

Installers for Windows, macOS and Linux (x64 and arm64) are on
[lockwren.org](https://lockwren.org) and the
[Releases page](https://github.com/millikens/lockwren/releases). See
[Installing Lockwren](https://lockwren.org/guide/installing.html) for which file to pick,
and [installer/README.md](installer/README.md) for how they're built.
Lockwren never checks for updates by itself: to hear about new versions,
follow [lockwren.org/releases.xml](https://lockwren.org/releases.xml) in a
feed reader, or click **Watch › Custom › Releases** on this page. The
[Code signing policy](docs/code-signing-policy.md) explains how releases are
built and signed, who approves them, and what Lockwren does with your data
(nothing leaves your computer unless you ask).

## Build and run

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download). Nothing
else is downloaded.

```powershell
dotnet build Lockwren.slnx -c Release
dotnet Lockwren\bin\Release\net11.0\Lockwren.dll [database.kdbx] [--theme=system|light|dark]
```

The security and data-safety tests run on Windows. They use made-up data,
their own settings and their own clipboard:

```powershell
dotnet run --project Lockwren.Tests -c Release
```

To get a throwaway database with made-up entries for trying the app:

```powershell
dotnet run --project Tools\Lockwren.SampleDb -c Release -- test.kdbx <password>
```

## Repository layout

`Lockwren.slnx` builds everything Lockwren needs:

| Folder | Project | What it is |
|---|---|---|
| `Lockwren/` | `Lockwren.csproj` | The app: views, view models and services. Developer notes are in [Lockwren/README.md](Lockwren/README.md). |
| `Lockwren.Tests/` | `Lockwren.Tests.csproj` | Security and data-safety tests |
| `KeePassLib/` | `Lockwren.KeePassLib.csproj` | KeePass 2.62's core library source, built for .NET 11 without Windows Forms |
| `Tools/Lockwren.Strings/` | `Lockwren.Strings.csproj` | Collects the app's English text into `Lockwren/Translations/en.json` and checks every translation. See [Lockwren/Translations/README.md](Lockwren/Translations/README.md) |
| `Tools/Lockwren.SampleDb/` | `Lockwren.SampleDb.csproj` | Writes a sample database |
| `ThirdParty/` | | Avalonia and its dependencies, built from source |
| `branding/lockwren/` | | The app icon in every size, and `make-icons.ps1`, which draws it |
| `docs/screenshots/` | | The screenshots in this README, taken with a sample database by `dotnet run --project Lockwren.Tests -c Release -- --readme-screenshots=docs\screenshots` |
| `installer/` | | Scripts that build the installers, run by `.github/workflows/build.yml` |
| `docs/user-guide/` | | The user guide. Its pictures are made by `dotnet run --project Lockwren.Tests -c Release -- --screenshots=docs\user-guide\images` |
| `KeePass-2.62/` | | The rest of the original KeePass 2.62 source, kept for reference and not built |

## License and credits

Lockwren is free software under the **GNU General Public License, version 2
or later**, the same license as KeePass. See [LICENSE](LICENSE). KeePass's own license notice is in
[KeePass-2.62/Docs/License.txt](KeePass-2.62/Docs/License.txt).

KeePass is Copyright © 2003–2026 Dominik Reichl. Lockwren isn't made or
endorsed by the KeePass project. It's an independent app built on KeePass's
open-source library. The bundled third-party code is under MIT, BSD or similar
licenses, listed in [ThirdParty/README.md](ThirdParty/README.md).
