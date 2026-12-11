#!/bin/zsh
# Builds the debug app and clicks through it on a made-up shelf. It uses the screen and the
# keyboard for about half a minute, so leave both alone while it runs.
set -e
cd "${0:A:h}/.."
xcodebuild -project Snapario.xcodeproj -scheme Snapario -derivedDataPath .build/xcode build -quiet 2>/dev/null
SNAPARIO_CHECK=1 .build/xcode/Build/Products/Debug/Snapario.app/Contents/MacOS/Snapario 2>/dev/null
