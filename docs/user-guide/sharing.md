# Sharing one database

[← Back to the guide](README.md)

Several people can use the same database file at the same time: a team on a
shared drive such as `\\fileserver\team`, or a family whose database is in a
OneDrive, Dropbox or Syncthing folder. Each person opens the file in
Lockwren on their own computer, with the same master password.

You don't need to take turns. Lockwren keeps everyone's changes.

## What happens when you save

Before Lockwren saves, it looks at the file. If someone else saved it since
you opened it, Lockwren first takes in their changes, then saves both
theirs and yours. It doesn't ask. The status bar tells you, for example:

> Included 3 changes made elsewhere.

If you and someone else both changed the same entry, the newer change wins.
The other one isn't lost: it's kept in the entry's **History**, so you can
look at it or bring it back. See
[Working with entries](entries.md).

If someone deleted an entry that you changed later, your change wins and the
entry stays.

### Two saves at the same moment

While Lockwren saves, it puts a small file next to the database, named like
the database with `.lock` at the end. Other copies of Lockwren that see it
wait their turn, which takes a moment at most. Lockwren removes the file
when it's done.

If Lockwren or the computer stops in the middle of a save, the `.lock` file
may stay behind. You don't need to do anything: after a few seconds, the
other copies of Lockwren see that nobody is using it, and carry on.

Sometimes Lockwren can't read the `.lock` file or can't remove it, for
example because of the shared folder's permissions. Then it can't tell
whether someone is still saving. It waits for up to a minute, says the
database is being saved somewhere else, and tries again later. Your changes
stay in Lockwren meanwhile. If this keeps happening and nobody else is
saving, delete the `.lock` file yourself, or ask whoever looks after the
shared folder to do it.

KeePass and other KeePass apps don't know about this file. Lockwren still
notices when one of them saves at the same moment, and merges that too.

## Seeing other people's changes

While the database is open, Lockwren keeps an eye on the file. When someone
else saves, their changes show up in your window by themselves, a moment
later. On a shared network drive this can take a few seconds.

If you have changes you haven't saved yet (because you turned off
**Save changes automatically**), Lockwren leaves your window as it is. The
status bar says the file was changed elsewhere, and saving takes in those
changes.

### When someone changes the entry you're editing

If someone else changes or deletes the entry you're editing, Lockwren asks
before it saves yours:

- **Save mine**: saves your version. Theirs is kept in the entry's history.
- **Use theirs**: drops your edits and shows their version. If they deleted
  it, this button says **Discard mine**.
- **Keep editing**: goes back to the editor.

## Copies made by a sync service

If two people save the database before their computers have synced, the
sync service can't tell which version to keep. It keeps both: the second
one is saved as a copy next to the database, with a name like one of these:

| Service | Copy's name |
|---|---|
| OneDrive | `Passwords-DESKTOP-7GH2K4L.kdbx` (the computer's name) |
| Dropbox | `Passwords (Alex's conflicted copy 2026-12-18).kdbx` |
| Nextcloud | `Passwords (conflicted copy 2026-12-18 101500).kdbx` |
| ownCloud | `Passwords_conflict-20261218-101500.kdbx` |
| Syncthing | `Passwords.sync-conflict-20261218-101500-ABCDEFG.kdbx` |

Lockwren looks for these when you open the database, and while it's open.
When it finds one, it offers to merge it:

<p align="center">
  <img src="images/sync-copies.png" width="520" alt="The Copies made by a sync service question">
</p>

Click **Merge**. Lockwren takes the changes from each copy into your
database, saves it, and then removes the copies. On Windows they go to the
Recycle Bin, so you can still get one back.

A copy that has a different master password or key file isn't merged, and
neither is a different database that only happens to have a similar name.
Lockwren tells you which files it left alone, and why.

Click **Not now** to leave the copies for later. Lockwren asks again the
next time you open the database.

### Backups you named yourself are left alone

OneDrive adds only a computer's name to its copies, so a copy can look just
like a backup you named yourself, such as `Passwords-BACKUP.kdbx` or
`Passwords-2026-Q4.kdbx`. Lockwren never asks about those, and never merges
or removes them. It takes a file for a OneDrive copy only when the name
added is one of these:

- A name Windows gave a computer by itself, such as `DESKTOP-7GH2K4L` or
  `LAPTOP-5RK2M9QD`.
- The name of the computer you're using, unless that name is a single word
  such as `WORK`.

If OneDrive made a copy on another computer whose name someone chose,
Lockwren leaves it alone too. You can still merge it by hand: see
[Merge two copies by hand](saving-and-sync.md#merge-two-copies-by-hand).

## When Lockwren can't merge

A few things can't be merged. Then Lockwren asks what to do, and your
changes stay in Lockwren until you decide:

- **Someone changed the master password or key file.** Ask them for the new
  one. Then lock the database and open it again with the new master
  password.
- **The file can't be read**, for example because the sync service hasn't
  finished copying it. Click **Not now**, wait a moment, and save again.
- **The file keeps changing**, so Lockwren couldn't find a quiet moment to
  save. Click **Try again**.

In each case you can also click **Overwrite**. This saves what you have
here, and the changes made elsewhere are **lost**, so only do it if you're
sure you don't need them.

## Tips for sharing

- Everyone should use a recent version of Lockwren, or another KeePass app
  that merges changes when it saves.
- Keep a backup. Copy the `.kdbx` file to a safe place now and then.
- If only some of your passwords are for sharing, keep those in a
  separate database, and open both: see
  [Several databases at once](several-databases.md).
