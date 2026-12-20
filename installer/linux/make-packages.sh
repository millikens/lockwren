#!/usr/bin/env bash
# Packages a staged folder (installer/stage.sh) for Linux: a .deb for Debian,
# Ubuntu and their relatives, and a .tar.gz for everything else. Runs on Linux.
#
#   installer/linux/make-packages.sh <linux-x64|linux-arm64> <version> <staged folder> <output folder>
set -euo pipefail

rid=${1:?rid}
version=${2:?version}
stage=${3:?staged folder}
out=${4:?output folder}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
arch=${rid#linux-}
case $arch in
	x64) debarch=amd64 ;;
	arm64) debarch=arm64 ;;
	*) echo "Unknown architecture: $arch" >&2; exit 1 ;;
esac
mkdir -p "$out"
work=$(mktemp -d)
chmod +x "$stage/Lockwren" "$stage/lockwren-proxy"

# ---- .tar.gz: the program folder, with a desktop entry and icon to copy ----
name="lockwren-$version-linux-$arch"
cp -R "$stage" "$work/$name"
cp "$here/lockwren.desktop" "$work/$name/lockwren.desktop"
cp "$root/branding/lockwren/png/lockwren-256.png" "$work/$name/lockwren.png"
tar -C "$work" -czf "$out/$name.tar.gz" "$name"

# ---- .deb: the program in /opt/lockwren, started as "lockwren" ----
pkg="$work/deb"
mkdir -p "$pkg/DEBIAN" "$pkg/opt" "$pkg/usr/bin" "$pkg/usr/share/applications" "$pkg/usr/share/doc/lockwren"
cp -R "$stage" "$pkg/opt/lockwren"
# A script, not a link: the app finds its files beside the real program
printf '#!/bin/sh\nexec /opt/lockwren/Lockwren "$@"\n' > "$pkg/usr/bin/lockwren"
chmod 755 "$pkg/usr/bin/lockwren"
cp "$here/lockwren.desktop" "$pkg/usr/share/applications/lockwren.desktop"
for n in 16 24 32 48 64 128 256 512; do
	d="$pkg/usr/share/icons/hicolor/${n}x${n}/apps"
	mkdir -p "$d"
	cp "$root/branding/lockwren/png/lockwren-$n.png" "$d/lockwren.png"
done
cp "$root/LICENSE" "$pkg/usr/share/doc/lockwren/copyright"

# Debian versions sort "~" before anything, so 26.3.0~build5 < 26.3.0
debversion=${version//-/\~}
size=$(du -sk "$pkg" | cut -f1)
cat > "$pkg/DEBIAN/control" <<EOF
Package: lockwren
Version: $debversion
Architecture: $debarch
Maintainer: Lockwren <9621082+millikens@users.noreply.github.com>
Installed-Size: $size
Depends: libc6 (>= 2.27), libstdc++6, libgcc-s1 | libgcc1, zlib1g, libfontconfig1, libx11-6, libice6, libsm6, libxi6, libxrandr2, libxcursor1
Section: utils
Priority: optional
Homepage: https://github.com/millikens/lockwren
Description: Password manager built on KeePass
 Lockwren keeps your passwords in an encrypted KeePass (.kdbx) database
 that you open with one master password. It works offline, with no account.
EOF
find "$pkg" -type d -exec chmod 755 {} +
deb="$out/lockwren_${debversion}_${debarch}.deb"
dpkg-deb --root-owner-group --build "$pkg" "$deb"

rm -rf "$work"
echo "Made $out/$name.tar.gz and $deb"
