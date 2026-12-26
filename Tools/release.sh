#!/bin/zsh
# Builds Snapario, signs it with a Developer ID, has Apple notarise it and packs it as
# .build/release/Snapario.dmg, with the appcast.xml that tells installed copies about it. With
# --publish it also uploads both as a GitHub release, and those copies then update themselves.
#
# Needs your team in Config/Local.xcconfig and a notarisation profile, made once with
#   xcrun notarytool store-credentials snapario --apple-id <you> --team-id <team>
# and named in NOTARY_PROFILE if it is called something else. The appcast is signed with the
# Sparkle key in the Keychain, whose public half is in Config/Info.plist. Without that key no
# installed copy takes an update, so never replace it.
set -euo pipefail
cd "${0:A:h}/.."

[[ -z "${1:-}" || "$1" == --publish ]] || { echo "Usage: $0 [--publish]" >&2; exit 1 }
# What is published must be what is committed, and pushed.
if [[ "${1:-}" == --publish ]]; then
    [[ -z "$(git status --porcelain -- . ':!site')" ]] || { echo "Commit or remove local changes first." >&2; exit 1 }
    git fetch --quiet origin main
    [[ "$(git rev-parse HEAD)" == "$(git rev-parse FETCH_HEAD)" ]] || { echo "Push main first." >&2; exit 1 }
fi

BUILD=$(git rev-list --count HEAD)
OUT=.build/release
rm -rf $OUT .build/release-build
mkdir -p $OUT/disk
swift test --package-path SnaparioCore --quiet
xcodebuild -project Snapario.xcodeproj -scheme Snapario -configuration Release -derivedDataPath .build/release-build \
    CURRENT_PROJECT_VERSION=$BUILD OTHER_CODE_SIGN_FLAGS=--timestamp CODE_SIGN_INJECT_BASE_ENTITLEMENTS=NO build -quiet

APP=$OUT/disk/Snapario.app
ditto .build/release-build/Build/Products/Release/Snapario.app $APP
# The linker notes where each object file was built. Take that out, and sign again.
xcrun strip -S $APP/Contents/MacOS/Snapario
sign() { codesign --force --options runtime --timestamp --sign "Developer ID Application" "$@" }
# Inside out: Apple wants every helper of Sparkle's signed by us, before the app seals them.
SPARKLE=$APP/Contents/Frameworks/Sparkle.framework
sign --preserve-metadata=entitlements $SPARKLE/Versions/B/XPCServices/*.xpc
sign $SPARKLE/Versions/B/Autoupdate $SPARKLE/Versions/B/Updater.app $SPARKLE
sign --entitlements Config/Snapario.entitlements $APP
codesign --verify --strict --deep $APP
# A public build must not say where it was built.
if grep -raqF "$HOME" $APP; then echo "The app holds paths from this Mac." >&2; exit 1; fi

DMG=$OUT/Snapario.dmg
Tools/dmg.sh $APP $DMG
codesign --force --timestamp --sign "Developer ID Application" $DMG
xcrun notarytool submit $DMG --keychain-profile "${NOTARY_PROFILE:-snapario}" --wait
# The ticket stapled to the disk image covers the app inside, so it opens offline too.
xcrun stapler staple $DMG
spctl --assess --type open --context context:primary-signature $DMG

VERSION=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" $APP/Contents/Info.plist)
TAG=v$VERSION
RELEASES=https://github.com/ugzv/snapario/releases
NOTES="https://snapario.com/release-notes?platform=mac#$TAG"
# Updates download the same image under a name of their own, so GitHub counts them apart from new people.
UPDATE=$OUT/feed/Snapario-update.dmg
mkdir $OUT/feed
ln $DMG $UPDATE
.build/release-build/SourcePackages/artifacts/sparkle/Sparkle/bin/generate_appcast $OUT/feed \
    --download-url-prefix $RELEASES/download/$TAG/ --full-release-notes-url "$NOTES" --link https://snapario.com
grep -q "sparkle:edSignature" $OUT/feed/appcast.xml || { echo "The appcast is not signed." >&2; exit 1 }
if [[ "${1:-}" == --publish ]]; then
    gh release create $TAG $DMG $UPDATE $OUT/feed/appcast.xml --target "$(git rev-parse HEAD)" --title "Snapario $VERSION" --notes "[Release notes]($NOTES)"
else
    echo "Made $DMG; --publish uploads it as $TAG"
fi
