# Saving and syncing

[← Back to the guide](README.md)

## Lockwren saves for you

At first, Lockwren saves your changes on its own, right after you make them.
The toolbar shows **Saved** when everything is safely on disk.

To save by hand instead:

1. Click the small arrow next to **Saved** in the toolbar.
2. Untick **Save changes automatically**.

Then press **Ctrl+S**, or click **Save**, to save your changes.

### How Lockwren saves safely

Lockwren never writes over your database in place. It writes a new copy
first, checks it, and only then swaps it in. If the power goes out in the
middle of a save, your old file is still there.

## Using your database on more than one computer

Many people keep their database in a cloud folder, such as OneDrive, Dropbox
or Google Drive, so they can use it on several computers or phones. Lockwren
works well with this.

### When the file changed somewhere else

If the database file was changed on another computer after you opened it,
Lockwren notices before it saves. It asks what to do:

<p align="center">
  <img src="images/save-conflict.png" width="520" alt="The This file was changed somewhere else question">
</p>

- **Merge** (best choice): keeps the changes from both places.
- **Overwrite**: saves what you have here. Changes made on the other computer
  are **lost**.
- **Not now**: doesn't save yet. Your changes stay in Lockwren.

### Merge two copies by hand

If your cloud service made a "conflicted copy" of your database, you can
merge it in. Click **Database › Import another KeePass database…** and choose
the copy. See
[Importing and exporting](import-export.md#import-or-merge-another-keepass-database).

## If a save didn't finish

In rare cases, such as a crash at the wrong moment, a save may not finish.
The next time you open the database, Lockwren tells you about the leftover
copy it found next to your database.

If something is missing from your database, the copy may have it. Rename the
copy so its name ends in `.kdbx`, then open it in Lockwren like any other
database. Once you're sure nothing is missing, you can delete it.

## Backups

Lockwren doesn't make backups on its own. Copy your `.kdbx` file (and your
key file, if you use one) to a safe place now and then, such as a USB stick.
