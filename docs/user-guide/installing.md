# Installing Lockwren

[← Back to the guide](README.md)

On Windows, the easiest way is the
[Microsoft Store](https://apps.microsoft.com/detail/9NB09HKF92HL): see
[From the Microsoft Store](#from-the-microsoft-store).

For everything else, download Lockwren from the
[Releases page](https://github.com/millikens/lockwren/releases). Pick the
file for your computer:

| Your computer | Download |
|---|---|
| Windows (most PCs) | `Lockwren-…-win-x64-setup.exe` |
| Windows on Arm (such as Surface Pro X, Snapdragon laptops) | `Lockwren-…-win-arm64-setup.exe` |
| Mac with Apple silicon (M1 or newer) | `Lockwren-…-macos-arm64.dmg` |
| Mac with an Intel chip | `Lockwren-…-macos-x64.dmg` |
| Ubuntu, Debian, Linux Mint | `lockwren_…_amd64.deb` (or `_arm64.deb` on Arm) |
| Other Linux | `lockwren-…-linux-x64.tar.gz` (or `-linux-arm64.tar.gz` on Arm) |

Not sure which you have?

- **Windows:** open **Settings › System › About**. "x64-based processor"
  means x64. "ARM-based processor" means Arm.
- **Mac:** open the Apple menu › **About This Mac**. "Chip: Apple M…" means
  Apple silicon. "Processor: Intel" means Intel.
- **Linux:** open a terminal and type `uname -m`. `x86_64` means x64 (Debian
  and Ubuntu call it amd64). `aarch64` means Arm, as in a Raspberry Pi 4 or 5
  with a 64-bit system.

You don't need to install anything else first. Lockwren brings everything it
needs.

## Why you see a warning

The Microsoft Store version is signed by Microsoft, so it installs without
this warning. The other downloads aren't signed with a publisher's
certificate yet. (The Mac app has only an "ad hoc" signature, with no name
in it.) Your computer can't tell who made the file, so it warns you. This is
normal for new free apps. Only download Lockwren from the Microsoft Store or
the [official Releases page](https://github.com/millikens/lockwren/releases).
Lockwren's [Code signing policy](../code-signing-policy.md) explains what's
signed today and what's planned.

## Windows

### From the Microsoft Store

1. Open [Lockwren Password Manager](https://apps.microsoft.com/detail/9NB09HKF92HL)
   in the Microsoft Store.
2. Install it. It's free.
3. Find Lockwren in the Start menu.

It works on both x64 and Arm PCs, with Windows 11 or Windows 10 version 2004
or later. Windows updates it for you.

To uninstall, first turn off browser integration if you turned it on: click
**Database › Browser integration…** and untick **Let browsers fill in logins
from Lockwren**. Windows removes a Store app without letting it undo that, so
your browsers would stay set up for a Lockwren that's gone, and KeePassXC
wouldn't get its place back. Then open **Settings › Apps › Installed apps**,
find Lockwren Password Manager and click **Uninstall**. Your databases aren't
touched.

### With the installer

1. Open the `setup.exe` file you downloaded.
2. If Windows says **"Windows protected your PC"**, click **More info**, then
   **Run anyway**.
3. Click **Install**. Lockwren installs just for you, so it doesn't need an
   administrator password. To install it for everyone on the PC, choose that
   on the first page.
4. Lockwren starts when the install is done. Next time, find it in the Start
   menu.

To update, run the newer installer. Your settings and databases stay as they
are.

To uninstall, open **Settings › Apps › Installed apps**, find Lockwren and
click **Uninstall**. Your databases aren't touched. Uninstalling also takes
Lockwren out of your browsers, and puts KeePassXC back if you used it
before.

## Mac

1. Open the `.dmg` file you downloaded.
2. Drag **Lockwren** onto the **Applications** folder.
3. Open Lockwren from your Applications folder. The first time, macOS says it
   can't check the app. Click **Done**.
4. Open **System Settings › Privacy & Security**. Scroll down and click
   **Open Anyway** next to the message about Lockwren. Enter your Mac password
   if asked.
5. Lockwren opens. From now on, it opens like any other app.

To update, drag the newer Lockwren onto Applications and choose **Replace**.
Your settings and databases stay as they are.

To uninstall, first turn off browser integration if you turned it on: click
**Database › Browser integration…** and untick **Let browsers fill in logins
from Lockwren**. That puts KeePassXC back if you used it before. Then drag
Lockwren from Applications to the Trash.

> Each Mac disk image is opened and started automatically on both kinds of
> Mac before it's published. The first-start steps above can't be checked
> that way, and Lockwren has had less use on Macs than on Windows. Please
> report any problems on the
> [Issues page](https://github.com/millikens/lockwren/issues).

## Linux

### Ubuntu, Debian and Linux Mint

Open the `.deb` file with your software installer. Or open a terminal in the
folder you downloaded it to and type the line for your computer:

```
sudo apt install ./lockwren_*_amd64.deb
```

```
sudo apt install ./lockwren_*_arm64.deb
```

The first is for x64, the second for Arm. Keep the `./` at the start: it
tells apt to install the file you downloaded.

Then start Lockwren from your app menu, or type `lockwren` in a terminal. To
update, install the newer `.deb` the same way.

### Other Linux

1. Open a terminal in the folder you downloaded the `.tar.gz` file to, and
   unpack it. For x64:

   ```
   tar -xzf lockwren-*-linux-x64.tar.gz
   ```

   For Arm, the file ends in `-linux-arm64.tar.gz` instead.
2. Start Lockwren from the folder it made (on Arm, it ends in `-linux-arm64`):

   ```
   ./lockwren-*-linux-x64/Lockwren
   ```

3. To add Lockwren to your app menu, open `lockwren.desktop` from that
   folder in a text editor. Change the `Exec=` line to the full path of
   `Lockwren`, such as `Exec=/home/alex/lockwren-27.1.0-linux-x64/Lockwren %f`,
   and the `Icon=` line to the full path of `lockwren.png` in the same folder.
   Then save a copy of it in `~/.local/share/applications`.

To update, unpack the newer file and start that one instead.

### Uninstalling on Linux

First turn off browser integration if you turned it on: click **Database ›
Browser integration…** and untick **Let browsers fill in logins from
Lockwren**. Then type `sudo apt remove lockwren`, or delete the folder you
unpacked (and the `lockwren.desktop` you copied).

Auto-type isn't available on Linux yet.

> Before each version is published, the `.deb` is installed, started and
> removed, and the `.tar.gz` unpacked and started, on Ubuntu 24.04 (x64 and
> Arm).
> Other Linux systems, and real desktops such as GNOME and KDE, haven't been
> checked yet. Please report any problems on the
> [Issues page](https://github.com/millikens/lockwren/issues).

## Hear about new versions

If you installed Lockwren from the Microsoft Store, Windows updates it for
you. Lockwren itself never checks the internet for updates, so it won't tell
you when a new version is out. If you'd like to know, pick either way below.
Both are free, and you can stop at any time.

### With a feed reader (no account needed)

Add this address to a feed reader, also called an RSS reader:

```
https://lockwren.org/releases.xml
```

Thunderbird has a feed reader built in, and there are many others for
computers and phones. In most of them you click **Add feed** or
**Subscribe** and paste the address. Each new version then shows up as a new
item, usually within two hours of being published.

Only finished versions go in this feed, not test versions. To stop, remove
the feed (unsubscribe) in your reader.

### With a GitHub account

1. Sign in to GitHub and open the
   [Lockwren project](https://github.com/millikens/lockwren).
2. Click **Watch** at the top, then **Custom**.
3. Tick **Releases** and click **Apply**.

GitHub then tells you about each new version, by email or in your GitHub
notifications, depending on your
[notification settings](https://github.com/settings/notifications). It also
tells you about test versions (pre-releases), if there are any. To stop,
click **Watch** again and choose **Participating and @mentions**.

## Next step

[Make or open your database →](getting-started.md)
