# Auto-type

[← Back to the guide](README.md)

**Auto-type** makes Lockwren type your username and password for you, as if
you typed them on the keyboard. It works in any program, not just web
browsers. It's handy for desktop apps, games and remote desktop windows.

> Auto-type works on **Windows** only for now.

## Way 1: the shortcut key (Ctrl+Alt+A)

1. Go to the program where you want to sign in.
2. Click in the username box.
3. Press **Ctrl+Alt+A**.

Lockwren looks at the title of that window and finds the entry that fits. It
checks, in this order:

1. **Window rules**: rules that say which windows an entry is for. These come
   from databases made in classic KeePass.
2. **The entry's title**: an entry called "Mail" fits a window whose title
   has "Mail" in it.
3. **The website**: an entry for `mail.example.com` fits a window whose title
   has `mail.example.com` in it.

If Lockwren is locked, it asks for your master password first, then carries
on.

If nothing fits, Lockwren says so. Select the entry yourself and use
[way 2](#way-2-the-auto-type-button).

## Way 2: the Auto-type button

1. Click in the username box of the program you want to sign in to.
2. Switch to Lockwren and select the entry.
3. Click **Auto-type** in the toolbar, or press **Ctrl+V**.

Lockwren switches back to the program you used last and types the login.

## When Lockwren asks first

Lockwren types without asking only when it's sure: one window rule fits, and
the entry types the usual username, Tab, password, Enter. In every other case,
it shows you what it's about to do.

<p align="center">
  <img src="images/auto-type-question.png" width="480" alt="The Type this login? question">
</p>

The question tells you:

- **which window** Lockwren will type into, and which program it belongs to;
- **which entry** it picked, and exactly what it **types**;
- **why it's asking**. For example, it only guessed the entry from the
  window's title, or the entry types something unusual.

Check the details, then click **Type**, or **Cancel** if anything looks
wrong. If more than one entry fits, pick the right one first.

Why ask? A web page or program can give its window any title it wants. A fake
sign-in page could use the title "Mail" to trick Lockwren into typing your
Mail password. Checking first keeps your password from going to the wrong
place.

### Stop the question for an unusual sequence

When an entry types something other than the usual login, you can tick
**Don't ask about this sequence again on this computer**. Lockwren then
types it without asking, as long as a window rule picks the entry. Guesses
from a window's title are always checked with you.

To bring the question back, open **Database › Settings…** and click
**Forget** under **Auto-type**. See [Settings](settings.md#auto-type).

## Change what gets typed

Most sites need the usual: your username, the Tab key, your password, then
the Enter key. Some need something different. For example, a site might ask
for the username on one page and the password on the next.

1. Select the entry and click **Edit**.
2. In the **Auto-type** box, type what you want Lockwren to type.
3. Click **Save**.

Leave the box empty to use the usual sequence. When you save a sequence
yourself, Lockwren remembers that you approved it, so it won't ask about it
on this computer.

Here are the codes you can use:

| Code | What it types |
|---|---|
| `{USERNAME}` | The username |
| `{PASSWORD}` | The password |
| `{TOTP}` | The current [one-time code](one-time-codes.md) |
| `{TITLE}`, `{URL}`, `{NOTES}` | The entry's title, website or notes |
| `{S:Field name}` | One of your own fields, such as `{S:PIN}` |
| `{TAB}`, `{ENTER}`, `{SPACE}` | The Tab, Enter or Space key |
| `{UP}`, `{DOWN}`, `{LEFT}`, `{RIGHT}` | The arrow keys |
| `{BS}`, `{DEL}`, `{ESC}`, `{HOME}`, `{END}` | Backspace, Delete, Esc, Home or End |
| `{DELAY 500}` | Waits half a second (500 milliseconds) |

Any other text is typed as it is.

**Example:** a site that asks for the username, then shows the password box
a moment later:

```
{USERNAME}{ENTER}{DELAY 1000}{PASSWORD}{ENTER}
```

If you type a code Lockwren doesn't know, it tells you when you click
**Save**.

## Change the shortcut key

The shortcut is **Ctrl+Alt+A** at first. To change it, or turn it off, go to
**Database › Settings…**. See [Settings](settings.md#auto-type).

> **Using classic KeePass too?** KeePass uses Ctrl+Alt+A as well. Only one
> app can have the shortcut at a time, so give one of them a different key.
