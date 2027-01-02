# Several databases at once

[← Back to the guide](README.md)

You can open more than one database in the same window: for example your
own passwords and the ones your team shares. Each database keeps its own
file and its own master password. Lockwren saves each change into the
database it belongs to.

<p align="center">
  <img src="images/databases.png" width="760" alt="Two databases open in one window, each with its own section in the sidebar">
</p>

## Opening another database

1. Click **Database** in the toolbar.
2. Click **Open another database…**, or one of the recent files under it.
   To make a new one, click **New database…**.
3. The database gets its own section in the sidebar, and the unlock form
   appears where the entries were. Type its master password, then click
   **Unlock and add**.

A message says the database is open. It also says that search and Needs
attention now cover every open database. Click **Undo** in that message to
close it again.

To close one database, click it in the sidebar, click **Database**, then
click **Close** with its name. You can also right-click it in the sidebar.

To fold a database's groups away, click the arrow beside its name in the
sidebar, or right-click it and choose **Hide groups**. **Show groups** brings
them back. With the keyboard, select the database and press the Left or
Right arrow key.

## Finding things across databases

- **All entries**, **search** and **Needs attention** cover every open
  database.
- Each entry in the list shows a small label with the name of its database.
- The details show the database before the group, like
  **Team – Acme › Clients**.
- A password used in two databases counts as **reused**.

## Locking

The toolbar's **Lock** becomes **Lock all**. It locks every open database,
and so does auto-lock.

When you next unlock your first database, the others appear in the sidebar,
locked. Click one to unlock it.

## Opening a database with another, with one unlock

When you open another database, the form offers **Open it with Personal
from now on** (with the name of your first database). It's ticked at
first. Leave it ticked, and from then on unlocking Personal opens the other
database too. You don't type its password again.

> **Whoever gets into Personal gets into every database it opens.** The
> other database's master password is kept in Personal, as an entry in a
> group called **AutoOpen**. Use a strong master password for Personal.

Lockwren keeps it the same way KeePassXC does, so KeePassXC opens the same
databases when it unlocks Personal. The unlock screen shows **Also opens:**
with their names, under the database you're unlocking.

Right-click the database in the sidebar to choose:

- **Stay locked until clicked**: it waits, locked, in the sidebar. One
  click opens it, still without typing its password. (KeePassXC doesn't know
  this choice, and opens it straight away.)
- **Unlock with Personal**: opens it straight away again.
- **Stop opening with Personal**: its entry goes to the recycle bin.

### When it doesn't open

If someone changed the other database's master password, it shows
**Didn't open** in the sidebar. Click it. Type the new master password and
click **Unlock and update**. Lockwren opens it and saves the new password
in Personal. The old one stays in the entry's history.

A database also shows **Didn't open** when its file isn't where it was, or
when its key settings would make it take very long to open. Click it to see
why.

### Databases on another computer

If the database is on another computer, such as `\\fileserver\team`,
Lockwren asks before opening it the first time. Opening a file there makes
Windows sign in to that computer. That sends it your Windows user name and
a scrambled form of your Windows password, which whoever runs it could try
to crack. Lockwren doesn't touch the file until you agree.

### The rules

- Only databases you unlocked yourself open others. A database opened this
  way doesn't open more in turn, so nothing opens in a loop.
- A path is read from the folder of the database holding the entry, so
  `team.kdbx` means the file next to it.
- To open a database only on some computers, add a field called
  **IfDevice** to its entry, with the computers' names separated by commas.
  `!LAPTOP` means every computer but LAPTOP. KeePassXC reads it the same way.
- The entry's **user name**, if there is one, is the key file to use.

## Browsers and auto-type

The KeePassXC-Browser extension connects to each database on its own. The
connection is kept in that database, as KeePassXC keeps it. To connect
another database, click it in the sidebar, then click **Connect** in the
extension.

- The browser gets logins from every unlocked database it's connected to.
  When they come from more than one, each login shows its database's name
  in brackets.
- When the browser saves a new login or passkey, Lockwren asks which
  database it goes in. The one you chose last time for that site comes
  first; for a new site, the one you chose last.
- A login the browser updates stays in its own database.
- **Auto-type** looks for a matching entry in every open database. If more
  than one matches, the list says which database each one is in.

## Moving and copying entries between databases

- **Drag** an entry onto a group of another database to move it there. Drop
  it on the database's name to put it at its top level.
- Hold **Ctrl** while you drop (**Option** on a Mac) to copy it instead.
- Or right-click the entry, choose **Move to** or **Copy to**, then the
  database and the group.

The entry keeps its history, attachments and icon. A moved entry becomes a
new entry in the other database, and the first database records it as
deleted, so other copies of that file drop it too when they're merged.
Click **Undo** in the message to put it back.
