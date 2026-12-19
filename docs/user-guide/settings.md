# Settings

[← Back to the guide](README.md)

To open Settings, click **Database › Settings…**. Your settings are kept on
this computer and work for every database you open.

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

## Locking

**Lock after no use for**: how long Lockwren waits, with no typing or clicking,
before it locks. You can pick 1, 2, 5, 10, 15 or 30 minutes, 1 hour, or
Never. The usual setting is 5 minutes. Time while the computer is asleep
counts too.

**Lock when the computer is locked, goes to sleep or its screen turns off**
(Windows only): locks Lockwren whenever you step away from Windows. This is
on at first. We suggest you leave it on. On a Mac or Linux this setting
isn't there yet, so lock Lockwren yourself before you step away. See
[Locking and security](locking-and-security.md#on-a-mac-or-linux).

## Privacy

**Hide Lockwren from screenshots, screen recording and screen sharing**
(Windows only): when this is on, other people on a video call can't see your
passwords, and screen recording apps record a blank window. This is on at
first. Turn it off if you need to take a screenshot of Lockwren yourself. A
Mac or Linux has no way for Lockwren to do this, so the setting isn't there.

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

Lockwren follows your Windows light or dark setting. There's no switch for
this in the Settings window yet. If you'd like Lockwren to always use one
theme:

1. Close Lockwren.
2. Open the file `%APPDATA%\Lockwren\settings.json` in Notepad. (Paste that
   path into the File Explorer address bar to find it.)
3. Find the line `"Theme": "System"` and change `System` to `Light` or `Dark`.
4. Save the file and start Lockwren.

To go back to following Windows, change it back to `System`.
