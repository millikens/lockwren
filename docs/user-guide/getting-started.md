# Getting started

[← Back to the guide](README.md)

When you start Lockwren, it shows you one of two screens. If you've used it
before, it asks for your master password. If not, it helps you make a new
database.

## Make a new database

<p align="center">
  <img src="images/create.png" width="720" alt="The Create a database screen">
</p>

1. **Save as**: choose a folder and a file name for your new database.
2. **Master password**: type the password that will unlock it.
3. **Repeat master password**: type it again, so a typing mistake can't lock
   you out. The bar under it shows how hard your password would be to guess.
4. **Use a key file as well** (optional): pick a key file to use along with
   your password. Most people can skip this.
5. **Create database**: makes the database and opens it.

If you see "Already have a database?", click **Open it instead** to go back to
the unlock screen.

### Picking a good master password

Your master password guards everything else, so make it strong:

- **Make it long.** Four or five random words, such as
  `plum river candle forty two`, are strong and easy to remember.
- **Don't reuse it.** Don't use it for any other account.
- **Write it down and keep it somewhere safe**, such as a locked drawer, until
  you know it by heart.

The strength bar runs from "Very weak · could be guessed in seconds" to "Very
strong · would take centuries to guess". Aim for strong or very strong.

> **Important:** Nobody can reset your master password, not even the people
> who make Lockwren. If you forget it, the passwords in the database are lost.

A new database starts with a few groups to get you going: General, Email,
Banking, Shopping and Work. You can rename or delete them later.

## Open a database

<p align="center">
  <img src="images/unlock.png" width="720" alt="The unlock screen with a database chosen">
</p>

1. **Database**: the database to open. Click it to pick one of your recent
   databases, or choose **Browse for a database…** to find another file.
2. **Master password**: type your password. Click the eye to see what you
   typed.
3. **Use a key file as well**: if your database needs a key file, click this
   and choose it.
4. **Unlock**: opens the database. You can also press **Enter**.
5. **Create a database**: switches to the screen for making a new one.

You can open databases made by KeePass, KeePassXC and other KeePass apps.
They open just as they are, and those apps can still open them afterwards.

### If your password is wrong

Lockwren tells you, and you can try again. After a few wrong tries, it makes
you wait a little before the next one: 1 second, then 2, then 4, and so on,
up to 30 seconds. This makes it very slow for someone to guess your password.

If you start typing a password and walk away, Lockwren clears it after one
minute.

## Strengthen an older database

Some older databases use settings that make a master password easier to
guess. When you open one, Lockwren asks **"Strengthen this database?"**

- **Strengthen** switches it to today's recommended settings. Your master
  password stays the same.
- **Not now** asks again next time.
- **Don't ask again** stops the question for good.

After you strengthen a database, only apps that support KDBX 4 (KeePass 2.35
or later) can open it. All current KeePass apps do.

## Next steps

- [Take a tour of the main window](main-window.md)
- [Add your first entry](entries.md)
- [Bring in passwords from another app](import-export.md)
