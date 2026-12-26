#!/bin/zsh
# Releases Snapario for Mac and Windows from a clean, pushed main.
#
#   Tools/ship.sh                 tag HEAD and build, sign and check both platforms into a draft
#   Tools/ship.sh publish [tag]   publish the draft once its release notes are pushed
#
# GitHub Actions builds, signs and checks Windows (windows-release.yml) while this Mac builds,
# signs and notarises the Mac app (Tools/release.sh). Publishing puts the notes in both update
# feeds (Tools/notes.py), deploys the website with them, makes the release the latest, checks
# that both feeds offer it and has the previous Windows release update itself through the real
# feed (windows-live.yml).
set -euo pipefail
cd "${0:A:h}/.."
REPO=ugzv/snapario
export NOTARY_PROFILE=${NOTARY_PROFILE:-codecatch}

clean_and_pushed() {
    [[ -z "$(git status --porcelain)" ]] || { echo "Commit or remove local changes first." >&2; exit 1 }
    git fetch --quiet origin main
    [[ "$(git rev-parse HEAD)" == "$(git rev-parse FETCH_HEAD)" ]] || { echo "Push main first." >&2; exit 1 }
}
dispatch() { gh workflow run "$@" -R $REPO 2>&1 | awk -F/ '/actions\/runs\//{print $NF}' }
# Asks again after a lost connection, which says nothing about the run.
watch_run() {
    local state
    until state=$(gh run view "$2" -R $REPO --json status,conclusion --jq '.status + " " + .conclusion' 2>/dev/null) &&
        [[ "$state" == completed* ]]; do sleep 20; done
    [[ "$state" == "completed success" ]] || { echo "$1 failed: https://github.com/$REPO/actions/runs/$2" >&2; exit 1 }
}
# Reads the whole page first: grep -q leaves at the first match, and curl then fails for want of a reader.
shows() { local page; page=$(curl -fsSL "$1") && grep -q "$2" <<< "$page" }
check_assets() {
    local v=${1#v} want=(appcast.xml Snapario.dmg Snapario-update.dmg) a
    for a in x64 arm64; do
        want+=(releases.win-$a.json Snapario-win-$a-Setup.exe Snapario-win-$a-Portable.zip
               Snapario-$v-win-$a-full.nupkg Snapario-$v-win-$a-delta.nupkg)
    done
    local have=$(gh release view "$1" -R $REPO --json assets --jq '.assets[].name' | sort)
    [[ "$have" == "$(print -l $want | sort)" ]] || { echo "$1 has the wrong files:\n$have" >&2; exit 1 }
}

if [[ "${1:-}" == "" ]]; then
    clean_and_pushed
    tag="v0.1.$(git rev-list --count HEAD)"
    if gh release view "$tag" -R $REPO --json isDraft --jq .isDraft 2>/dev/null | grep -q false; then
        echo "$tag is already public." >&2; exit 1
    fi
    git push --quiet --force origin "HEAD:refs/tags/$tag"
    gh release view "$tag" -R $REPO >/dev/null 2>&1 ||
        gh release create "$tag" -R $REPO --verify-tag --draft --title "Snapario ${tag#v}" \
            --notes "[Release notes](https://snapario.com/release-notes#$tag)" >/dev/null
    windows=$(dispatch windows-release.yml -f tag="$tag")
    echo "Windows builds in https://github.com/$REPO/actions/runs/$windows"
    Tools/release.sh
    grep -q "/download/$tag/" .build/release/feed/appcast.xml || { echo "The Mac build is not $tag." >&2; exit 1 }
    gh release upload "$tag" -R $REPO .build/release/Snapario.dmg .build/release/feed/Snapario-update.dmg .build/release/feed/appcast.xml --clobber
    watch_run "Windows release" $windows
    check_assets $tag
    echo "Draft $tag is ready. Add <article id=\"$tag\"> to site/release-notes.html, push it, then run Tools/ship.sh publish"
    exit
fi

[[ "$1" == publish ]] || { echo "Usage: $0 [publish [tag]]" >&2; exit 1 }
tag=${2:-$(gh release list -R $REPO --json tagName,isDraft --jq '[.[] | select(.isDraft)][0].tagName')}
[[ -n "$tag" && "$(gh release view "$tag" -R $REPO --json isDraft --jq .isDraft)" == true ]] || { echo "No draft release to publish." >&2; exit 1 }
check_assets $tag
grep -q "<article id=\"$tag\"" site/release-notes.html || { echo "Add the release notes for $tag first." >&2; exit 1 }
clean_and_pushed
previous=$(gh release view -R $REPO --json tagName --jq .tagName)

# The feeds were made before the notes were written.
feeds=$(mktemp -d)
gh release download "$tag" -R $REPO -D $feeds -p appcast.xml -p 'releases.win-*.json'
Tools/notes.py "$tag" $feeds
gh release upload "$tag" -R $REPO $feeds/* --clobber

python3 Tools/deploy-site.py >/dev/null
for i in {1..24}; do
    shows https://snapario.com/release-notes "<article id=\"$tag\"" && break
    (( i < 24 )) || { echo "The website does not show the notes for $tag." >&2; exit 1 }
    sleep 5
done
gh release edit "$tag" -R $REPO --draft=false --latest >/dev/null
echo "Published https://github.com/$REPO/releases/tag/$tag"

latest=https://github.com/$REPO/releases/latest/download
shows $latest/appcast.xml "shortVersionString>${tag#v}<" && shows $latest/appcast.xml "/$tag/Snapario-update.dmg" || { echo "The Mac feed does not offer $tag." >&2; exit 1 }
for a in x64 arm64; do
    shows $latest/releases.win-$a.json "\"Version\": *\"${tag#v}\"" || { echo "The win-$a feed does not offer $tag." >&2; exit 1 }
done
live=$(dispatch windows-live.yml -f from="$previous")
watch_run "Updating Windows from $previous" $live
echo "$previous updated itself to $tag on Windows."
