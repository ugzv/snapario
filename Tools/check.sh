#!/bin/zsh
# Builds the debug app and checks it on a made-up shelf with a clipboard of its own.
#
#   Tools/check.sh                  all that needs no screen: picks, boards, editor, exports
#   Tools/check.sh look [folder]    draws every window and export to pictures, out of sight
#   Tools/check.sh scroll           follows web pages while they scroll, under the desktop picture
#   Tools/check.sh clicks           clicks through the app. This takes the screen and the
#                                   keyboard for half a minute, so leave both alone.
#
# `isolation` and `video` click through only that part. SNAPARIO_LOOK_ONLY=editor,shelf draws
# only the pictures whose names start with one of these. SNAPARIO_LOOK_PICTURES=<folder> draws
# each picture in that folder on the backgrounds Snapario makes, and nothing else.
set -e
MODE=${1:-store}
ROOT=${0:A:h:h}
[[ "$MODE" == look ]] && export SNAPARIO_LOOK=${${2:-$ROOT/.build/look}:a}
cd $ROOT
# Following a page at 60 frames a second takes an optimised build. So does the editor: without it
# its picture takes seconds, and is photographed before it is there.
BUILD=.build/xcode; SPEED=()
[[ "$MODE" == scroll || "$MODE" == look ]] && { BUILD=.build/fast; SPEED=(SWIFT_OPTIMIZATION_LEVEL=-O) }
LOG=$(xcodebuild -project Snapario.xcodeproj -scheme Snapario -derivedDataPath $BUILD $SPEED build -quiet 2>&1) \
    || { echo "$LOG" | grep -E '^/.*(error|warning):' | sort -u; exit 1 }
# Only the checks that click may take the keyboard.
GUARD=($ROOT/Tools/keep-keyboard.sh); [[ "$MODE" == (clicks|isolation|video) ]] && GUARD=()
SNAPARIO_CHECK=$MODE $GUARD $BUILD/Build/Products/Debug/Snapario.app/Contents/MacOS/Snapario 2>/dev/null
[[ "$MODE" != look ]] || echo "Pictures in $SNAPARIO_LOOK"
