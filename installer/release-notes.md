## Download

Pick the file for your computer:

| Your computer | Download |
|---|---|
| Windows (most PCs) | [Lockwren-@VERSION@-win-x64-setup.exe](https://github.com/millikens/lockwren/releases/download/v@VERSION@/Lockwren-@VERSION@-win-x64-setup.exe) |
| Windows on Arm (such as Snapdragon laptops) | [Lockwren-@VERSION@-win-arm64-setup.exe](https://github.com/millikens/lockwren/releases/download/v@VERSION@/Lockwren-@VERSION@-win-arm64-setup.exe) |
| Mac with Apple silicon (M1 or newer) | [Lockwren-@VERSION@-macos-arm64.dmg](https://github.com/millikens/lockwren/releases/download/v@VERSION@/Lockwren-@VERSION@-macos-arm64.dmg) |
| Mac with an Intel chip | [Lockwren-@VERSION@-macos-x64.dmg](https://github.com/millikens/lockwren/releases/download/v@VERSION@/Lockwren-@VERSION@-macos-x64.dmg) |
| Ubuntu, Debian, Linux Mint | [lockwren_@VERSION@_amd64.deb](https://github.com/millikens/lockwren/releases/download/v@VERSION@/lockwren_@VERSION@_amd64.deb), or [lockwren_@VERSION@_arm64.deb](https://github.com/millikens/lockwren/releases/download/v@VERSION@/lockwren_@VERSION@_arm64.deb) on Arm |
| Other Linux | [lockwren-@VERSION@-linux-x64.tar.gz](https://github.com/millikens/lockwren/releases/download/v@VERSION@/lockwren-@VERSION@-linux-x64.tar.gz), or [lockwren-@VERSION@-linux-arm64.tar.gz](https://github.com/millikens/lockwren/releases/download/v@VERSION@/lockwren-@VERSION@-linux-arm64.tar.gz) on Arm |

Each one has everything Lockwren needs, so you don't have to install
anything else first. For step-by-step help, and how to tell which kind of
computer you have, see
[Installing Lockwren](https://github.com/millikens/lockwren/blob/main/docs/user-guide/installing.md).

## You'll see a warning

These downloads aren't signed with a publisher's certificate yet (the Mac
app is signed only ad hoc, without an Apple Developer ID), so your computer
can't tell who made them. That's normal for a new free app.

- **Windows** says "Windows protected your PC". Click **More info**, then
  **Run anyway**.
- **Mac** won't open Lockwren the first time. Open **System Settings ›
  Privacy & Security**, scroll down and click **Open Anyway**.

Only download Lockwren from this page. To check that a download wasn't
changed, compare its SHA-256 checksum with the one in `SHA256SUMS.txt`.
To check that it was built by this repository's GitHub Actions build, run
`gh attestation verify <file> --repo millikens/lockwren` with the
[GitHub CLI](https://cli.github.com). How
releases are built and signed is in the
[Code signing policy](https://github.com/millikens/lockwren/blob/main/docs/code-signing-policy.md).

## Good to know

- Auto-type works on Windows only, for now.
- Lockwren has had much less testing on Mac and Linux than on Windows. Please
  report problems on the [Issues page](https://github.com/millikens/lockwren/issues).
- Lockwren opens the same `.kdbx` databases as KeePass and KeePassXC. Keep a
  backup of yours while you try it.
- Lockwren never checks for updates by itself. To hear about the next
  version, see
  [Hear about new versions](https://github.com/millikens/lockwren/blob/main/docs/user-guide/installing.md#hear-about-new-versions).
