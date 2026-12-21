# Settings

[← Back to the guide](README.md)

To open Settings, click **Database › Settings…**. Your settings are kept on
this computer and work for every database you open. See
[Where your settings are kept](#where-your-settings-are-kept).

<p align="center">
  <img src="images/settings.png" width="500" alt="The Settings window">
</p>

## Language

**Language**: the language Lockwren's windows and messages use. At first
it's **Same as the system**: Lockwren uses your computer's language if it
has it, and English if it doesn't. To pick one yourself, choose it from the
list. Lockwren switches to it the next time you start it.

Lockwren comes in 28 languages: English, Bulgarian, Chinese (Simplified),
Croatian, Czech, Danish, Dutch, Esperanto, Finnish, French, German, Greek,
Hungarian, Italian, Japanese, Klingon (the language from Star Trek),
Norwegian, Polish, Portuguese (Brazil), Portuguese (Portugal), Romanian,
Russian, Slovak, Spanish, Swahili, Swedish, Turkish and Ukrainian.

A few things don't change with the language:

- **Your own data**, such as entry titles and group names, stays as you
  typed it. A new database gets its first groups and its recycle bin in the
  language you use when you create it. Picking another language later
  doesn't rename them.
- **Key names** in shortcuts, such as Ctrl, Alt and Enter, stay in English,
  except in German, which uses the names on German keyboards: Strg for Ctrl
  and Umschalt for Shift.
- **Auto-type codes**, such as `{USERNAME}` and `{TAB}`, stay in English.

Spotted a translation that reads wrong? Please
[open an issue](https://github.com/millikens/lockwren/issues) and tell us
the language, the words you saw and what they should say.

## Text size

**Text size**: how big Lockwren's text is. At first it's **Same as the
system**, which follows Windows' **Settings › Accessibility › Text size**
and the **Large Text** setting on Linux (GNOME). You can pick 100%, 125%,
150%, 175% or 200% for Lockwren alone. Only the text gets bigger; icons and
spacing stay the same, and windows grow or scroll to fit.

## Locking

**Lock after no use for**: how long Lockwren waits, with no typing or clicking,
before it locks. You can pick 1, 2, 5, 10, 15 or 30 minutes, 1 hour, or
Never. The usual setting is 5 minutes. Time while the computer is asleep
counts too.

**Lock when the computer is locked, goes to sleep or its screen turns off**:
locks Lockwren whenever you step away from the computer. This is on at
first. We suggest you leave it on. See
[what counts as stepping away](locking-and-security.md#what-counts-as-stepping-away).

**Unlock with Windows Hello** (Windows) or **Unlock with Touch ID** (a Mac
with Touch ID): unlocks with your face, finger or PIN instead of the master
password. It works for a database once the master password has opened it
on this computer. This is off at first. You'll still need the master
password every two weeks, and after it changes. Turning it off removes
every key it kept. On a Mac, anyone who knows your Mac password can open
the database too. See
[Locking and security](locking-and-security.md#unlock-with-windows-hello-or-touch-id).

## Privacy

**Hide Lockwren from screenshots, screen recording and screen sharing**
(Windows and Mac): when this is on, other people on a video call can't see
your passwords, and screen recording apps record a blank window. This is on
at first. Turn it off if you need to take a screenshot of Lockwren yourself.
On a Mac, some newer recording apps may still see it: see
[Hiding from screenshots](locking-and-security.md#hiding-from-screenshots).
Linux has no way for Lockwren to do this, so the setting isn't there.

## Auto-type

These settings are on Windows only, as [auto-type](auto-type.md) is.

**The shortcut box**: the key you press in any program to
[auto-type](auto-type.md) a login. It's **Ctrl+Alt+A** at first. To change
it, type a new one, such as `Ctrl+Alt+K`. It must use Ctrl or Alt. Leave the
box empty to turn the shortcut off. A new shortcut starts working the next
time you start Lockwren.

**Unusual sequences typed without asking**: this line counts the auto-type
sequences you've approved on this computer. Click **Forget** to make Lockwren
ask about all of them again. The change takes effect when you click **OK**.

## Database safety

**Offer to strengthen databases whose key settings are weak**: when you open a
database with older, weaker settings, Lockwren offers to fix them. See
[Getting started](getting-started.md#strengthen-an-older-database). We suggest
you leave this on.

## Settings found in other places

- **Save changes automatically** is in the small menu next to **Saved** in
  the toolbar. See [Saving and syncing](saving-and-sync.md).
- **Browser integration** has its own window, under **Database › Browser
  integration…**. See [Browsers and passkeys](browsers-and-passkeys.md).

## Light or dark theme

Lockwren follows your computer's light or dark setting:

- **Windows:** **Settings › Personalization › Colors**, under **Choose your
  mode**.
- **Mac:** **System Settings › Appearance**.
- **Linux:** the light or dark style your desktop tells apps about. GNOME and
  KDE Plasma do this. On desktops that don't, Lockwren stays light. (This
  hasn't been checked on a real Linux desktop yet.)

There's no switch for this in the Settings window yet. If you'd like Lockwren
to always use one theme:

1. Quit Lockwren.
2. Open its `settings.json` file in a text editor such as Notepad, TextEdit
   or gedit. See [Where your settings are kept](#where-your-settings-are-kept).
3. Find the line `"Theme": "System"` and change `System` to `Light` or `Dark`.
   Keep the quote marks as they are.
4. Save the file and start Lockwren.

To go back to following your computer, change it back to `System`.

## Where your settings are kept

Your settings are in a file called `settings.json`. It doesn't hold any
passwords. Lockwren makes it the first time it saves a setting, such as the
database you opened last.

| System | Where |
|---|---|
| Windows | `%APPDATA%\Lockwren\settings.json`. Paste `%APPDATA%\Lockwren` into the File Explorer address bar to open the folder. |
| Mac | `~/Library/Application Support/Lockwren/settings.json`. In Finder, click **Go › Go to Folder…** (⇧⌘G) and paste `~/Library/Application Support/Lockwren`. |
| Linux | `~/.config/Lockwren/settings.json`, or in `$XDG_CONFIG_HOME/Lockwren` if you've set that. Folders starting with a dot are hidden: press **Ctrl+H** in most file managers to show them. |

The folder is checked automatically on all three systems.
