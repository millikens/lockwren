#!/usr/bin/env bash
# Checks a Lockwren disk image on a Mac: opens it, checks the app inside, then
# starts the app with a made-up home folder and checks that it shows a window
# and stays running. Nothing of the user's is read or changed.
#
#   installer/macos/smoke-test.sh <disk image> <x64|arm64> [screenshot.png]
#
# The app runs natively when the Mac's processor matches it. An x64 app on an
# Apple silicon Mac runs through Rosetta, and an arm64 app can't start on an
# Intel Mac at all; the output says which of these was checked.
#
# This doesn't show that Gatekeeper accepts a downloaded copy: the app is
# signed ad hoc, not by an Apple Developer ID, and isn't notarized. See
# installer/macos/TESTING.md for what still needs a person and a real Mac.
set -euo pipefail

dmg=${1:?disk image}
arch=${2:?x64 or arm64}
shot=${3:-}
wait_seconds=${SMOKE_SECONDS:-25}

case $arch in
	x64) want=x86_64 ;;
	arm64) want=arm64 ;;
	*) echo "Unknown architecture: $arch" >&2; exit 2 ;;
esac

summary=${GITHUB_STEP_SUMMARY:-/dev/null}
fail() { echo "::error::$*"; echo "- **Failed:** $*" >> "$summary"; exit 1; }
ok() { echo "ok    $*"; echo "- $*" >> "$summary"; }

mnt=$(mktemp -d)
home=$(mktemp -d)
pid=
cleanup() {
	if [[ -n $pid ]] && kill -0 "$pid" 2>/dev/null; then
		kill "$pid" 2>/dev/null || true
		for _ in 1 2 3 4 5 6 7 8 9 10; do kill -0 "$pid" 2>/dev/null || break; sleep 1; done
		kill -9 "$pid" 2>/dev/null || true
	fi
	hdiutil detach "$mnt" -force -quiet 2>/dev/null || true
	rmdir "$mnt" 2>/dev/null || true
	rm -rf "$home"
}
trap cleanup EXIT

machine=$(uname -m)
echo "### macOS $arch: $(basename "$dmg")" >> "$summary"
ok "Mac: $(sw_vers -productVersion), $machine processor"

# The disk image and what's in it
hdiutil verify -quiet "$dmg" || fail "The disk image doesn't verify"
hdiutil attach "$dmg" -nobrowse -readonly -noautoopen -mountpoint "$mnt" -quiet || fail "The disk image doesn't open"
app="$mnt/Lockwren.app"
exe="$app/Contents/MacOS/Lockwren"
[[ -d $app ]] || fail "No Lockwren.app in the disk image"
[[ -L $mnt/Applications ]] || fail "No shortcut to Applications in the disk image"
[[ -x $exe ]] || fail "Lockwren.app has no program to run"
[[ -x $app/Contents/MacOS/lockwren-proxy ]] || fail "The browser proxy is missing"
plutil -lint -s "$app/Contents/Info.plist" || fail "Info.plist isn't valid"
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Contents/Info.plist")
archs=$(lipo -archs "$exe")
[[ $archs == "$want" ]] || fail "The app is built for $archs, not $want"
proxy_archs=$(lipo -archs "$app/Contents/MacOS/lockwren-proxy")
[[ $proxy_archs == "$want" ]] || fail "The browser proxy is built for $proxy_archs, not $want"
codesign --verify --deep --strict "$app" 2>/dev/null || fail "The app's signature doesn't verify"
ok "Disk image opens; Lockwren.app $version for $want, signed ad hoc, with the browser proxy and the Applications shortcut"

# Can this Mac run it?
if [[ $machine == "$want" ]]; then
	how="natively"
elif [[ $want == x86_64 && $machine == arm64 ]] && arch -x86_64 /usr/bin/true 2>/dev/null; then
	how="through Rosetta (not a native Intel check)"
else
	ok "Not started: a $want app can't run on this $machine Mac (only the disk image was checked)"
	exit 0
fi

# Start it, with a home folder of its own so no real settings are touched
HOME=$home TMPDIR=$home/ CFFIXED_USER_HOME=$home "$exe" > "$home/out.txt" 2>&1 &
pid=$!
windows=0
for (( i = 0; i < wait_seconds; i++ )); do
	sleep 1
	if ! kill -0 "$pid" 2>/dev/null; then
		set +e; wait "$pid"; code=$?; set -e
		pid=
		cat "$home/out.txt" || true
		fail "Lockwren exited after ${i}s with code $code"
	fi
done

# Its windows, as the window server lists them (needs no permission)
cat > "$mnt.swift" <<'SWIFT'
import CoreGraphics
let pid = Int(CommandLine.arguments[1])!
let list = CGWindowListCopyWindowInfo([.optionAll, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
print(list.filter { ($0[kCGWindowOwnerPID as String] as? Int) == pid && ($0[kCGWindowLayer as String] as? Int) == 0 }.count)
SWIFT
windows=$(swift "$mnt.swift" "$pid" 2>/dev/null) || windows="?"
rm -f "$mnt.swift"
[[ $windows =~ ^[0-9]+$ ]] || windows="?"
if [[ -n $shot ]]; then
	mkdir -p "$(dirname "$shot")"
	screencapture -x "$shot" 2>/dev/null || echo "No screenshot (this Mac didn't allow one)"
fi
case $windows in
	"?") ok "Started $how and still running after ${wait_seconds}s (its windows couldn't be counted here)" ;;
	0) cat "$home/out.txt" || true; fail "Lockwren started $how but showed no window in ${wait_seconds}s" ;;
	*) ok "Started $how, showed its window and was still running after ${wait_seconds}s" ;;
esac
