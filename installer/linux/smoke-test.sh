#!/usr/bin/env bash
# Installs and starts Lockwren from its Linux packages, as the guide tells
# people to: the .deb with apt, and the .tar.gz unpacked and run where it is.
# Each one has to start, show its window and keep running; then the .deb is
# removed again. Runs in CI on Ubuntu (x64 and arm64), on a virtual screen.
#
#   installer/linux/smoke-test.sh <folder with the .deb and .tar.gz> <x64|arm64> [screenshot.png]
#
# Needs sudo, Xvfb and xwininfo (x11-utils). SMOKE_SECONDS sets how long each
# start is given (default 20).
set -euo pipefail

dir=${1:?folder with the packages}
arch=${2:?x64 or arm64}
shot=${3:-}
seconds=${SMOKE_SECONDS:-20}
[ -n "$shot" ] && mkdir -p "$(dirname "$shot")"
case $arch in
	x64) debarch=amd64 ;;
	arm64) debarch=arm64 ;;
	*) echo "Unknown architecture: $arch" >&2; exit 1 ;;
esac

summary=${GITHUB_STEP_SUMMARY:-/dev/null}
ok() { echo "ok    $*"; echo "- ✅ $*" >> "$summary"; }
fail() { echo "FAIL  $*" >&2; echo "- ❌ $*" >> "$summary"; exit 1; }

deb=$(ls "$dir"/lockwren_*_"$debarch".deb 2>/dev/null | head -n 1)
tgz=$(ls "$dir"/lockwren-*-linux-"$arch".tar.gz 2>/dev/null | head -n 1)
[ -n "$deb" ] || fail "no .deb for $debarch in $dir"
[ -n "$tgz" ] || fail "no .tar.gz for $arch in $dir"

machine=$(uname -m)
. /etc/os-release
echo "### Linux $arch: $(basename "$deb"), $(basename "$tgz")" >> "$summary"
ok "Linux: $PRETTY_NAME, $machine processor (dpkg says $(dpkg --print-architecture))"
[ "$(dpkg --print-architecture)" = "$debarch" ] || fail "this computer isn't $debarch, so the .deb can't be tried here"

work=$(mktemp -d)
xvfb=
app=
cleanup() {
	[ -n "$app" ] && kill "$app" 2>/dev/null || true
	[ -n "$xvfb" ] && kill "$xvfb" 2>/dev/null || true
	rm -rf "$work"
}
trap cleanup EXIT

# A screen of its own, and a home of its own so nothing of the runner's is read
export DISPLAY=:97
Xvfb "$DISPLAY" -screen 0 1280x800x24 -nolisten tcp >/dev/null 2>&1 &
xvfb=$!
for _ in $(seq 1 50); do xwininfo -root >/dev/null 2>&1 && break; sleep 0.1; done
xwininfo -root >/dev/null 2>&1 || fail "the virtual screen didn't start"

# Starts a command, gives it time, and checks that it's still running with a
# window called Lockwren
start() {
	local what=$1; shift
	local home="$work/home-$what"
	mkdir -p "$home"
	HOME="$home" XDG_CONFIG_HOME="$home/.config" "$@" >"$work/$what.log" 2>&1 &
	app=$!
	sleep "$seconds"
	if ! kill -0 "$app" 2>/dev/null; then
		cat "$work/$what.log" >&2
		app=
		fail "$what: Lockwren stopped within ${seconds}s"
	fi
	if ! xwininfo -root -tree | grep -q '"Lockwren"'; then
		cat "$work/$what.log" >&2
		fail "$what: no Lockwren window after ${seconds}s"
	fi
	if [ -n "$shot" ] && command -v import >/dev/null 2>&1; then
		import -window root "${shot%.png}-$what.png" || true
	fi
	kill "$app"; wait "$app" 2>/dev/null || true
	app=
	ok "$what: started, showed its window and was still running after ${seconds}s"
}

# ---- .deb, as the guide says: sudo apt install ./lockwren_..._<arch>.deb ----
[ "$(dpkg-deb -f "$deb" Architecture)" = "$debarch" ] || fail ".deb says it's for $(dpkg-deb -f "$deb" Architecture)"
cp "$deb" "$work/"
(cd "$work" && sudo apt-get install -y -q "./$(basename "$deb")" >/dev/null) || fail "apt couldn't install $(basename "$deb")"
[ "$(command -v lockwren)" = /usr/bin/lockwren ] || fail "lockwren isn't on the PATH after installing"
[ -x /opt/lockwren/Lockwren ] && [ -x /opt/lockwren/lockwren-proxy ] || fail "the program or the browser proxy is missing from /opt/lockwren"
[ -f /usr/share/applications/lockwren.desktop ] || fail "no entry in the app menu"
ls /usr/share/icons/hicolor/*/apps/lockwren.png >/dev/null 2>&1 || fail "no icon for the app menu"
if command -v desktop-file-validate >/dev/null 2>&1; then
	desktop-file-validate /usr/share/applications/lockwren.desktop || fail "the app menu entry isn't valid"
fi
ok ".deb installs with apt: lockwren on the PATH, the program and browser proxy in /opt/lockwren, an app menu entry and icon"
start deb lockwren

sudo apt-get remove -y -q lockwren >/dev/null || fail "apt couldn't remove it"
[ ! -e /opt/lockwren ] && ! command -v lockwren >/dev/null 2>&1 || fail "something was left after apt remove"
ok "sudo apt remove lockwren takes it away"

# ---- .tar.gz, as the guide says: unpack anywhere, run ./Lockwren ----
tar -xzf "$tgz" -C "$work"
folder="$work/$(basename "$tgz" .tar.gz)"
[ -x "$folder/Lockwren" ] && [ -x "$folder/lockwren-proxy" ] || fail "the .tar.gz has no Lockwren or lockwren-proxy to run"
[ -f "$folder/lockwren.desktop" ] && [ -f "$folder/lockwren.png" ] || fail "the .tar.gz has no app menu entry or icon to copy"
ok ".tar.gz unpacks to $(basename "$folder")/ with Lockwren, the browser proxy, lockwren.desktop and lockwren.png"
start tar.gz "$folder/Lockwren"
