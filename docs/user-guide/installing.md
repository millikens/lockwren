# Installing Lockwren

[← Back to the guide](README.md)

Download Lockwren from the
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

You don't need to install anything else first. Lockwren brings everything it
needs.

## Why you see a warning

Lockwren is new, and its installers aren't signed with a paid certificate
yet. Your computer can't tell who made the file, so it warns you. This is
normal for new free apps. Only download Lockwren from the
[official Releases page](https://github.com/millikens/lockwren/releases).
Lockwren's [Code signing policy](../code-signing-policy.md) explains its
plans for signing.

## Windows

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

To uninstall, first turn off browser integration if you turned it on: click
**Database › Browser integration…** and untick **Let browsers fill in logins
from Lockwren**. That puts KeePassXC back if you used it before. Then drag
Lockwren from Applications to the Trash.

> Lockwren has had less testing on Mac than on Windows so far. Please report
> any problems on the
> [Issues page](https://github.com/millikens/lockwren/issues).

## Linux

**Ubuntu, Debian and Linux Mint:** open the `.deb` file with your software
installer, or run:

```
sudo apt install ./lockwren_*_amd64.deb
```

Then start Lockwren from your app menu, or type `lockwren` in a terminal.

**Other Linux:** unpack the `.tar.gz` file anywhere you like and run
`Lockwren` inside the folder. The folder also has a `lockwren.desktop` file
and an icon, if you want to add Lockwren to your app menu.

To uninstall, first turn off browser integration if you turned it on: click
**Database › Browser integration…** and untick **Let browsers fill in logins
from Lockwren**. Then run `sudo apt remove lockwren`, or delete the folder
you unpacked.

Auto-type isn't available on Linux yet.

> Lockwren has had less testing on Linux than on Windows so far. Please report
> any problems on the
> [Issues page](https://github.com/millikens/lockwren/issues).

## Next step

[Make or open your database →](getting-started.md)
