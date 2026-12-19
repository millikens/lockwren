# Lockwren app: developer notes

This is the Lockwren app itself. The [top-level README](../README.md) covers what
Lockwren is, why it exists, and how to build and run it.

It's built with [Avalonia](https://avaloniaui.net/) 12 on .NET 11, on top of
KeePass 2.62's core library (`../KeePassLib/Lockwren.KeePassLib.csproj`, built
without Windows Forms). Avalonia is built from source in `../ThirdParty/`;
there are no NuGet packages.

## Layout

- `Views/`: the unlock screen (`UnlockView`), the database window
  (`DatabaseView`), the entry panel (`EntryPanel`) and dialogs.
- `ViewModels/`: `DatabaseViewModel` holds the open database, the sidebar,
  search and saving.
- `Services/`: settings, safe saving (`DatabaseFile`), the clipboard that
  clears itself (`SecureClipboard`, `WinClipboard`), auto-lock on Windows
  session events (`WinSession`), password strength, icons, and the checks on
  which native libraries are loaded (`SystemLibraries`).
- `Translations/`: one file per language, and `Services/Lang.cs`, which
  loads one. Every piece of English the user sees goes through `T("...")`
  (or `N(...)` when it has a count, `{l:T '...'}` in XAML). The rules are
  in [Translations/README.md](Translations/README.md).
- `Assets/lockwren.ico`: the app and window icon. It's copied from
  `../branding/lockwren/`, where `make-icons.ps1` draws it along with the macOS
  `.icns` and the PNG sizes. To change the icon, run the script, then copy the
  new `.ico` here.

## Settings

Settings are kept in `%APPDATA%\Lockwren\settings.json`, or the matching folder
on macOS and Linux. If that file doesn't exist yet, the settings from builds
made before the rename (`%APPDATA%\KeePassAvalonia\settings.json`) are read
once, and the next save writes the new file.

Most can be changed in Database > Settings:

- `Language`: a language code such as `de`, or empty to follow the
  system. `--lang=de` on the command line overrides it for one run.
- `AutoLockMinutes`: lock after this many minutes without input (default 5;
  0 never locks).
- `LockWithSystem`: on Windows, also lock when Windows locks, the computer
  sleeps or the screen turns off.
- `ProtectFromCapture`: on Windows, leave Lockwren's windows out of
  screenshots, screen recordings and screen sharing (default on).
- `AutoTypeHotkey`: on Windows, the shortcut that types the entry matching
  the window in front, from any program (default `Ctrl+Alt+A`, as in classic
  KeePass, so only one of the two can have it). It needs Ctrl or Alt plus a
  letter, digit or F-key. Leave it empty to switch it off. A new shortcut
  works from the next start.
- `WarnWeakKeySettings`: offer stronger key settings when a database has weak
  ones.
- `TrustedAutoTypeSequences`: auto-type sequences other than the usual login
  that are typed without asking on this computer: ones saved in the entry
  editor, and ones the auto-type question was told not to ask about again.
  Each is a SHA-256 hash of the entry's UUID and the exact sequence, so a
  sequence changed anywhere else is asked about again, and the file doesn't
  hold the sequences. They're kept here rather than in the database so that a
  shared or synced file can't approve its own sequences. Settings > Forget
  clears them.

Set elsewhere, or only in the file:

- `Theme`: `System`, `Light` or `Dark` (only in the file; `--theme=` on the
  command line overrides it for that run).
- `BrowserIntegration`: answer the KeePassXC-Browser extension (default off;
  switched in Database > Browser integration). `BrowserReplaced` remembers
  what was registered for each browser before (KeePassXC), to put back when
  it is switched off.

If the file can't be read, Lockwren starts with the defaults and keeps the
damaged file as `settings.json.bad`.

## Browser integration

The KeePassXC-Browser extension talks to a native messaging host named
`org.keepassxc.keepassxc_browser`. When browser integration is on, Lockwren
registers `lockwren-proxy` (built next to `Lockwren.exe`) under that name:
on Windows through `HKCU\Software\<browser>\NativeMessagingHosts`, with the
manifests in `%LOCALAPPDATA%\Lockwren\browser`; elsewhere as manifest files
in each browser's folder. The browser starts the proxy, which passes each
message to Lockwren over a pipe only the current user can open.

The protocol is KeePassXC's: a NaCl box (X25519, XSalsa20-Poly1305) per
session, connected browsers kept in the database's custom data
(`KPXC_BROWSER_<name>`), and each entry's allowed and refused sites in its
`KeePassXC-Browser Settings` custom data. So a database moves between
KeePassXC and Lockwren without connecting again. Lockwren reports itself to
the extension as KeePassXC 2.7.10, the version whose features it has.

Passkeys go the same way: the extension stands in for the browser's own
passkey support and Lockwren is the authenticator (`Services/Passkeys.cs`).
Keys are ES256 or RS256, attestation is "none", the signature counter stays
0, and the user's yes in Lockwren counts as user presence and verification.
A passkey lives in an entry's `KPEX_PASSKEY_*` fields, as KeePassXC keeps it
(the private key as protected PKCS#8 PEM), so passkeys made in either app
work in the other, except KeePassXC's Ed25519 ones: .NET can't sign with
Ed25519, so Lockwren leaves those out when a site asks. A page may use a
passkey only over https and only for its own host or a parent domain of it,
never for a domain anyone can have a site under (`com`, `co.uk`,
`github.io`), as the Public Suffix List says (`Data/public_suffix_list.dat`,
from publicsuffix.org, under the Mozilla Public License 2.0).

## Version

The version is set once, in `Directory.Build.props` at the top of the
repository (`<Version>`), for both Lockwren and lockwren-proxy. The unlock screen
reads it, and KeePassLib's version (`PwDefs.VersionString`), from the builds.
