#!/bin/zsh
# Builds what is committed, in Release, and puts it in /Applications in place of the copy there.
# Edits that are not committed are left out, so it can be run while the tree is being worked in.
# Snapario is started again only if it was running, and its `mcp` processes are left alone.
set -euo pipefail
ROOT=${0:A:h:h}
APP=/Applications/Snapario.app
TREE=$ROOT/.build/install/tree

rm -rf $TREE
mkdir -p $TREE
git -C $ROOT archive HEAD | tar -x -C $TREE
# Your team, which is not in the repository. Without it macOS forgets the app's permissions.
[[ -f $ROOT/Config/Local.xcconfig ]] && cp $ROOT/Config/Local.xcconfig $TREE/Config/
LOG=$(cd $TREE && xcodebuild -project Snapario.xcodeproj -scheme Snapario -configuration Release \
    -derivedDataPath $ROOT/.build/install/build CURRENT_PROJECT_VERSION=$(git -C $ROOT rev-list --count HEAD) build -quiet 2>&1) \
    || { echo "$LOG" | grep -E '^/.*(error|warning):' | sort -u; exit 1 }
BUILT=$ROOT/.build/install/build/Build/Products/Release/Snapario.app

# The app itself, not the `Snapario mcp` processes that agents run.
running() { pgrep -fx "$APP/Contents/MacOS/Snapario" }
WAS=$(running || true)
if [[ -n "$WAS" ]]; then
    # By process: a debug build has the same ID, and would be asked to quit in its place.
    osascript -l JavaScript -e "ObjC.import('AppKit'); \$.NSRunningApplication.runningApplicationWithProcessIdentifier($WAS).terminate" >/dev/null
    for _ in {1..50}; do running >/dev/null || break; sleep 0.2; done
    running >/dev/null && { echo "Snapario did not quit. It may be saving a recording." >&2; exit 1 }
fi
# Copied in full before the old one goes, so a full disk never leaves you without the app.
rm -rf $APP.new
ditto $BUILT $APP.new
rm -rf $APP
mv $APP.new $APP
cmp $BUILT/Contents/MacOS/Snapario $APP/Contents/MacOS/Snapario
codesign --verify --strict --deep $APP
if [[ -n "$WAS" ]]; then
    open $APP
    for _ in {1..50}; do running >/dev/null && break; sleep 0.2; done
    running >/dev/null || { echo "Snapario did not start again." >&2; exit 1 }
fi
echo "Installed $(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' $APP/Contents/Info.plist) from $(git -C $ROOT rev-parse --short HEAD)${WAS:+, running as $(running)}"
