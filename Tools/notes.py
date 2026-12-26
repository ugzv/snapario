#!/usr/bin/env python3
"""Puts a release's notes from site/release-notes.html into the lists installed copies read.

    Tools/notes.py <tag> <folder>   changes appcast.xml and releases.win-*.json in that folder

Sparkle shows the Mac's notes in its update window. After an update went in unseen, both apps
offer the notes on the shelf, but only when the release has some for their platform.
"""

import html
import json
import re
import sys
from html.parser import HTMLParser
from pathlib import Path

PAGE = Path(__file__).resolve().parent.parent / "site/release-notes.html"
VOID = {"br", "img", "hr"}
STYLE = "<style>:root{color-scheme:light dark}body{font:13px/1.5 -apple-system;margin:12px 16px}h2{font-size:15px;margin:0 0 8px}ul{padding-left:18px}li{margin:4px 0}a{color:#e0491f}</style>"


class Notes(HTMLParser):
    """The body of one release's entry, without what is for the other platform."""

    def __init__(self, tag, platform):
        super().__init__(convert_charrefs=True)
        self.tag, self.platform = tag, platform
        self.open, self.found, self.out = [], False, []

    def handle_starttag(self, name, attrs):
        attrs = dict(attrs)
        if not self.open and not (name == "article" and attrs.get("id") == self.tag):
            return
        self.found = True
        kept = not self.open or self.open[-1][1]
        # The page's pictures stay on the page: the lists hold words.
        kept = kept and name not in {"header", "figure"} and self.platform in attrs.get("data-platform", self.platform).split()
        if name not in VOID:
            self.open.append((name, kept))
        if kept and name not in {"article", "div"}:
            link = attrs.get("href")
            link = "https://snapario.com" + link if link and link.startswith("/") else link
            self.out.append(f'<{name} href="{html.escape(link)}">' if link else f"<{name}>")

    def handle_endtag(self, name):
        if not self.open or name in VOID:
            return
        opened, kept = self.open.pop()
        if opened != name:
            sys.exit(f"{PAGE.name}: <{opened}> in {self.tag} is closed by </{name}>.")
        if kept and name not in {"article", "div"}:
            self.out.append(f"</{name}>")

    def handle_data(self, data):
        if self.open and self.open[-1][1]:
            self.out.append(html.escape(data, quote=False))


def notes(tag, platform):
    page = Notes(tag, platform)
    page.feed(PAGE.read_text())
    if not page.found:
        sys.exit(f"{PAGE.name} has no notes for {tag}.")
    body = re.sub(r"\s+", " ", "".join(page.out)).strip()
    # A heading alone says nothing about this platform.
    return body if "<p>" in body or "<li>" in body else ""


def main(tag, folder):
    appcast = folder / "appcast.xml"
    feed = re.sub(r"\s*<description>.*?</description>", "", appcast.read_text(), flags=re.S)
    if mac := notes(tag, "mac"):
        title = f"<title>{tag[1:]}</title>"
        if feed.count(title) != 1:
            sys.exit(f"{appcast} does not offer {tag}.")
        feed = feed.replace(title, f"{title}\n            <description><![CDATA[{STYLE}{mac}]]></description>")
    appcast.write_text(feed)

    windows = html.unescape(re.sub(r"<[^>]+>", "", re.sub(r"</(h2|p|li)>", "\n", notes(tag, "windows"))))
    windows = "\n".join(line.strip() for line in windows.splitlines() if line.strip())
    for path in folder.glob("releases.win-*.json"):
        releases = json.loads(path.read_text(encoding="utf-8-sig"))
        for asset in releases["Assets"]:
            if asset["Version"] == tag[1:]:
                asset["NotesMarkdown"] = windows
        path.write_text(json.dumps(releases, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(sys.argv[1], Path(sys.argv[2]))
