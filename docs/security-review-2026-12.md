# Lockwren in-house security review, December 2026

## Summary

This review covered Lockwren as of commit `8986bf5` (16 December 2026),
the release that added passkeys. All 52 findings have been addressed. Most are
fixed outright. A few are mitigated or accepted, and each of those is
explained below.

| Severity | Found | Fixed | Mitigated | Fixed in part |
|---|---|---|---|---|
| High | 3 | 3 | – | – |
| Medium | 14 | 13 | 1 | – |
| Low | 33 | 32 | 1 | – |
| Info | 2 | – | – | 2 |

Severities are the reviewers'. Where a reviewer gave two ("Medium/Low"),
the table counts the higher one. D13 was found afterwards, while checking
the fixes in the running app. Two reviewers each reported four of the
problems: D3 is B2, S5 is D7, S6 is D2 and S9 is D4. Each copy is counted
above, but each problem is described once below.

**This was not an independent audit.** It was done in-house by the author,
using four AI reviewers (Claude, Fable 5.2 model, at maximum reasoning effort).
Each reviewer was given one area of the code and asked to find real,
reproducible problems. The author then checked every finding and fixed it.
AI review finds a lot, but it can miss whole classes of problems, and nobody
outside the project has checked this work. An independent audit is planned
once Lockwren has been in use for a while.

## Scope and method

Four reviewers, one area each:

- **Passkeys and one-time codes** (P): WebAuthn registration and sign-in
  through the browser extension, origin and relying-party checks, key
  handling, and TOTP parsing.
- **Desktop and auto-type** (D): global auto-type, window matching, the
  lock screen, the clipboard, native libraries, screen exposure, input
  methods.
- **Browser integration** (B): the KeePassXC-Browser protocol, the
  named-pipe server, the proxy, consent prompts and URL matching.
- **Data safety** (S): saving, merging, imports and exports, key files, and
  hostile or damaged database files.

The reviewers read the code and, where useful, ran experiments against the
real code paths. Examples: a kill in the middle of a save, a block size of
1 GiB in a crafted file, 20,000 OneDrive files checked for reparse points.
Every finding came with a location, a way to trigger it and a suggested fix.

**Not in scope:** the cryptography itself (KeePassLib's ciphers, key
derivation and file format, unchanged from KeePass 2.62), the Avalonia UI
toolkit beyond the parts Lockwren relies on for security, and the KeePassXC
browser extension.

All fixes run on Windows. 48 automated tests pass. Several tests are new and
cover findings below. The Linux and macOS fixes compile, but they have not
been run on those systems (see [Limits](#limits)).

## Findings

**Origin** says whether a problem is new in Lockwren or came from what it
builds on. Unmarked findings are in Lockwren's own code.

- **Classic:** KeePass 2.x has the same behaviour.
- **KeePassLib:** the problem is in KeePass's library code.
- **KeePassXC:** KeePassXC behaves the same way.
- **Regression:** classic KeePass handled it and Lockwren didn't.

### High

| ID | Finding | Status |
|---|---|---|
| D1 | Global auto-type trusted the window title and typed into a single match without asking. Classic does the same. | Fixed |
| B1 | A page could have another site's login offered by naming that site in its form's action address | Fixed |
| B2 | `request-autotype` typed a login for any site the caller named, with no association and no question (also D3) | Fixed |

**D1.** Matching now uses whole words, so "Bank" no longer matches
"Bankruptcy News". A browser's name at the end of the title is ignored, and a
site's host must match at a word boundary. Lockwren types without asking only
when an entry's own window rule names this window specifically and the
sequence is the default. Otherwise it shows the window title, the program and
why each entry matched, and asks. The shortcut only works when pressed on the
real keyboard: a program faking the key press, or posting the message, gets
nothing. Shortcuts that type a character on any installed keyboard layout
(AltGr combinations) are refused. If the window's title changes while the
question is up, nothing is typed. Delays in sequences are capped, and locking
stops a sequence part-way.

**B1.** The form's address now only narrows the logins offered; it never adds
any. Logins for the form's site are offered only when it is the page's own
site or a subdomain of it. If the form posts elsewhere, the access question
says so in orange.

**B2.** A browser must be connected (associated) first. The target window
must belong to a known browser, and the user is always asked.

### Medium

| ID | Finding | Status |
|---|---|---|
| P1 | A page under a public suffix (say `user.github.io`) could act for the suffix itself | Fixed |
| P2 | "Replace the passkey?" matched by display name, defaulted to Replace, and never timed out | Fixed |
| P3 | A page's `user.name` and `rp.name` were stored and shown unfiltered and unbounded | Fixed |
| D2 | Auto-type rules and sequences stored in the database were honoured but invisible, and survived import (also S6) | Fixed |
| B3 | Dismissing "Allow access?" was stored as a permanent refusal with no undo, and a lock request did the same | Fixed |
| B4 | "Disconnect" and "Replace" didn't cut off a browser that was connected at the time | Fixed |
| B5 | KeePassXC's group settings "hide from browser" and "restrict to browser" were ignored | Fixed |
| B6 | http pages were offered https entries, and a remembered Allow covered every scheme and port of the host | Fixed |
| B7 | Consent questions defaulted to yes, asserted who was asking, and queued without limit | Fixed |
| S1 | "Create new…" overwrote the key file in use before the key change was confirmed (data loss) | Fixed |
| S2 | "Don't save" closed the database while a save was still running, leaving a damaged file (data loss) | Fixed |
| S3 | The cost of opening a file came from its unauthenticated header, couldn't be cancelled, and the window couldn't be closed during a merge | Mitigated |
| S4 | On Linux and macOS, saves neither kept nor set file permissions | Fixed (untested there) |

**P1.** The [Public Suffix List](https://publicsuffix.org/) (MPL 2.0) is
now built in. A relying party that is a public suffix is refused, and so is
an entry saved for one. An origin must be plain `https://host[:port]`, with
no path, user name, query or fragment. Its host must be a DNS name, the
relying party's own host or a subdomain of it.

**P2.** An existing passkey is matched by its user handle, not its display
name. The question has no default button: "Cancel", "Replace" or "Keep both".
Clicks in the first 0.6 seconds are ignored, and the site's timeout is
respected (clamped to 30 s to 10 min). Before saving, Lockwren checks again
that the database, the connection and the entry to replace are still there.

**P3.** Names are cut to 64 characters. Control characters become spaces,
and braces become parentheses, so a name can't look like an auto-type
placeholder.

**D2.** The entry panel shows each entry's auto-type rules and any custom
sequence, and a non-default sequence is confirmed before it is typed.
Importing another database counts its rules and asks whether to keep them.

**B3.** Esc or closing the question means "no answer", and nothing is
remembered. "Remember" starts unticked. Browser integration settings have a
"Forget all" button for remembered answers. A refusal is remembered only for
the page's own site.

**B4.** Sessions belong to the connection that made them. Every request
checks that the association still exists. Disconnecting a browser ends its
sessions at once, and their keys are wiped.

**B5.** Both settings are honoured, including when inherited from a parent
group, in the format KeePassXC writes.

**B6.** An https entry isn't offered to an http page. A port must match,
including a non-default port on the page.

**S1.** A key file is never written over an existing file. A new one is
written beside it, read back as a key, then moved into place.

**S2.** Closing waits for a save that is still writing. The database is
closed only once that save has finished.

**S3.** Before opening a file, Lockwren reads its key-derivation settings
from the header. It warns, with "Don't open" as the default, when opening
would take very long or need more memory than is sensible (for example over
500 million AES rounds, over 2 GiB of Argon2 memory, or 20 times the cost of
the open database). Quitting while a merge or open is running is now possible
after a question. *Mitigated rather than fixed:* the key derivation itself
still can't be stopped once it starts. Quitting is the way out.

**S4.** A new database or key file is created readable by its owner only
(0600). Replacing a database gives the new file the old file's mode.
KeePassLib's own code for this needs Mono, so it never worked on .NET.

### Low

| ID | Finding | Status |
|---|---|---|
| P4 | Passkey prompts could be raised at will, accepted on Enter, queued without limit, and generated a key pair before consent | Fixed |
| P5 | Whether a credential exists was answered before the user was asked. KeePassXC does the same. | Fixed |
| P6 | Private keys passed through strings that can't be wiped | Fixed |
| P7 | A malformed `pubKeyCredParams` went unanswered, and both flows acted on a list taken before the prompt | Fixed |
| P8 | Passkeys KeePassXC made with Ed25519 were listed but couldn't sign | Fixed |
| P9 | A bare KeeOtp value (`key=…`) was decoded to the wrong secret with no error | Fixed |
| P10 | Steam Guard entries written by KeePassXC were refused | Fixed |
| P11 | The one-time code stopped updating after unlocking | Fixed |
| D4 | File pickers outlived the lock, so attachment saving and CSV export went ahead after it (also S9) | Fixed |
| D5 | After a lock the old view stayed reachable and could keep the whole entry tree in memory | Fixed |
| D6 | The lock screen over unsaved changes kept the database open without limit and checked the password with no delay | Fixed |
| D7 | Files planted next to the program could still be loaded into it (also S5) | Fixed |
| D8 | Clearing the clipboard was skipped whenever its sequence number had moved | Fixed |
| D9 | Screen exposure: stale taskbar previews after locking, no screen-capture protection, and the one-time code always shown. Classic handled these (regression). | Fixed |
| D10 | Revealing a password turned the input method back on, and IBus was never told a box held a password | Fixed |
| D11 | Gaps in what locks: Modern Standby, a failed session registration, the wall clock, and a half-typed master password left in the box | Fixed |
| D12 | Wildcard window rules ran a backtracking regex with no timeout on the UI thread | Fixed |
| D13 | The program's own native libraries still looked for their imports in its folder first (found while checking D7) | Fixed |
| B8 | Sessions were global, keyed by a client-chosen name and never freed, and re-keying wiped a key still in use | Fixed |
| B9 | The listener could be stopped for good, and nothing was bounded | Fixed |
| B10 | The pipe accepted remote clients, used the default impersonation level, and was named after the user name | Fixed |
| B11 | Browser registration pointed at wherever Lockwren ran from, and outlived it | Fixed |
| B12 | `delete-entry` with the recycle bin off neither deleted nor hid the entry | Fixed |
| S7 | Attachment names went to the Save dialog unsanitised. Classic sanitised them (regression). | Fixed |
| S8 | When KeePassLib saves without a transaction (rare reparse-point files), a crash mid-save left a stub, and the safety copy was never offered | Mitigated |
| S10 | A failure after the file was already replaced was reported as "not saved" | Fixed |
| S11 | CSV: formula injection, custom fields silently left out of exports, non-UTF-8 imports garbled, a partial file left after a failed export | Fixed |
| S12 | An import could stop half-way and leave pieces that were saved later | Fixed |
| S13 | A crafted file could still make the reader set aside up to 2 GiB per block (KeePassLib) | Fixed |
| S14 | Save details: a change made elsewhere during key derivation was overwritten (classic has the same gap), the save thread touched the live database, trailing bytes caused endless false conflicts, and temporary files were never cleaned up | Fixed |

Short notes on the less obvious fixes:

- **P4.** One question at a time per connection, with no default button and
  a short grace period. The key pair is made only after the user says yes.
- **P5.** When a site asks to register a passkey that already exists,
  Lockwren shows a notice before telling the site.
- **P6.** The private key goes through a `char[]` that is wiped, never a
  string.
- **P8.** Ed25519 passkeys aren't offered: .NET 11 can't sign with Ed25519.
  The README says so.
- **D5.** The view now unsubscribes from the window when it is taken down,
  and the editor drops its group list when editing ends.
- **D6.** After the third wrong password the lock screen waits before
  answering. The wait doubles each time, up to 30 seconds, and the same
  applies to the export and master-key prompts. If changes still can't be
  saved after an hour behind the lock screen, Lockwren writes them to an
  encrypted copy beside the database ("… (unsaved changes).kdbx", same
  master key). It then closes the database and says where the copy is.
- **D7.** The program's own native libraries load by full path from its
  folder. KeePassLib's optional native helper isn't shipped, so it is
  switched off and never searched for. Windows libraries come from System32
  only. .NET startup hooks are disabled, and `DOTNET_ROOT` is ignored when
  looking for the runtime.
- **D13.** Found while checking D7: with a fake `dxgi.dll` placed beside
  the program, Lockwren's window never opened. The graphics library
  (`av_libGLESv2.dll`) was loaded by full path, but the way .NET loads it
  also searches the library's own folder for its imports, and it imports
  `dxgi.dll`. Lockwren's own libraries are now loaded so their imports come
  from System32 only. With fake copies of 12 Windows DLLs placed beside
  it, Lockwren starts normally and loads every one from System32.
- **D8.** The sequence number is read while the clipboard is still open.
  When it has changed (a clipboard tool may have put the same text back), the
  text is compared by HMAC. Checking and emptying happen under one open, so
  nothing can slip in between. Copies on Linux and macOS carry the hints
  clipboard managers use to leave secrets out of their history
  (`x-kde-passwordManagerHint`, `org.nspasteboard.ConcealedType`).
- **D9.** Taskbar previews and Peek always show the app's icon. Windows
  can leave Lockwren out of screenshots, recordings and screen sharing; this
  is on by default and can be switched off in the new Settings window. The
  one-time code shows as dots until clicked.
- **D10.** On Windows, password boxes keep the input method off even when
  shown. On macOS and Linux, where typing needs one, the input method is
  told the box holds a password (IBus with the private hint) and can't
  read it. (Until the macOS tests were added on 19 December 2026, it could
  read a password while it was shown there.)
- **D11.** Lockwren locks when the display turns off (the only sign Modern
  Standby gives) and registers for suspend and resume notices. It retries the
  session registration for five minutes after sign-in. Idle time is measured
  with a clock the time of day can't move. A master password typed and left
  in the box is cleared after a minute.
- **B8–B10.** Limits: at most 4 sessions per connection, 16 connections, 8
  requests in flight, and 10 seconds per message. Inner and outer actions
  must agree, and a reused nonce is refused. The pipe is named after the
  user's SID, refuses network clients, and the proxy connects at the
  Identification level.
- **B11.** The proxy is copied to a folder under `%LOCALAPPDATA%` named
  after its hash, and browsers are pointed there.
- **S8.** The safety copy (`.saving.bak`) is now reported when the database
  next opens. *Mitigated:* for the rare files KeePassLib writes in place, a
  crash mid-save still leaves a damaged file, and the copy is how to get it
  back.
- **S11.** The export warning names everything left out and warns against
  opening the file in a spreadsheet. Changing values to defuse formulas
  would corrupt real passwords. A file that isn't UTF-8 is read as Windows
  Western European, and the user is told to check it. A failed export
  deletes its partial file.
- **S12.** Imports are built apart from the database and added in one
  step. Group nesting is capped (32 levels for CSV paths, 64 for databases),
  checked without recursion. Deleting a group puts everything back if it
  fails part-way.
- **S13.** A block over 64 MiB is refused before memory is set aside
  (KeePass writes 1 MiB blocks). The code comment for the original fix cited
  "CVE-2026-86776", an identifier that couldn't be found. It has been
  removed.
- **S14.** The file is hashed again just before the new one replaces it,
  and a change found then stops the save. The save thread works on its own
  copies of the tree and the key settings. The whole file is hashed when it
  is opened, before it is read. Old temporary save files are cleaned up at
  startup.

### Info

| ID | Finding | Status |
|---|---|---|
| B13 | Protocol notes: outer action unbound and nonces reusable; lock, generate-password and the database hash needed no association; TOTP answered for any entry; `set-login` pre-allowed the form's host; decrypted requests copied by the JSON parser | Fixed in part |
| S15 | Notes: master password text can't be wiped from memory (a regression); key-file-only databases exported without asking; `settings.json` was fragile and could only be edited by hand; multi-line paste into a custom field kept one line | Fixed in part |

**B13.** These parts are fixed:
- Actions must agree and nonces are single-use.
- Locking and generating a password need association.
- TOTP codes are given only for entries already given to that session.
- `set-login` no longer pre-allows any host.

These parts are accepted:
- `get-databasehash` stays open, as in KeePassXC. The extension needs it
  before associating, and it reveals only a hash.
- The unlock request needs only a session. It is limited to once every five
  seconds.
- The JSON parser's copy of a decrypted request can't be wiped. It holds no
  more than the response already sends back.

## Accepted risks

- **The master password exists as .NET strings while typed (S15).**
  Classic KeePass has its own secure text box. Lockwren uses the toolkit's,
  so the text can stay in memory, the page file or a crash dump after
  locking. The byte buffers built from it are wiped. A secure text box is
  future work.
- **Changing the key of a key-file-only database asks for nothing (S15).**
  Export of such a database now asks for the key file. Anyone at an unlocked
  database can read every entry anyway, so this is only a speed bump.
- **Pasting several lines into a custom field keeps the first (S15).** No
  security impact. The fix belongs in the toolkit.
- **Key derivation can't be cancelled (S3).** See above.

## Checked in the running app

After the fixes, these were checked outside the test suite, on the
Windows desktop:

- **DLL placement (D7, D13):** fake copies of 12 Windows DLLs beside the
  program, as above.
- **Startup hooks (D7):** with `DOTNET_STARTUP_HOOKS` pointing at a missing
  file, a normal .NET program crashes at start. Lockwren and its proxy
  ignore it.
- **Screen capture (D9):** the main window is excluded from capture
  (display affinity `0x11`).
- **Own libraries (D7):** loaded from the program's folder; KeePassLib's
  native helper isn't loaded.

New tests also drive the real window from outside:
- a browser through the real proxy and pipe, answering the real consent and
  passkey questions by pressing their buttons;
- the screen turning off and sleep;
- the lock screen's waits;
- the Settings window;
- opening a costly file and a database with a leftover safety copy.

A deliberately broken step (refusing the connection) made the browser test
fail, so it does exercise the dialogs.

## Limits

- **Linux and macOS fixes haven't been run there:** file permissions (S4),
  clipboard hints (D8) and IBus (D10). They compile and follow each system's
  documented interfaces.
- **The CVE identifiers in [ThirdParty/README.md](../ThirdParty/README.md)
  haven't been checked against a public database.** CVE-2026-3909,
  CVE-2026-22693 and CVE-2026-58641 are cited there for patches to Skia,
  HarfBuzz and SkiaSharp. The patches are real code in this repository; only
  the identifiers are unchecked.
- **The reviewers worked from code and targeted experiments.** There was no
  fuzzing, no dynamic analysis tooling and no review of the cryptography.
- **Severities are the reviewers' judgement**, not CVSS scores.
- **Unlocking with Windows Hello or Touch ID came after this review** and
  wasn't part of it. What it keeps, and where, is described in
  [Locking and security](user-guide/locking-and-security.md#unlock-with-windows-hello-or-touch-id)
  and in `Lockwren/Services/QuickUnlock.cs`.

## Tests added

The test suite (`Lockwren.Tests`, Windows) gained checks for:
- browser consent and matching;
- protocol replay and relabelling, connections and disconnection;
- public suffixes and passkey origins;
- TOTP formats;
- auto-type matching and sequences;
- key files never being replaced;
- a save stopped at the last moment;
- the save thread and key settings;
- files with trailing bytes;
- a 1 GiB block;
- costly key-derivation headers;
- CSV encodings and group-path depth, and database nesting depth;
- attachment file names;
- damaged settings files;
- clipboard text re-posted by another program;
- the masked one-time code;
- input methods on a revealed password.
- a browser through the real proxy and window, with its questions;
- the screen turning off and sleep;
- waits after wrong passwords, and clearing a password left typed;
- the Settings window and screen-capture protection;
- the costly-file warning and the leftover safety copy, through the lock
  screen.
