# Questions and problems

[← Back to the guide](README.md)

## Common questions

### I forgot my master password. Can you reset it?

No. Nobody can, and that's what keeps your passwords safe. There's no back
door. If you have an old backup of your database and remember *its* master
password, you can open that.

### Can I still use KeePass or KeePassXC with my database?

Yes. Lockwren uses the standard KeePass `.kdbx` file. You can open the same
database in KeePass, KeePassXC, and KeePass apps for phones.

### Where is my data stored?

Only in your database file, wherever you saved it. Lockwren has no account
and no cloud. To use your database on several devices, put it in a cloud
folder such as OneDrive or Dropbox. See [Saving and syncing](saving-and-sync.md).

### Where are my settings stored?

In a `settings.json` file on your computer. They don't hold any passwords.
[Where your settings are kept](settings.md#where-your-settings-are-kept) gives
the folder on Windows, Mac and Linux.

### Does Lockwren work on Mac or Linux?

Yes, on Intel and AMD (x64) and on Arm processors. Its tests run
automatically on Windows, on both kinds of Mac and on Linux after every
change, and each Mac and Linux download is installed and started. A person
hasn't yet checked everything on a real Mac or Linux desktop, such as copying
passwords and browser integration. Auto-type works on Windows only. See
[What's protected on your computer](locking-and-security.md#whats-protected-on-your-computer).

### Can I use Lockwren with only the keyboard, or with a screen reader?

Yes. Tab reaches every button, box and list, and each one has a name for
screen readers. In a list, type a name to go straight to it. Notices such
as "Password copied" and error messages are read out as they appear.
[Keyboard shortcuts](keyboard-shortcuts.md) lists
the quicker ways. These are checked automatically in every language, but
Lockwren has only been tried briefly with a screen reader (Narrator), and not
yet with NVDA, VoiceOver or Orca. If something doesn't work, please tell us
on the [Issues page](https://github.com/millikens/lockwren/issues).

### Can I make everything bigger?

To make just the text bigger, use **Text size** in
[Settings](settings.md#text-size). It follows Windows' **Settings ›
Accessibility › Text size** and GNOME's **Large Text** at first, or you can
pick a size for Lockwren alone, up to 200%.

To make everything bigger, icons too, use your system's display scaling:

- **Windows:** **Settings › System › Display › Scale**.
- **Mac:** **System Settings › Displays**, then choose **Larger Text**.
- **Linux:** your desktop's display or scaling settings.

### Does Lockwren work with Windows' contrast themes?

Yes. With a contrast theme on (**Settings › Accessibility › Contrast
themes**), Lockwren uses the theme's colours for text, backgrounds, links
and the selected row. The coloured circles with each entry's first letter
keep their colours.

## Problems

### Ctrl+Alt+A doesn't work, or opens something else

- **Another app may already use Ctrl+Alt+A.** Classic KeePass uses it too.
  Lockwren shows a message when it can't get the shortcut. Close the other
  app, or pick a different shortcut in [Settings](settings.md#auto-type) and
  restart Lockwren.
- **Let go of the keys.** Lockwren starts typing as soon as you press the
  shortcut. If you're still holding Ctrl or Alt, the program may treat the
  typed letters as shortcuts.
- Lockwren says **"No entry matches"**: no entry's title or website is in the
  window's title. Select the entry in Lockwren and click **Auto-type**.

### Auto-type keeps asking me first

That's on purpose when Lockwren guessed the entry from the window's title,
because a fake window could use any title. See
[When Lockwren asks first](auto-type.md#when-lockwren-asks-first).

### Auto-type typed in the wrong place

Click in the username box **before** you press the shortcut. If the page
moves the cursor on its own, or loads slowly, add a pause with `{DELAY 500}`
to the entry's auto-type sequence. See
[Change what gets typed](auto-type.md#change-what-gets-typed).

### The browser extension says it isn't connected

1. Make sure Lockwren is open and unlocked.
2. Check that **Database › Browser integration…** is turned on.
3. In the extension, click **Connect** again, and give the connection a name
   when Lockwren asks.

If you also have KeePassXC installed, close it. Only one app can answer the
extension at a time.

### After I restart Lockwren, the browser stops filling

When Lockwren closes, the extension loses its connection to it. The extension
doesn't reconnect by itself. It reconnects the next time you fill in a login:
click the KeePassXC-Browser icon in a username box. You can also click the
extension's icon in the browser's toolbar, then click **Reload**.

The same happens after you install an update, because the installer closes
Lockwren and opens the new version.

### The browser asks for my passkey instead of Lockwren

When Lockwren isn't asked about a passkey, or can't answer, the browser
handles it itself. On Windows, you'll see the Windows Security passkey window
instead of Lockwren's question. When you create a passkey, the browser may
offer to save it in its own password manager instead, such as Microsoft
Password Manager in Edge or Google Password Manager in Chrome.

The causes, most likely first:

- **Passkeys aren't turned on in the extension.** They're off until you turn
  them on, once in each browser. If Lockwren has never asked you about a
  passkey in this browser, this is why. See
  [Turn on passkeys in the extension](browsers-and-passkeys.md#turn-on-passkeys-in-the-extension).
- **The page was open before you turned passkeys on.** Reload the page and
  try again.
- **The extension isn't connected to Lockwren.** This often happens right
  after you restart Lockwren. Follow the steps below.
- **You clicked Cancel in Lockwren's question.** When you save a passkey,
  **Cancel** is the main button on purpose. After a cancel, the extension
  passes the request on to the browser. Close the browser's window and try
  again.
- **Your database has no passkey for this site.** Lockwren only asks when it
  has one to sign in with. A passkey you saved in the browser or in Windows
  before you turned passkeys on is still there, so sign in with the browser's
  window. To keep one in Lockwren too, create another passkey in the site's
  security settings.

To connect the extension again:

1. Close the Windows passkey window.
2. Make sure Lockwren is open and unlocked.
3. Click the extension's icon in the browser's toolbar, then click **Reload**.
4. Try signing in again.

### A site fills in my login without asking

You probably ticked **Remember my answer** for that site. To make Lockwren
ask again, open **Database › Browser integration…** and click **Forget all**.

The extension may also ask for logins as soon as a page loads. That's normal.

### Lockwren said "A save didn't finish"

See [If a save didn't finish](saving-and-sync.md#if-a-save-didnt-finish).

### My screenshot of Lockwren is blank

Lockwren hides itself from screenshots to protect your passwords. To take one,
turn off **Hide Lockwren from screenshots** in [Settings](settings.md#privacy).
Remember to turn it back on.

## What Lockwren can't do yet

Lockwren is new. These features aren't there yet:

- **Emptying the recycle bin** in one step. Delete entries from the recycle
  bin one at a time instead.
- **A light or dark switch** in Settings. See
  [Light or dark theme](settings.md#light-or-dark-theme) for a workaround.
- **Editing window rules** for auto-type. Rules made in KeePass still work.
- **Reading QR codes** for one-time codes. Use the setup key instead.
- **Auto-type on Mac and Linux.**
- **Plugins.** Lockwren leaves them out on purpose: a plugin can read
  every password in an open database.
- **Signed installers.** Your computer warns you before installing, except
  with the Microsoft Store version. See
  [Installing Lockwren](installing.md#why-you-see-a-warning).

Keep a backup of your database while Lockwren grows up.
