#!/usr/bin/env bash
# Makes DevOpsDeck.app on a Mac, from this source.
#
#   tools/macos/make-app.sh              for the processor of this Mac
#   tools/macos/make-app.sh osx-x64      for an Intel Mac
#   tools/macos/make-app.sh osx-arm64    for Apple silicon
#
# Needs the .NET 11 SDK (global.json) and the Xcode command line tools. The app is made in artifacts/macos/<architecture>/,
# which git ignores; that folder is the only thing this script deletes. It signs the app ad hoc (no certificate), so that it
# runs on the Mac that built it. It is not notarised: it is not made to be handed to others.
set -euo pipefail

fail() {
    echo "make-app: $*" >&2
    exit 1
}
trap 'echo "make-app: stopped by the error above (line $LINENO)." >&2' ERR

[ "$#" -le 1 ] || fail "one argument at most: osx-arm64 or osx-x64."
[ "$(uname -s)" = "Darwin" ] || fail "this script runs on a Mac only: Native AOT cannot build a Mac app on another system."

rid="${1:-}"
if [ -z "$rid" ]; then
    # Asked this way, a terminal that runs under Rosetta still says Apple silicon.
    if [ "$(sysctl -n hw.optional.arm64 2>/dev/null || true)" = "1" ]; then rid=osx-arm64; else rid=osx-x64; fi
fi
case "$rid" in
    osx-arm64 | osx-x64) ;;
    *) fail "unknown architecture '$rid': use osx-arm64 or osx-x64." ;;
esac

here="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
root="$(cd -- "$here/../.." && pwd -P)"
[ -f "$root/DevOpsDeck.slnx" ] || fail "DevOpsDeck.slnx is not in '$root': run the script where it is in the source."

command -v dotnet >/dev/null 2>&1 ||
    fail "the .NET SDK is missing. Install the .NET 11 SDK from https://dotnet.microsoft.com/download and open a new terminal."
xcode-select -p >/dev/null 2>&1 ||
    fail "the Xcode command line tools are missing. Install them with: xcode-select --install"

# global.json, which names the SDK, is read from the current folder.
cd "$root"
dotnet --version >/dev/null 2>&1 ||
    fail "no installed .NET SDK fits global.json. Install the .NET 11 SDK from https://dotnet.microsoft.com/download ('dotnet --list-sdks' shows what you have)."

project="$root/src/DevOpsDeck.App/DevOpsDeck.App.csproj"
version="$(dotnet msbuild "$project" -getProperty:Version)"
version="${version%%-*}" # the bundle takes numbers only: 1.0.0-rc.1 is 1.0.0
[[ "$version" =~ ^[0-9]+(\.[0-9]+){0,2}$ ]] || fail "the project's version '$version' is not of the form 1.2.3."

out="$root/artifacts/macos/$rid"
app="$out/DevOpsDeck.app"
rm -rf "$out"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"

echo "make-app: publishing DevOpsDeck $version for $rid (a few minutes the first time)"
dotnet publish "$project" -c Release -r "$rid" -o "$out/publish"
[ -f "$out/publish/DevOpsDeck" ] || fail "the publish made no DevOpsDeck program in '$out/publish'."

# The program and its native libraries; no debug symbols.
find "$out/publish" -maxdepth 1 -type f ! -name '*.pdb' ! -name '*.dbg' -exec cp {} "$app/Contents/MacOS/" \;
chmod +x "$app/Contents/MacOS/DevOpsDeck"
sed "s/@VERSION@/$version/g" "$here/Info.plist" >"$app/Contents/Info.plist"
cp "$root/src/DevOpsDeck.App/Assets/AppIcon.icns" "$app/Contents/Resources/AppIcon.icns"
cp "$root/LICENSE" "$root/THIRD-PARTY-NOTICES.md" "$app/Contents/Resources/"
plutil -lint "$app/Contents/Info.plist"

echo "make-app: signing ad hoc"
# The libraries first, then the app around them: a signature covers what is already signed inside.
find "$app/Contents/MacOS" -type f -name '*.dylib' -exec codesign --force --sign - {} \;
codesign --force --sign - "$app"
codesign --verify --deep --strict "$app"

echo "make-app: made $app"
echo "Open it with:  open \"$app\""
