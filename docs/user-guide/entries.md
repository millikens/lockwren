# Working with entries

[← Back to the guide](README.md)

An **entry** holds one login: a username, a password, a website and anything
else you want to keep with it.

## Look at an entry

Click an entry in the list to see it on the right.

<p align="center">
  <img src="images/entry-details.png" width="380" alt="An entry's details, with its buttons marked">
</p>

1. **Edit**: lets you change the entry.
2. **Show password** (the eye): shows the password. Click again to hide it.
3. **One-time code**: shows the entry's two-step sign-in code, if it has
   one. The number in the corner counts down until the code changes. See
   [One-time codes](one-time-codes.md).
4. **Show code**: shows the code's digits.
5. **Copy code**: copies the code so you can paste it.
6. **History**: shows the entry's earlier versions, and lets you go back to
   one. See [Earlier versions of an entry](#earlier-versions-of-an-entry).

The copy buttons next to the username, password and website copy them to the
clipboard. Lockwren clears the clipboard 12 seconds later, so a password
doesn't stay there. Copied passwords also stay out of Windows clipboard
history and aren't sent to your other devices.

The colored circle shows the first letter of the entry's name. If the entry
has an [icon of its own](#give-an-entry-its-own-icon), you'll see that instead,
here and in the list. Some entries get a plain icon by themselves, such as a car
for "Car wash", and Lockwren can also show the logos of well-known websites. See
[Logos](settings.md#logos).

The word above the password bar, such as **Strong · 103 bits**, tells you how
hard the password would be to guess. The more bits, the better.

At the bottom, you'll see when the entry was last changed. Hold the mouse
over it to see when it was made and how many earlier versions are kept.

## Add an entry

1. Click **New entry** in the toolbar, or press **Ctrl+N**.
2. Type a name for it, such as the website's name.
3. Fill in the username, password and website.
4. Click **Save**, or press **Ctrl+S**.

Lockwren fills in a strong password for each new entry. Keep it, or type your
own.

The new entry goes into the group you have open. To put it somewhere else,
pick a different group in the **Group** box.

## Change an entry

Click **Edit**, or press **Enter**. The details turn into boxes you can type
in.

<p align="center">
  <img src="images/entry-editor.png" width="380" alt="An entry being changed, with its options marked">
</p>

1. **Generate a password**: makes a new, random password. See
   [the password generator](#the-password-generator) below.
2. **Set up one-time code**: adds a two-step sign-in code. See
   [One-time codes](one-time-codes.md).
3. **Auto-type**: what Lockwren types when you use auto-type. Leave it empty
   for the usual username, Tab, password, Enter. See [Auto-type](auto-type.md).
4. **Group**: the folder the entry is in. Pick another to move it.
5. **Expires**: turn this on and pick a date to be reminded to change the
   password. Lockwren lists it under **Expiring soon** two weeks before.
6. **Save**: keeps your changes. **Cancel** (or **Esc**) throws them away.

You can also add **Tags**, such as "money" or "family". Separate them with
commas. Search finds entries by their tags. **Notes** can hold anything else,
such as security questions or account numbers.

Each time you save, Lockwren keeps the old version of the entry in its
history. See [Earlier versions of an entry](#earlier-versions-of-an-entry).

## Give an entry its own icon

While you're changing an entry, click the pencil on its icon:

- **Choose a picture…** uses a picture from your computer: PNG, JPEG, WebP, GIF
  or BMP, up to 10 MB.
- **Choose an icon…** shows about 170 plain icons, such as a garage, a car door
  or a cat. Type what it's for to search them. Any logos you've
  [added in Settings](settings.md#logos) are there too, and you can pick any of
  them, whatever the entry's website is.
- **Use the automatic icon** goes back to what the entry would get by itself: its
  website's logo, a plain icon or the colored letter.

Then click **Save**. The icon is kept in your database as a small copy, 128
pixels wide at most, so it goes wherever the database goes, and other KeePass
apps show it too. Your picture file isn't changed, and you don't need to keep
it.

## The password generator

Click the dice button next to the password to open the generator.

<p align="center">
  <img src="images/password-generator.png" width="760" alt="The password generator open next to the password box">
</p>

- The new password is shown at the top, with how strong it is.
- **Length** sets how many characters it has, from 8 to 64. Longer is
  stronger. The usual length is 20.
- **A–Z**, **a–z**, **0–9** and **Symbols** choose which kinds of
  characters it may use. Some sites don't allow symbols. Turn them off for
  those sites.
- **Avoid look-alikes** leaves out characters that are easy to mix up, such
  as `l`, `1`, `O` and `0`. This helps when you need to read a password out
  or type it on another device.
- **Regenerate** makes a new one. **Use password** puts it in the entry.

## Add your own fields

Some logins need more than a username and password, such as a PIN or an
account number.

<p align="center">
  <img src="images/entry-editor-fields.png" width="380" alt="The bottom of an entry being changed, with the field and file buttons marked">
</p>

1. **Add field**: adds a field of your own. Type its name in the top box and
   its value in the bottom one. Click the padlock to hide the value behind
   dots, the way passwords are. A blue padlock means it's hidden.
2. **Attachments**: files kept with the entry. Click the trash can to remove
   one.
3. **Attach files**: adds files to the entry. Each file can be up to 64 MB.

Attached files are stored inside the database, so they're locked just like
your passwords. When you look at the entry (not while changing it), you can
save a copy of an attachment to your computer. That copy is **not** locked,
so delete it when you're done.

## Delete an entry

Select the entry and click **Delete** at the bottom of the details, or press
the **Delete** key.

The entry goes to the **Recycle bin** group in the sidebar. You can drag it
back out if you change your mind. Deleting an entry that is already in the
recycle bin removes it for good. Lockwren asks you first.

## Undo a move or delete

After you move or delete an entry or group, a message at the bottom of the
window has an **Undo** link. Click it, or press **Ctrl+Z**, to put things back.
You have about 15 seconds.

Undo works for moves and deletes. To undo changes to an entry's text, click
**Cancel** before you save.

## Earlier versions of an entry

Each time you save a change to an entry, Lockwren keeps the version before
it. To see them, select the entry and click **History** at the bottom of its
details.

<p align="center">
  <img src="images/entry-history.png" width="640" alt="The History window: a list of an entry's versions, the eye button and Restore this version are marked">
</p>

1. **The versions**, newest first. Under each one, **Changed** lists what's
   different from the version before it. Click a version to see all of it on
   the right.
2. **Show password** (the eye): shows that version's password. The button
   next to it copies it.
3. **Restore this version**: makes the entry the way it was in that version
   again: its password, notes, your own fields and attachments. Lockwren asks
   you first.

The version you had before you restored is kept in the history too, so you
can always switch back. A restore is saved like any other change.

Lockwren keeps up to 10 earlier versions of each entry, or fewer if they hold
large attachments. The oldest ones go first. (A database set up in KeePass
may keep a different number. Lockwren follows it.) Other KeePass apps see
the same history.

**History isn't a backup.** It's kept inside your database file. If the file
is lost or damaged, the history goes with it, and deleting an entry for good
deletes its history too. Keep copies of the file itself: see
[Backups](saving-and-sync.md#backups).

## Move entries

There are two ways to move an entry to another group:

- **Drag** it from the list onto a group in the sidebar.
- **Edit** it and pick a new group in the **Group** box.
