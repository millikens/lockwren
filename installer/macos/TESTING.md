# Testing Lockwren on a Mac

## What the build checks on every push and pull request

The **macOS arm64 tests and start** and **macOS x64 tests and start** jobs in
[build.yml](../../.github/workflows/build.yml) run on a Mac of each kind:
Apple silicon (`macos-latest`) and Intel (`macos-15-intel`). Both run
natively, not through Rosetta. Each job:

1. Checks the translations.
2. Runs the test program (`Lockwren.Tests`) with the app's real windows. It
   covers creating, saving and reopening databases, saves that fail or are cut
   off half-way, files changed by another program, merging, import and export,
   one-time codes, master keys, auto-lock, the lock screen, Settings,
   attachments, custom fields, the browser protocol through the real proxy,
   and passkeys. All data is made up, in a temporary folder.
3. Opens the disk image that the build just made and checks it: the image
   verifies, it holds `Lockwren.app` and a shortcut to Applications, the app
   and the browser proxy are built for the right processor, and the ad hoc
   signature verifies.
4. Starts the app from the disk image, with a made-up home folder, and checks
   that it shows a window and is still running after 25 seconds. A screenshot
   is kept with the run for 7 days (Summary › Artifacts), when the Mac allows
   one.

The job's summary says which Mac it ran on and what was checked. A failed
test or start fails the job, and a release can't be drafted until both pass.

Run the same checks on your own Mac:

```sh
dotnet run --project Lockwren.Tests -c Release
bash installer/macos/smoke-test.sh Lockwren-26.2.0-macos-arm64.dmg arm64
```

### Tests that say SKIP on a Mac

These test things that only Windows has, or that Lockwren does only on
Windows so far:

- Locking when the computer is locked, sleeps or turns its screen off.
- Hiding Lockwren from screenshots and screen sharing.
- The auto-type shortcut, and uninstalling from browsers with the Windows
  uninstaller.
- The clipboard tests. They need a clipboard of their own, which only
  Windows can give them. On a Mac, check the clipboard by hand (below).

### What a GitHub Mac can't show

- **Gatekeeper.** The build's disk image wasn't downloaded through a
  browser, so macOS never asks about it. The app is signed ad hoc, not with
  an Apple Developer ID, and isn't notarized: only a copy downloaded on a
  real Mac shows what users see the first time.
- **Sleep, locking the Mac, and real browsers.** A hosted Mac can't sleep or
  be locked, and has no browser extension to connect.
- **Accessibility and screen sharing.** Permissions such as Accessibility and
  Screen Recording can't be granted there.
- **Intel Macs after 2027.** GitHub stops offering Intel Macs in autumn 2027.
  After that, the x64 app can only be started through Rosetta on Apple
  silicon, which isn't the same as a real Intel Mac.

## By hand, on a real Mac

About 15 minutes, before a release or after a change that affects the Mac.
Use a test database and made-up passwords only. Write down the Mac's model,
its processor, the macOS version, Lockwren's version, and the result of each
step.

1. **Download.** In Safari, download the `.dmg` for your Mac from the release
   page: `arm64` for Apple silicon, `x64` for Intel. In Terminal, run
   `shasum -a 256` on it and compare with `SHA256SUMS.txt` on the same page.
2. **First start.** Open the `.dmg`, drag Lockwren to Applications and open
   it. macOS says it can't check the app. Follow the steps under "Mac" in the
   [installation guide](../../docs/user-guide/installing.md#mac). Lockwren
   opens. Quit it and open it again: this time it opens straight away.
3. **Create and reopen.** Create a new database in a test folder, with a
   made-up master password. Add an entry with a made-up username and
   password. Save, quit Lockwren, open it again and open the database: the
   entry is there, as you left it.
4. **Clipboard.** Copy the entry's password, then paste it in TextEdit: it
   pastes. Wait 15 seconds and paste again: nothing pastes. Copy the password
   again, then copy some other text before 12 seconds are up: after 15
   seconds that other text is still there. If you use a clipboard manager,
   check that it didn't keep the password.
5. **Auto-lock.** In Settings, set **Lock after no use for** to 1 minute.
   Leave Lockwren alone for a minute: it locks. Unlock it with the master
   password.
6. **Sleep and the lock screen.** Lock the Mac (Control-Command-Q), wait a
   minute and log back in. Then put it to sleep and wake it. Lockwren
   doesn't lock for these on a Mac yet: note what you see, and check that
   auto-lock (step 5) still works afterwards.
7. **Browser integration.** Click **Database › Browser integration…** and
   tick **Let browsers fill in logins from Lockwren**. In Chrome, Edge,
   Brave or Firefox with the KeePassXC-Browser extension, connect to
   Lockwren and fill in a login on a test page. Then untick the setting: the
   extension can't connect any more.
8. **Uninstall.** Drag Lockwren from Applications to the Trash. Your test
   database is still where you saved it.

If anything differs from what's written here, open an issue with what you
wrote down.
