# Original KeePass 2.62 files

This folder holds the parts of KeePass 2.62 that Lockwren doesn't build or use.
They're kept for reference, to compare against, and to make it easier to take
future KeePass fixes.

- `KeePass/`: the classic Windows Forms app.
- `KeePass.sln` and `KeePass_N35/N48/N11.sln`: its solutions. The `_N11`
  projects are an earlier port of the classic app to .NET 11.
- `KeePassLib/`: KeePassLib's original project files and the dummy signing key
  (see `ReadMe_PFX.txt`). The library's source code itself is in
  [../KeePassLib/](../KeePassLib), where Lockwren builds it as
  `Lockwren.KeePassLib.csproj`.
- `KeePassLibN/`, `ShInstUtil/`, `Translation/`, `Ext/`, `Docs/` and `Build/`:
  native helpers, the installer utility, translation tools, images and
  resources, documentation (including `Docs/License.txt`), and build scripts.

These solutions won't build where they are now. They expect the KeePassLib
source next to its project files, but it moved to the top-level `KeePassLib/`
folder. To build classic KeePass, use the original KeePass 2.62 source
download.

Everything here is KeePass 2.62 by Dominik Reichl, under the GNU General
Public License, version 2 or later. The import commit (`a113786`) has it
unmodified.
