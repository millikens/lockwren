# Locking and security

[← Back to the guide](README.md)

## How your passwords are protected

Your database file is **encrypted**. That means it's scrambled so that
nobody can read it without your master password (and key file, if you use
one). Lockwren uses the same proven encryption as KeePass: AES-256 or
ChaCha20, with Argon2 to make guessing your master password very slow.

Your database stays where you put it. Lockwren has no account, no cloud and
no server. Nothing is sent over the internet.

## Locking

When Lockwren is **locked**, your passwords are out of reach until someone
types the master password. Lockwren locks:

- when you click **Lock** or press **Ctrl+L**;
- after 5 minutes without use (you can change this);
- when you lock Windows, the computer goes to sleep, or the screen turns off;
- when you ask it to from the KeePassXC-Browser extension.

You can change when Lockwren locks in [Settings](settings.md).

To unlock, type your master password and press **Enter**.

<p align="center">
  <img src="images/lock-screen.png" width="720" alt="The lock screen after a wrong password">
</p>

1. Type your master password here.
2. If the password is wrong, Lockwren tells you here.

After a few wrong tries, Lockwren makes you wait before the next one: 1
second, then 2, then 4, and so on, up to 30 seconds. A thief would need a
very long time to guess, but it barely slows you down.

### Unsaved changes when Lockwren locks

If you have changes that aren't saved yet, Lockwren keeps them safe behind
the lock screen. Unlock again and they're still there.

If Lockwren stays locked for an hour, it tries to save once more. If it
still can't, it saves your changes to a separate file next to your database,
called *your database name* **(unsaved changes).kdbx**. That file opens with
the same master password. Then it closes the database.

> An entry you were in the middle of changing (with **Save** not yet clicked)
> can't be kept when Lockwren locks. Save as you go.

## The clipboard

When you copy a password, a username or a code, Lockwren:

- **clears the clipboard after 12 seconds**, so the password doesn't stay
  there for the next thing you paste;
- keeps it **out of Windows clipboard history** (Windows key + V);
- keeps it from being **sent to your other devices** by clipboard sync;
- clears it right away when Lockwren locks.

## Hiding from screenshots

At first, Lockwren hides its window from screenshots, screen recordings and
screen sharing. During a video call, for example, others see a blank space
instead of your passwords. You can turn this off in [Settings](settings.md).

## Change your master password or key file

1. Click **Database › Change master key…**.

<p align="center">
  <img src="images/master-key.png" width="480" alt="The Change master key window">
</p>

2. Type your **current master password**.
3. Type the **new master password**, then type it again to confirm it. Tick
   **Show new password** if you want to see what you're typing.
4. Under **Key file (optional)**:
   - **Choose…** picks a key file you already have.
   - **Create new…** makes a new key file.
   - **Remove** stops using a key file.
5. Click **Change master key**.

Lockwren saves the database with the new key right away. If that save fails,
the old key stays, so you're never locked out.

> **Backups keep the old key.** Copies of your database made before the
> change, such as backups or synced copies, still open with the old master
> password.

### About key files

A key file is a second thing you need, along with your password, to open
your database. Someone who learns your master password still can't get in
without the file.

- **Keep a backup of your key file** somewhere safe, such as a USB stick in
  a drawer. Without it, you can't open your database.
- **Don't keep it next to your database**, or in the same cloud folder. That
  would defeat the point.
- **Don't change the file.** Even a small change stops it from working.

## Stronger key settings

If a database uses older settings that make the master password easier to
guess, Lockwren offers to fix them when you open it. See
[Getting started](getting-started.md#strengthen-an-older-database).

## Good habits

- Use a long master password that you don't use anywhere else.
- Keep a backup of your database file (and key file) somewhere safe.
- Lock Lockwren when you step away from your computer.
- Use [Needs attention](groups-and-search.md#needs-attention) to fix weak and
  reused passwords.
- Turn on [two-step sign-in](one-time-codes.md) for important accounts.
