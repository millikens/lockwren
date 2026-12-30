#!/usr/bin/env bash
# Builds everything Lockwren needs for one platform into a folder, ready to
# be packaged: the app with its own .NET runtime (nothing to install first),
# the browser proxy as one self-contained file, and the licences.
#
#   installer/stage.sh <rid> <folder> [store]
#
# <rid>: win-x64, win-arm64, linux-x64, linux-arm64, osx-x64 or osx-arm64.
# "store" makes the Microsoft Store's build (LockwrenStore in Lockwren.csproj),
# for installer/windows/make-msix.ps1.
# Runs on Windows (Git Bash), macOS and Linux. Needs the .NET 11 SDK.
set -euo pipefail

rid=${1:?rid}
out=${2:?folder}
flavor=${3:-}
[[ -z $flavor || ( $flavor == store && $rid == win-* ) ]] || { echo "Unknown build: $flavor for $rid" >&2; exit 1; }
root=$(cd "$(dirname "$0")/.." && pwd)

rm -rf "$out"
mkdir -p "$out"
common=(-c Release -r "$rid" --self-contained -p:DebugType=none -nologo)

# The app. Its .NET runtime comes with it: Microsoft's runtime packs are the
# only thing the build downloads.
app=()
[[ $flavor == store ]] && app=(-p:LockwrenStore=true)
dotnet publish "$root/Lockwren/Lockwren.csproj" "${common[@]}" ${app[@]+"${app[@]}"} -o "$out"

# The proxy that browsers start. It's copied into the user's profile and run
# from there, away from the app's runtime, so it carries its own: one file,
# trimmed to what it uses. Without its runtimeconfig.json beside it, Lockwren
# knows to copy only this file (see BrowserRegistration.CopyProxy).
tmp="$out.proxy"
rm -rf "$tmp"
dotnet publish "$root/Lockwren.BrowserProxy/Lockwren.BrowserProxy.csproj" "${common[@]}" \
	-p:PublishSingleFile=true -p:PublishTrimmed=true -o "$tmp"
exe=lockwren-proxy
[[ $rid == win-* ]] && exe=lockwren-proxy.exe
cp "$tmp/$exe" "$out/$exe"
rm -rf "$tmp"
# The app's own deps.json still lists lockwren-proxy.dll, so that stays
rm -f "$out/lockwren-proxy.runtimeconfig.json" "$out/lockwren-proxy.deps.json"
find "$out" -name '*.pdb' -delete

# So make-msix.ps1 can tell this build from the installer's, which mustn't
# go in a package: it would register with browsers where they can't see it
if [[ $flavor == store ]]; then echo "Lockwren, built for the Microsoft Store (LockwrenStore=true)" > "$out/store-build.txt"; fi

# Licences: Lockwren's (GPL), KeePass's, the bundled libraries' and .NET's
lic="$out/licenses"
mkdir -p "$lic"
cp "$root/LICENSE" "$lic/Lockwren-LICENSE.txt"
cp "$root/KeePass-2.62/Docs/License.txt" "$lic/KeePass-License.txt"
cp "$root/ThirdParty/README.md" "$lic/ThirdParty-README.md"
cp "$root/ThirdParty/Avalonia/licence.md" "$lic/Avalonia-LICENSE.md"
cp "$root/ThirdParty/Avalonia/external/XamlX/LICENSE" "$lic/XamlX-LICENSE.txt"
cp "$root/ThirdParty/Avalonia/external/Avalonia.DBus/LICENSE.md" "$lic/Avalonia.DBus-LICENSE.md"
cp "$root/ThirdParty/SkiaSharp/LICENSE.md" "$lic/SkiaSharp-LICENSE.md"
cp "$root/ThirdParty/Tmds.DBus/COPYING" "$lic/Tmds.DBus-LICENSE.txt"
cp "$root/ThirdParty/MicroCom/LICENSE" "$lic/MicroCom-LICENSE.txt"
cp "$root/ThirdParty/Tabler/LICENSE" "$lic/TablerIcons-LICENSE.txt"
cp "$root/ThirdParty/Native/licenses/"* "$lic/"
dotnet_root=${DOTNET_ROOT:-$(dirname "$(readlink -f "$(command -v dotnet)")")}
for f in LICENSE.txt ThirdPartyNotices.txt; do
	[[ -f "$dotnet_root/$f" ]] && cp "$dotnet_root/$f" "$lic/dotnet-$f"
done

echo "Staged $rid in $out"
