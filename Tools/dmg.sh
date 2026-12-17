#!/bin/zsh
# Packs an app as a disk image whose window shows it beside Applications, over the picture
# Tools/RenderIcon.swift draws, so the one thing to do is drag it across.
#
#   Tools/dmg.sh <path to Snapario.app> <path of the .dmg to write>
#
# Finder lays the window out, so the first run asks to let the terminal control Finder.
set -euo pipefail
APP=${1:A}
DMG=${2:A}
ROOT=${0:A:h:h}
NAME=Snapario
WORK=$(mktemp -d)
# Finder only shows disks under /Volumes.
MOUNT=/Volumes/$NAME
# Finder finds the disk by its name, so a mounted copy of a release would be the one laid out.
[[ ! -e $MOUNT ]] || { echo "Eject the disk image named $NAME first." >&2; exit 1 }
trap 'hdiutil detach -quiet $MOUNT 2>/dev/null || true; rm -rf $WORK' EXIT

mkdir -p $WORK/disk/.background
ditto $APP $WORK/disk/$NAME.app
ln -s /Applications $WORK/disk/Applications
# One file with both sizes: Finder picks the sharp one on a Retina display.
tiffutil -cathidpicheck $ROOT/Tools/Installer/dmg-background.png $ROOT/Tools/Installer/dmg-background@2x.png \
    -out $WORK/disk/.background/background.tiff >/dev/null 2>&1
hdiutil create -quiet -volname $NAME -srcfolder $WORK/disk -fs HFS+ -format UDRW $WORK/rw.dmg
hdiutil attach -quiet -readwrite -noverify -noautoopen $WORK/rw.dmg

# The window is 660 × 400 points under its title bar. Newer macOS draws the icons a little
# lower than placed, so the picture's arrow sits between the two heights.
osascript <<EOF
tell application "Finder"
    tell disk "$NAME"
        open
        set current view of container window to icon view
        set toolbar visible of container window to false
        set statusbar visible of container window to false
        set pathbar visible of container window to false
        set bounds of container window to {200, 120, 860, 548}
        set options to the icon view options of container window
        set arrangement of options to not arranged
        set icon size of options to 128
        set text size of options to 13
        set background picture of options to file ".background:background.tiff"
        set position of item "$NAME.app" of container window to {170, 190}
        set position of item "Applications" of container window to {490, 190}
        -- Finder saves the layout when the window closes, and keeps its size only once reopened.
        close
        open
        update without registering applications
        delay 2
        close
    end tell
end tell
EOF
sleep 2
rm -rf $MOUNT/.fseventsd
# Out of sight on a Mac that shows hidden files.
chflags hidden $MOUNT/.background $MOUNT/.DS_Store
sync
hdiutil detach -quiet $MOUNT
rm -f $DMG
hdiutil convert -quiet $WORK/rw.dmg -format UDZO -imagekey zlib-level=9 -o $DMG
