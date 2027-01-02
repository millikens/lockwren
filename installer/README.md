# Installers

Lockwren's installers are built by GitHub Actions
([.github/workflows/build.yml](../.github/workflows/build.yml)):

| Platform | x64 | arm64 | Made with |
|---|---|---|---|
| Windows 10 (1809) and later | `Lockwren-<version>-win-x64-setup.exe` | `…-win-arm64-setup.exe` | [Inno Setup 6](https://jrsoftware.org/isinfo.php) |
| macOS 14 and later | `Lockwren-<version>-macos-x64.dmg` | `…-macos-arm64.dmg` | `codesign` and `hdiutil` |
| Debian, Ubuntu and relatives | `lockwren_<version>_amd64.deb` | `…_arm64.deb` | `dpkg-deb` |
| Other Linux (glibc 2.27 or later) | `lockwren-<version>-linux-x64.tar.gz` | `…-linux-arm64.tar.gz` | `tar` |

Each one carries its own .NET runtime, so nothing needs installing first.

Each Windows build also makes `Lockwren-<version>-win-<arch>.msix` for the
Microsoft Store (with MakeAppx). It isn't part of the release: see
[The Microsoft Store](#the-microsoft-store).

## When they're built

- **Every push to main, and every pull request:** the tests run on Windows,
  Linux and both kinds of Mac, and all eight installers are built. Each Mac
  also opens its new `.dmg` and starts the app in it (see
  [macos/TESTING.md](macos/TESTING.md)). The installers are kept for 14 days
  under **Artifacts** on the run's page in the Actions tab. Their version is
  `<Version>-build.<run>`, such as `26.3.0-build.12`.
- **A version tag**, such as `v26.3.0`: the same, then a **draft release**
  with the installers and `SHA256SUMS.txt`. Check it on the Releases page and
  publish it by hand. The tag must match `<Version>` in
  `Directory.Build.props`, or the build stops.

To make a release:

1. Set `<Version>` in `Directory.Build.props` and push that to main.
2. `git tag v26.3.0` and `git push origin v26.3.0`.
3. When the run finishes, open the draft on the Releases page, check it and
   click **Publish release**.

Publishing is what tells people about it; nothing else needs sending:

- **People watching releases on GitHub** hear from GitHub straight away. That
  includes pre-releases, so tick **Set as a pre-release** only when you mean
  to announce a test version to them.
- **The feed on lockwren.org** (`https://lockwren.org/releases.xml`) is
  remade from GitHub's latest release every hour, so it shows the new version
  within about two hours (one for the site, up to one more for Cloudflare's
  copy). GitHub's latest release is never a draft or a pre-release, and the
  feed accepts only a plain `v1.2.3` tag. The app itself never checks.

Drafts tell nobody, so a failed or half-checked build never goes out. To try
the feed without a release, run the site's test deploy: it builds the site,
checks that the feed shows the current release, and that the site still
starts (with no feed) when GitHub can't be reached. If a version was
published by mistake, delete it or make it a pre-release: the feed moves back
to the previous version within two hours, but emails GitHub already sent, and
feed readers that already fetched it, can't be called back.

The repository is public, so GitHub Actions minutes cost nothing on these
runners.

## The scripts

| Script | What it does |
|---|---|
| `stage.sh <rid> <folder> [store]` | Builds the app for one platform (`win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64`) into a folder with its runtime, the browser proxy and the licences. With `store`, it's the Microsoft Store's build (Windows only). Runs anywhere with the .NET 11 SDK (on Windows, in Git Bash). |
| `windows/lockwren.iss` | The Inno Setup script. It installs for the current user without admin rights, or for everyone if chosen. |
| `windows/make-msix.ps1` | Packs a folder staged with `store` into the Store's `.msix`, with `windows/msix/AppxManifest.xml` and logos made from `branding/lockwren`. `-TestSign` adds a copy signed with a self-signed certificate, for installing it on a test PC. Windows only. |
| `macos/make-dmg.sh` | Wraps the folder in `Lockwren.app`, signs it ad hoc and makes the `.dmg`. macOS only. |
| `macos/smoke-test.sh <dmg> <arch>` | Opens a `.dmg`, checks the app in it and starts it with a made-up home folder. macOS only. [macos/TESTING.md](macos/TESTING.md) has the checks a person still makes on a real Mac. |
| `linux/make-packages.sh` | Makes the `.deb` (installs to `/opt/lockwren`, starts as `lockwren`) and the `.tar.gz`. Linux only. |
| `linux/smoke-test.sh <folder> <x64\|arm64>` | Installs the `.deb`, checks its files, starts Lockwren and removes it again, then unpacks and starts the `.tar.gz`. Needs a display (CI uses Xvfb) and sudo. Linux only. |
| `release-notes.md` | The notes at the top of each release: which file to pick, and the unsigned warnings. `@VERSION@` becomes the version. |

### The browser proxy

Browsers start `lockwren-proxy`, which Lockwren copies into the user's
profile. Away from the app's folder it can't use the app's runtime, so the
installers ship it as one self-contained, trimmed file (about 13 MB).
Lockwren sees that its `runtimeconfig.json` isn't there and copies only that
file. A development build (`dotnet build`) still uses the installed .NET.

### Downloads during the build

Lockwren uses no NuGet packages. A self-contained build does download
Microsoft's own .NET runtime packs and the trimming tool for the proxy, from
nuget.org: they're the .NET runtime itself, as `dotnet` installs it. On
Windows, Inno Setup comes from the runner image, or Chocolatey if it isn't
there. `make-msix.ps1` downloads Microsoft's
`Microsoft.Windows.SDK.BuildTools` package from nuget.org for MakeAppx,
MakePri and SignTool, at a fixed version, and refuses it if its SHA-512
isn't the one in the script.

## The Microsoft Store

Issue [#24](https://github.com/millikens/lockwren/issues/24) tracks putting
Lockwren in the Microsoft Store. Microsoft signs the MSIX packages it
publishes, so installing from the Store shows no SmartScreen warning, and
Store installs update themselves.

### How the Store build differs

It's built from the same source, with one switch:
`installer/stage.sh win-x64 _stage-store store` passes
`-p:LockwrenStore=true`, which defines `LOCKWREN_STORE`. The code asks
`BrowserRegistration.StoreBuild` in the few places that differ, so both
builds are compiled and tested from `main`. In
`windows/msix/AppxManifest.xml`:

- **`runFullTrust`, and nothing else:** Lockwren runs as an ordinary desktop
  program, as it does from the installer. 26.3.0's package also asked for
  `unvirtualizedResources`, to turn off registry and file virtualization,
  and failed certification on policy 10.6.3.
- **Browser integration, registered another way:** Windows keeps an MSIX
  app's own writes to `HKEY_CURRENT_USER` and its new files in AppData in a
  private copy only it sees. Browsers find the program that answers the
  extension through a registry key, and would never see one the package
  wrote itself. So when browser integration is switched on, the Store build
  (`BrowserRegistration.cs`):
  - reads and writes the browsers' four keys through `reg.exe`, which it
    starts. Windows runs a program that a packaged app starts as an ordinary
    program, outside the package (the default, documented under
    `PROC_THREAD_ATTRIBUTE_DESKTOP_APP_POLICY`), so `reg.exe` works on the
    registry the browsers read. It reads a key with `reg export`, whose file
    keeps every letter of a path. Each of those gets a folder of its own as
    its `TEMP`: `reg export` writes to a file in `TEMP` first, under a name
    it takes from the clock, and two that start together can end up with
    each other's key. What comes back is only used if it is that key's
    file, whole;
  - keeps its manifests and its copy of `lockwren-proxy.exe` in the package's
    own folder, `%LOCALAPPDATA%\Packages\<family name>\LocalCache\Lockwren\browser`,
    named by that full path. It's the same path for every program, has no
    version in it, and the browsers can start the copy from there. The
    proxy reaches Lockwren over a named pipe, which Windows doesn't keep to
    the package.

  With it off, the Store build writes nothing outside its package. The
  workflow's Windows job checks all of this on an installed package, with a
  stand-in for a browser and with Edge, Firefox and Chrome
  (`windows/store-browsers.ps1`). Whether Store certification accepts
  registering this way isn't known until a submission with it has passed.
- **Windows 10 2004 or later:** every Windows 10 Microsoft still supports
  (22H2) is newer.
- **Languages:** the package declares only `en-us`, so the Store listing can
  start in English. Lockwren itself still follows the system language.

MSIX has no uninstall step, so removing the Store app can't run
`Lockwren.exe --unregister-browsers` the way the installer's uninstaller
does. Windows deletes the package's folder, and with it the manifests and
the copy of the proxy, but the four registry keys stay, naming a manifest
that's gone, and a registration Lockwren replaced (KeePassXC's) isn't put
back. Browsers treat that as no host being there. Switching browser
integration off before uninstalling leaves nothing behind, and the guide
says so.

### Setting up the Store (once)

1. Make a free individual developer account on the Microsoft Store
   developer site (**Get started for free**). Microsoft checks
   an ID and a selfie.
2. Reserve the app's name. Done: "Lockwren" was taken, so it's **Lockwren
   Password Manager** (Store ID 9NB09HKF92HL,
   https://apps.microsoft.com/detail/9NB09HKF92HL, live since January 2027). Its
   **Product identity** values are the defaults at the top of
   `windows/make-msix.ps1`, and the manifest's `DisplayName` is that name.
   Start and the taskbar still say "Lockwren".
3. Fill in the listing: description, screenshots, the privacy policy
   (https://lockwren.org/privacy.html), and in the licence terms the GPL-2.0
   with a link to the source.
4. In **Submission options › Restricted capabilities**, explain
   `runFullTrust`, with the text in `windows/msix/store-listing.md`.

### Each release

1. After tagging, open the tag's run in the Actions tab and download
   `store-win-x64` and `store-win-arm64` under **Artifacts**.
2. In Partner Center, start a new submission, upload both `.msix` files
   under **Packages**, and submit.

The Store wants a version newer than the last one it published. The script
uses `<Version>` from `Directory.Build.props` plus `.0`, such as `26.3.0.0`.

To try a package on a test PC first, take `store-test-win-x64` (or
`-arm64`) from any run's **Artifacts**, or run `make-msix.ps1` with
`-TestSign`. In an admin PowerShell, add `Lockwren-msix-test.cer` to Local
Machine › Trusted People
(`Import-Certificate -FilePath Lockwren-msix-test.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople`),
then open the `-test.msix`. The certificate is made for that one build, so
take it out of Trusted People again afterwards. CI does this on x64 with
every build: it installs the package, checks that it asks only for full
trust and that nothing written from inside it reaches the real registry or
AppData, starts Lockwren, checks that it registers nothing with the
browsers while browser integration is off, and then checks browser
integration as described above, before uninstalling.

## Signing

Nothing is signed with a publisher's certificate yet. The Mac app is signed
ad hoc by `macos/make-dmg.sh` (Apple silicon won't run an unsigned app), with
no Developer ID and no notarization. The Windows and Linux files aren't
signed at all. So:

- **Windows** SmartScreen says "Windows protected your PC" until the
  installer has a reputation. Click **More info** › **Run anyway**.
- **macOS** won't open the app the first time. The user opens **System
  Settings › Privacy & Security** and clicks **Open Anyway**.

The user guide explains this: [Installing Lockwren](../docs/user-guide/installing.md).

### Signing on Windows: SignPath Foundation

[SignPath Foundation](https://signpath.org) signs open-source projects for
free ([its terms](https://signpath.org/terms)). The signed files name
"SignPath Foundation" as their publisher. What it asks for, and where
Lockwren stands:

- An OSI-approved licence for everything, and no closed-source parts:
  GPL-2.0-or-later, and the bundled libraries are MIT or BSD.
- Already released, and actively maintained: v26.1.0, v26.2.0 and
  v26.3.0 are published.
- Built from source by an automated build: `.github/workflows/build.yml`.
- The same product name and version on every signed file: Lockwren and
  lockwren-proxy both take theirs from `Directory.Build.props`.
- A proper uninstall that undoes what Lockwren changed: the Windows
  uninstaller runs `Lockwren.exe --unregister-browsers`, and the build
  checks it (the "Install and uninstall" step).
- A [Code signing policy](../docs/code-signing-policy.md), linked from the
  home page and the download and release pages (lockwren.org's home page
  and download section, the README and each release), with the team's roles
  (authors, reviewers, approvers) and a privacy statement.
- Two-step verification on GitHub and SignPath for everyone with a role.
  Check it's on before applying.
- Each release approved for signing by hand.
- A "verifiable reputation". SignPath judges this case by case: no number
  of stars or downloads is required, and a new project may be told "not
  yet". It's the weakest part of Lockwren's application, so give real
  evidence: release and download counts, links to any discussions or
  mentions, and, once a release has them, its
  [build provenance attestations](https://github.com/millikens/lockwren/issues/22),
  which let anyone check where each file came from.

#### Applying

The form is at <https://signpath.org/apply>. Keep a copy of your answers
outside the repository: the form asks for personal details, and it's easy to
lose a half-filled browser tab.

| Field | What to put |
|---|---|
| Project name | Lockwren |
| Repository URL | https://github.com/millikens/lockwren |
| Homepage URL | https://lockwren.org |
| Download URL | https://lockwren.org (it must mention SignPath Foundation: see below) |
| Privacy policy URL | https://lockwren.org/privacy.html |
| Tagline | One sentence; it may be shown on signpath.org |
| Category | Productivity (there's no Security category) |
| Description | What Lockwren is, its licence, how releases are built, which files would be signed and that third-party libraries ship unsigned. Ask them to confirm the KeePassLib and Avalonia point. |
| Reputation | The evidence described above, with today's numbers |
| Maintainer type | Individual maintainer(s) |
| Build system | GitHub Actions |
| Name and email | The maintainer's; they become the SignPath account |

Then tick the Code of Conduct box, the box allowing SignPath to store your
details, and the CAPTCHA, and submit.

The download page has to mention SignPath Foundation, but it must stay
true at each stage. lockwren.org's download note says:

1. Before applying: "We're planning to apply to SignPath Foundation to sign
   the Windows downloads; until then they're unsigned."
2. After applying: "We've applied to SignPath Foundation…", with the same
   "until then they're unsigned".
3. After a signed release is out: see step 3 below.

Lockwren signs only its own files: the setup `.exe`, `Lockwren.exe`,
`Lockwren.dll` and `lockwren-proxy.exe`. KeePassLib, Avalonia and the other
libraries ship unsigned, as the terms allow. KeePassLib is a modified copy of
KeePass's, and Avalonia is built here from source, so ask SignPath to confirm
this when applying.

Until it's accepted, nothing may say Windows files are signed: the policy
page describes SignPath as planned. Once Lockwren is accepted:

1. Add SignPath's line to the policy page and to `release-notes.md`: "Free
   code signing provided by [SignPath.io](https://about.signpath.io),
   certificate by [SignPath Foundation](https://signpath.org)".
2. Add signing to the `windows` job, for version tags: the staged program
   files go to SignPath before Inno Setup packs them, then the installer
   itself. Each waits for the approval. If the release job attests its
   files, that step must still run on the final, signed files, since
   signing changes a file's checksum.
3. Once a signed release is out, move SignPath from "Planned" to "Today" in
   the policy page, and reword everything that says the Windows downloads
   aren't signed: the warning sections of `release-notes.md`, this page and
   the user guide's `installing.md`, the troubleshooting page, the README,
   and on lockwren.org the download note, the FAQ and the comparison page.

### Signing on macOS

Signing and notarization need a paid Apple Developer Program membership. Its
fee waiver is only for nonprofit organisations, schools and government
bodies.
