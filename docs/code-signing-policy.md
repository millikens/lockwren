# Code signing policy

Code signing lets your computer check who made a program, and that nobody
changed it after it was built.

## Today: no publisher signature

Apart from the Microsoft Store version, Lockwren's downloads aren't signed
with a publisher's certificate yet, so your computer can't tell who made them
and warns you the first time.
[Installing Lockwren](user-guide/installing.md#why-you-see-a-warning)
explains what to click.

| Download | Signed today? |
|---|---|
| [Microsoft Store version](https://apps.microsoft.com/detail/9NB09HKF92HL) | Yes, by Microsoft. |
| Windows installers (`.exe`) | No. Windows SmartScreen says "Windows protected your PC". |
| Mac disk images (`.dmg`) | Only ad hoc: the build signs the app without a name, because Apple silicon Macs won't run an app with no signature at all. That isn't an Apple Developer ID signature, and Apple hasn't notarized it, so macOS asks before opening it the first time. |
| Linux packages (`.deb`, `.tar.gz`) | No. |

What every release has today:

- It's built from that version's source code by this repository's
  [GitHub Actions build](../.github/workflows/build.yml), never on anyone's
  own computer.
- The build runs the tests on Windows, both kinds of Mac and Linux, and
  installs and starts each Mac and Linux download, before it makes a
  **draft** release.
- The release page lists every file's SHA-256 checksum in `SHA256SUMS.txt`,
  so you can check that the file you got is the one that was built.
- The maintainer checks the draft and publishes it by hand.

Starting with the release after 26.3.0, every file also has a **build
provenance attestation**: a record, signed through GitHub, that says which
workflow run in this repository built the file, from which version tag. It
proves where a download came from, not who made it, so it doesn't stop the
Windows or Mac warnings. To check a file, install the
[GitHub CLI](https://cli.github.com) and run:

```
gh attestation verify <file> --repo millikens/lockwren
```

with the downloaded file's name in place of `<file>`. It should say the
file was verified and name `.github/workflows/build.yml` in this
repository. If it doesn't, don't run
the file, and please tell us on the
[Issues page](https://github.com/millikens/lockwren/issues).

## Planned: Windows signing through SignPath Foundation

Lockwren plans to sign its Windows files through
[SignPath Foundation](https://signpath.org), which signs open-source
software for free. Lockwren hasn't been accepted yet, so nothing below
happens yet. This page will say so when it does, and each signed release
will then say:

> Free code signing provided by [SignPath.io](https://about.signpath.io),
> certificate by [SignPath Foundation](https://signpath.org)

### What will be signed

Only files that this repository's GitHub Actions build makes from a version
tag:

- The Windows installers: `Lockwren-<version>-win-x64-setup.exe` and
  `Lockwren-<version>-win-arm64-setup.exe`
- The app: `Lockwren.exe` and `Lockwren.dll`
- `lockwren-proxy.exe`, the small helper that browsers start for
  [browser integration](user-guide/browsers-and-passkeys.md)

The installers also hold libraries from other open-source projects, such as
KeePassLib from KeePass, and Avalonia and SkiaSharp
([ThirdParty/README.md](../ThirdParty/README.md) lists them). Lockwren won't
sign those. The .NET files come already signed by Microsoft.

### How a release will be signed

1. The maintainer tags a new version in this repository.
2. GitHub Actions builds every installer from that version's source code and
   runs the tests.
3. The Windows files go to SignPath, which checks that they came from this
   repository's build.
4. The maintainer checks the release and approves the signing by hand.
   Nothing is signed without that approval.
5. The signed files are attached to the release on the
   [Releases page](https://github.com/millikens/lockwren/releases).

### Mac and Linux

There's no plan yet to sign the Mac app with an Apple Developer ID or to
have it notarized: both need a paid Apple Developer Program membership.
There's no plan yet to sign the Linux packages either. Until then, compare
their checksums with `SHA256SUMS.txt`, or check their attestations as shown
above.

## Team and roles

Lockwren has one maintainer, [millikens](https://github.com/millikens), who
holds every role:

| Role | Who | What it means |
|---|---|---|
| Author (committer) | [millikens](https://github.com/millikens) | Can change the source code in this repository. |
| Reviewer | [millikens](https://github.com/millikens) | Reviews every change from anyone else (a pull request) before it goes in. |
| Approver | [millikens](https://github.com/millikens) | Publishes each release, and will approve each one before it's signed. |

Everyone with a role uses two-step verification (multi-factor
authentication) on GitHub, and will on SignPath too.

## Privacy policy

This program will not transfer any information to other networked systems
unless specifically requested by the user or the person installing or
operating it.

What that means for Lockwren:

- It has no accounts, ads, tracking or usage statistics, and it doesn't
  check for updates. (To hear about new versions, see
  [Hear about new versions](user-guide/installing.md#hear-about-new-versions).)
- Your databases stay in the files and folders you choose. If you keep one on
  a network drive, it's read and saved over that network, because you put it
  there.
- Browser integration only talks to browsers on the same computer, through
  the KeePassXC-Browser extension. Nothing goes over the network.
- When you open an entry's web address, Lockwren hands it to your browser,
  because you asked it to.
- KeePass's library and the user interface libraries Lockwren includes have had
  their network code taken out. [ThirdParty/README.md](../ThirdParty/README.md#what-can-still-reach-a-network)
  lists exactly what can still reach a network.

## Report a problem

If you think a Lockwren download wasn't built from this repository, or
anything about a release looks wrong, please tell us on the
[Issues page](https://github.com/millikens/lockwren/issues).
