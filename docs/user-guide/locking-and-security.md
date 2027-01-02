# Locking and security

[← Back to the guide](README.md)

## How your passwords are protected

Your database file is **encrypted**. That means it's scrambled so that
nobody can read it without your master password (and key file, if you use
one). Lockwren uses the same proven encryption as KeePass: AES-256 or
ChaCha20, with Argon2 to make guessing your master password very slow.

Your database stays where you put it. Lockwren has no account, no cloud and
no server. Nothing is sent over the internet.

## What's protected on your computer

Some protections need help from the computer's system, so they differ
between Windows, Mac and Linux.

| Protection | Windows | Mac | Linux |
|---|---|---|---|
| Locks after a time without use, counting time asleep | Yes | Yes | Yes |
| Locks when the computer locks, sleeps or turns off its screen | Yes | Yes | Yes, on most desktops |
| Unlocks with your face or finger, if you turn it on | Yes: [Windows Hello](#unlock-with-windows-hello-or-touch-id) | Yes: [Touch ID](#unlock-with-windows-hello-or-touch-id) | No |
| Clears copied passwords after 12 seconds, and when it locks | Yes | Yes | Yes |
| Keeps copied passwords out of clipboard history | Yes | Only in apps that respect it | Only in KDE's clipboard |
| Keeps copied passwords from going to your other devices | Yes | Yes | Depends on your apps |
| Hides its windows from screenshots and screen sharing | Yes | Yes, from most apps: see [hiding from screenshots](#hiding-from-screenshots) | No |
| Stops other apps reading what you type into a password box | Windows has no way to | Yes | Linux has no common way to |

Lockwren's tests run automatically on Windows, Mac and Linux after every
change. Locking after a time without use is tested on all three. On a Mac,
the tests check that Lockwren asks the system for each protection, but a
person hasn't tried them on a real Mac yet. On Linux, the clipboard
protections haven't been checked on a real desktop either.

On a Mac, while you type in a password box, macOS stops other apps from
reading your typing (this is called Secure Event Input). Keyboard shortcuts
of other apps don't work during that time; they work again as soon as you
leave the box.

## Locking

When Lockwren is **locked**, your passwords are out of reach until someone
types the master password. Lockwren locks:

- when you click **Lock** or press **Ctrl+L**;
- after 5 minutes without use (you can change this). Time while the
  computer is asleep counts too;
- when you lock the computer, it goes to sleep, its screen turns off, or
  you switch to another user;
- when you ask it to from the KeePassXC-Browser extension.

You can change when Lockwren locks in [Settings](settings.md).

### What counts as stepping away

- **Windows:** locking Windows (**Windows+L**), signing out or switching
  user, sleep, and the screen turning off.
- **Mac:** locking the screen, sleep, the displays going to sleep, and
  switching to another user.
- **Linux:** locking the screen, sleep, the screensaver starting, and
  switching to another user. This uses the standard parts most desktops
  have (systemd's logind and the screensaver). A desktop without them
  can't tell Lockwren, so there it still locks after the time you chose
  without use.

To unlock, type your master password and press **Enter**.

<p align="center">
  <img src="images/lock-screen.png" width="720" alt="The lock screen after a wrong password">
</p>

1. Type your master password here.
2. If the password is wrong, Lockwren tells you here.

After a few wrong tries, Lockwren makes you wait before the next one: 1
second, then 2, then 4, and so on, up to 30 seconds. A thief would need a
very long time to guess, but it barely slows you down.

### Unlock with Windows Hello or Touch ID

Typing a long master password many times a day gets tiring. Lockwren can
unlock with **Windows Hello** (your face, fingerprint or Windows PIN) on
Windows, or with **Touch ID** on a Mac that has it. Linux has no common
way to do this, so Lockwren doesn't offer it there.

To turn it on:

1. Click **Database › Settings…**.
2. Tick **Unlock with Windows Hello** (or **Unlock with Touch ID**) and click
   **OK**. Windows or macOS may ask for your face, finger or PIN to set it up.

The database you have open can then be unlocked this way. So can each
database your master password opens from then on, on this computer. The
lock screen shows **Unlock with Windows Hello** (or **Touch ID**) under the
**Unlock** button. Click it, then look at the camera or touch the sensor.

<p align="center">
  <img src="images/quick-unlock.png" width="720" alt="The lock screen with an Unlock with Windows Hello button">
</p>

1. Click here to unlock with Windows Hello.

The master password box works as always. If you cancel, or click **Enter
Master Password** in the Touch ID window, type the master password instead.

You still need the master password:

- **every two weeks.** Lockwren asks for it 14 days after you last typed
  it, so you don't forget it. Typing it starts the two weeks over;
- **after the master key is changed** on another computer or in another app.
  (If you change it in Lockwren, Windows Hello or Touch ID gets the new
  one);
- **after Windows Hello is reset** or set up again, or **after fingerprints
  are added or removed** on a Mac;
- **on any other computer.** Nothing goes into your database file, and
  nothing is synced.

#### What's kept, and how safe it is

Lockwren never keeps your master password. It keeps the key that KeePass
makes from your master password and key file. That key opens only that one
database. It's encrypted, and what decrypts it is kept by the system:

- **Windows:** the key that decrypts it is in Windows Hello, in the
  computer's security chip (TPM) if it has one, and can't be copied out.
  Windows asks for your face, finger or PIN each time and remembers nothing
  in between.
- **Mac:** it's in your login keychain, which your Mac password protects.
  Other apps can't read it without your Mac password. Lockwren itself
  uses it only after Touch ID recognizes your finger, and not if the
  fingerprints have changed since. But macOS doesn't tie it to your
  finger (see below), so **on a Mac it's your Mac password that really
  protects it**, not Touch ID.

The encrypted keys are in `%LOCALAPPDATA%\Lockwren\quick-unlock.json` on
Windows and in `~/Library/Application Support/Lockwren/quick-unlock.json` on
a Mac. On a Mac, what decrypts them is in the keychain, named **Lockwren
quick unlock**.

Easy unlocking is easier for others too. Think about who else might use your
computer:

- **Your Windows PIN unlocks Lockwren too.** Windows Hello always takes the
  PIN instead of a face or finger. Anyone who knows your PIN and sits at
  your computer can open your database. Don't share your PIN.
- **On a Mac, your Mac password unlocks it too.** Lockwren's own lock
  screen offers only Touch ID. But macOS can tie a keychain item to your
  fingerprints only for apps signed with an Apple developer certificate,
  and Lockwren isn't yet, so Lockwren checks the finger itself. Someone
  who knows your Mac password and sits at your Mac can read the kept key
  from the keychain with other tools, and open your database without your
  finger or your master password. If anyone else knows your Mac password,
  leave this off. Once Lockwren is signed for Mac, macOS itself will ask
  for your finger.
- **A key file isn't needed either.** If your database uses a key file
  as well as a password, Windows Hello or Touch ID unlocks it without the
  key file, because what's kept already includes it. If you keep the key
  file somewhere else (such as a USB stick) so that the computer alone
  can't open the database, leave this off.
- **Your database file is as safe as before.** Someone who copies it to
  another computer still needs your master password.

To remove every key Lockwren kept, untick the setting in **Settings**.

After an update on a Mac, macOS may ask once whether Lockwren can use its
keychain item. Enter your Mac password and click **Always Allow**.

This is new. The tests check all of it automatically except the Windows
Hello and Touch ID windows themselves, which need a person. Touch ID hasn't
been tried on a real Mac yet.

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
  there for the next thing you paste. If you copied something else in the
  meantime, Lockwren leaves that alone;
- clears it right away when Lockwren locks.

What else happens depends on your computer:

- **Windows:** the password stays **out of clipboard history** (the one you open
  with Windows key + V), and isn't **sent to your other devices** by
  clipboard sync.
- **Mac:** the password stays on this Mac: **Universal Clipboard** doesn't
  send it to your iPhone, iPad or other Mac nearby. It's also marked as
  secret, so clipboard managers that respect that mark leave it out of their
  history. Not all of them do: check yours.
- **Linux:** KDE's clipboard (Klipper) leaves it out of its history. Other
  clipboard managers may keep it, and apps that share your clipboard with
  your phone or other computers may send it there.

## Hiding from screenshots

On Windows and Mac, Lockwren at first hides its windows from screenshots,
screen recordings and screen sharing. During a video call, for example,
others see a blank space instead of your passwords. You can turn this off in
[Settings](settings.md). It can't stop someone taking a photo of your
screen.

On a Mac, some newer screen recording and sharing apps can still see
Lockwren, because recent versions of macOS let them. Before you share your
screen on a Mac, check what others see, or lock Lockwren first.

On Linux, Lockwren can't hide itself. Before you share your screen, lock
Lockwren, or share just one window or app instead of the whole screen.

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
