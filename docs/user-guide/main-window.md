# A tour of the main window

[← Back to the guide](README.md)

After you unlock a database, you see the main window. It has a toolbar along
the top and three columns below it.

<p align="center">
  <img src="images/main-window.png" width="900" alt="The main window with the toolbar marked">
</p>

## The toolbar

1. **New entry**: adds a new login. See [Working with entries](entries.md).
2. **Database**: a menu for bigger jobs, such as changing your master
   password, importing, exporting and settings.
3. **Lock**: locks the database right away. You'll need your master password
   to get back in. With several databases open, it reads **Lock all** and
   locks them all.
4. **Search**: type here to find entries. See
   [Groups, search and Needs attention](groups-and-search.md).

Between them are buttons that act on the entry you've selected:

- **Copy username** and **Copy password** copy to the clipboard. Lockwren
  clears the clipboard 12 seconds later.
- **Open website** opens the entry's website in your web browser.
- **Auto-type** types the login into the window you used last. See
  [Auto-type](auto-type.md). It's on Windows only, so Macs and Linux don't
  show this button.
- **Saved** shows whether your changes are saved. The small arrow next to it
  has the **Save changes automatically** switch. See
  [Saving and syncing](saving-and-sync.md).

## The three columns

**On the left** is the sidebar:

- **All entries** shows every entry in the database.
- **Groups** are your folders. Click one to see only its entries.
- **Needs attention** lists entries that need a look: passwords that expire
  soon, weak passwords, and passwords used more than once.
- **New group** at the bottom adds a folder.

**In the middle** is the list of entries in the group or view you chose. Click
the **Sort** box to sort by name or by when they were last changed. An
orange "Expires in…" date tells you a password is about to expire.

**On the right** are the details of the entry you selected. Use the buttons
next to each field to copy it, show it, or open the website. Click **Edit**
to change the entry.

## The Database menu

<p align="center">
  <img src="images/database-menu.png" width="900" alt="The Database menu open">
</p>

Click **Database** (1) to open this menu:

| Menu item | What it does | Learn more |
|---|---|---|
| Open another database… | Opens another database beside this one. The databases you used last are listed under it. | [Several databases at once](several-databases.md) |
| New database… | Makes a new database and opens it beside this one. | [Several databases at once](several-databases.md#opening-another-database) |
| Change master key… | Changes your master password or key file. | [Locking and security](locking-and-security.md#change-your-master-password-or-key-file) |
| Import passwords from CSV… | Brings in passwords saved from another password manager. | [Importing and exporting](import-export.md) |
| Import another KeePass database… | Copies in, or merges, another `.kdbx` file. | [Importing and exporting](import-export.md#import-or-merge-another-keepass-database) |
| Export to CSV… | Saves your passwords to a plain, unlocked file. | [Importing and exporting](import-export.md#export-to-a-csv-file) |
| Browser integration… | Lets web browsers fill in your logins. | [Browsers and passkeys](browsers-and-passkeys.md) |
| Settings… | Changes how Lockwren behaves. | [Settings](settings.md) |
| Close, with a database's name | Closes a database you opened beside your first one. | [Several databases at once](several-databases.md#opening-another-database) |

With several databases open, the menu names the one you're looking at. The
items from **Change master key…** down are for that database.

## Light and dark

Lockwren follows your computer's light or dark setting.

<p align="center">
  <img src="images/main-window-dark.png" width="760" alt="The main window in the dark theme">
</p>

To always use one or the other, see [Settings](settings.md#light-or-dark-theme).
