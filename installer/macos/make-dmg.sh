#!/usr/bin/env bash
# Wraps a staged folder (installer/stage.sh) in Lockwren.app and puts that
# in a disk image with a shortcut to Applications. Runs on macOS.
#
#   installer/macos/make-dmg.sh <osx-x64|osx-arm64> <version> <staged folder> <output folder>
#
# The app is signed ad hoc (no Apple Developer ID): Apple silicon Macs
# need some signature to run it, and Gatekeeper still asks the first time.
set -euo pipefail

rid=${1:?rid}
version=${2:?version}
stage=${3:?staged folder}
out=${4:?output folder}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
arch=${rid#osx-}
numeric=${version%%-*} # Bundle versions are numbers only

work=$(mktemp -d)
app="$work/Lockwren.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp -R "$stage/." "$app/Contents/MacOS/"
cp "$root/branding/lockwren/lockwren.icns" "$app/Contents/Resources/lockwren.icns"
sed "s/@VERSION@/$numeric/g" "$here/Info.plist" > "$app/Contents/Info.plist"
chmod +x "$app/Contents/MacOS/Lockwren" "$app/Contents/MacOS/lockwren-proxy"

# Ad hoc signature over the whole bundle, inside out
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict "$app"

dmgroot="$work/dmg"
mkdir -p "$dmgroot"
mv "$app" "$dmgroot/"
ln -s /Applications "$dmgroot/Applications"
mkdir -p "$out"
dmg="$out/Lockwren-$version-macos-$arch.dmg"
rm -f "$dmg"
hdiutil create -volname "Lockwren $version" -srcfolder "$dmgroot" -fs HFS+ -format UDZO -ov "$dmg"
rm -rf "$work"
echo "Made $dmg"
