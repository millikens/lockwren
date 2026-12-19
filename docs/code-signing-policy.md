# Code signing policy

Code signing lets your computer check who made a program, and that nobody
changed it after it was built.

## Status

Lockwren's installers aren't signed yet. Lockwren plans to sign its Windows
files through [SignPath Foundation](https://signpath.org), which signs
open-source software for free. Until then, Windows and macOS show a warning
the first time you install Lockwren.
[Installing Lockwren](user-guide/installing.md#why-you-see-a-warning)
explains what to do.

## What gets signed

Only files that this repository's
[GitHub Actions build](../.github/workflows/build.yml) makes from a version
tag. Nothing built on anyone's own computer is signed.

- The Windows installers: `Lockwren-<version>-win-x64-setup.exe` and
  `Lockwren-<version>-win-arm64-setup.exe`
- The app: `Lockwren.exe` and `Lockwren.dll`
- `lockwren-proxy.exe`, the small helper that browsers start for
  [browser integration](user-guide/browsers-and-passkeys.md)

The installers also hold libraries from other open-source projects, such as
KeePassLib from KeePass, and Avalonia and SkiaSharp
([ThirdParty/README.md](../ThirdParty/README.md) lists them). Lockwren
doesn't sign those. The .NET files come already signed by Microsoft.

The Mac and Linux downloads aren't signed. For every download, on every
system, the release page lists its SHA-256 checksum in `SHA256SUMS.txt`, so
you can check that the file you got is the one that was built.

## How a release is signed

1. The maintainer tags a new version in this repository.
2. GitHub Actions builds every installer from that version's source code and
   runs the tests.
3. The Windows files go to SignPath, which checks that they came from this
   repository's build.
4. The maintainer checks the release and approves the signing by hand.
   Nothing is signed without that approval.
5. The signed files are attached to the release on the
   [Releases page](https://github.com/millikens/lockwren/releases).

## Team and roles

Lockwren has one maintainer, [millikens](https://github.com/millikens), who
holds every role:

| Role | Who | What it means |
|---|---|---|
| Committer | [millikens](https://github.com/millikens) | Can change the source code in this repository. |
| Reviewer | [millikens](https://github.com/millikens) | Reviews every change from anyone else (a pull request) before it goes in. |
| Approver | [millikens](https://github.com/millikens) | Approves each release before it's signed. |

Everyone with a role signs in to GitHub and SignPath with two-step
verification.

## Privacy policy

This program will not transfer any information to other networked systems
unless specifically requested by the user or the person installing or
operating it.

What that means for Lockwren:

- It has no accounts, ads, tracking or usage statistics, and it doesn't
  check for updates.
- Your databases stay in the files and folders you choose. If you keep one on
  a network drive, it's read and saved over that network, because you put it
  there.
- Browser integration only talks to browsers on the same computer, through
  the KeePassXC-Browser extension. Nothing goes over the network.
- When you open an entry's web address, Lockwren hands it to your browser,
  because you asked it to.
- The user interface libraries Lockwren includes have had their network code
  taken out. [ThirdParty/README.md](../ThirdParty/README.md#what-can-still-reach-a-network)
  lists exactly what can still reach a network.

## Report a problem

If you think a signed Lockwren file wasn't built from this repository, or
anything about a release looks wrong, please tell us on the
[Issues page](https://github.com/millikens/lockwren/issues).
