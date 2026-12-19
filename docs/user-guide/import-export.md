# Importing and exporting

[← Back to the guide](README.md)

## Import from another password manager

You can move your passwords into Lockwren from:

- Bitwarden
- 1Password
- LastPass
- KeePassXC
- Proton Pass
- Chrome or Edge
- Firefox
- Safari

### Step 1: Export from your old password manager

In your old password manager, look for an option such as **Export** or
**Export passwords**, and save the file as **CSV**. A CSV file is a plain text
list of your passwords. Each app does this a little differently. Check its
help pages if you can't find it.

### Step 2: Import into Lockwren

1. Open your Lockwren database.
2. Click **Database › Import passwords from CSV…**.
3. Choose the CSV file.
4. Lockwren tells you which app the file came from and how many entries it
   holds. Click **Import**.

Your passwords go into a new group named after the app, such as "Bitwarden".
That way you can check them before you move them where you want.

### Step 3: Delete the CSV file

> **This step matters.** The CSV file is **not** encrypted. Anyone who opens it
> can read every password in it.

Delete the CSV file as soon as the import is done. Then empty the Recycle
Bin (or Trash) on your computer.

## Import or merge another KeePass database

Click **Database › Import another KeePass database…** and choose a `.kdbx`
file. You'll need that file's master password (and key file, if it has one).

What happens next depends on the file:

- **A copy of the database you have open**, such as an older backup or a
  copy from another computer: Lockwren offers to **merge** them. It keeps the
  newer version of each entry, keeps the older one in the entry's history,
  and adds anything that's only in one of them.
- **A different database**: Lockwren offers to **import** it. Its entries
  are copied into a new group. The other file isn't changed.

### Auto-type rules in imported databases

If the other database has [auto-type](auto-type.md) rules, Lockwren asks
whether to keep them. These rules decide what auto-type types, and into
which windows.

- Choose **Keep them** only if you made that database yourself.
- Choose **Leave them out** if someone else gave it to you. Its entries will
  type the usual username and password, and only when you choose.

## Export to a CSV file

You can save your passwords to a CSV file, for example to move them to
another app.

1. Click **Database › Export to CSV…**.
2. Read the warning and click **Continue**.
3. Type your master password to confirm it's you.
4. Choose where to save the file.

> **Be careful with the exported file.**
> - It holds every password as plain text. Anyone who gets the file, or a
>   copy of it, can read them all.
> - Delete it as soon as you've used it.
> - Don't open it in Excel or another spreadsheet. A password that starts with
>   `=` or `+` can run there as a formula.

The CSV file holds the main fields (title, username, password, website,
notes) and one-time codes. It leaves out your own fields, attachments,
passkeys and history.

**To move everything**, copy the `.kdbx` database file itself instead. Any
KeePass app can open it.
