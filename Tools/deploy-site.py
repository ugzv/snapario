#!/usr/bin/env python3
"""Deploys site/ to Cloudflare Pages, with every local file addressed by its own content.

snapario.com lets browsers keep styles, scripts and pictures for hours, while the pages are
always asked for afresh, so a new page could be drawn with old styles. Here each address gets
a hash of its file (`/site.css?v=1a2b3c4d`): a changed file has a new address, which the new
page points at, and an unchanged one stays cached. site/ itself is left as written.

    Tools/deploy-site.py              deploy what is committed, and check that it is live
    Tools/deploy-site.py <folder>     only write the copy that would be deployed, to look at
"""

import hashlib
import re
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.request
from functools import cache
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SITE = ROOT / "site"
LIVE = "https://snapario.com/"
# A quoted address of a file of the site's own: "/site.css", url("/assets/x.png"), "./shelf.js".
REFERENCE = re.compile(r"""(["'])(\.?/[\w./-]+\.(?:css|js|svg|png|jpg|webp|woff2|mp4))\1""")


def version(path):
    return hashlib.sha256(built(path)).hexdigest()[:8]


@cache
def built(path):
    """The file as it is served: its own addresses stamped first, so its hash covers theirs."""
    if path.suffix not in {".html", ".css", ".js", ".svg"}:
        return path.read_bytes()

    def stamp(found):
        quote, address = found.groups()
        target = SITE / address[1:] if address.startswith("/") else path.parent / address
        if not target.is_file():
            sys.exit(f"{path.relative_to(ROOT)} points at {address}, which is not there.")
        return f"{quote}{address}?v={version(target)}{quote}"

    return REFERENCE.sub(stamp, path.read_text()).encode()


def write(folder):
    shutil.copytree(SITE, folder, dirs_exist_ok=True)
    for path in SITE.rglob("*"):
        if path.is_file():
            (folder / path.relative_to(SITE)).write_bytes(built(path))


def deploy():
    changed = subprocess.run(["git", "status", "--porcelain", "--", "site", "functions"], cwd=ROOT, capture_output=True, text=True, check=True)
    if changed.stdout:
        sys.exit("Commit or remove local changes to site/ and functions/ first:\n" + changed.stdout)
    with tempfile.TemporaryDirectory() as scratch:
        write(Path(scratch))
        # From the root, so that functions/ goes with it.
        subprocess.run(["npx", "wrangler", "pages", "deploy", scratch, "--project-name", "snapario", "--branch", "main"], cwd=ROOT, check=True)

    expected = f"/site.css?v={version(SITE / 'site.css')}"
    request = urllib.request.Request(LIVE, headers={"User-Agent": "deploy-check"})
    for _ in range(15):
        with urllib.request.urlopen(request, timeout=20) as response:
            if expected in response.read().decode():
                print(f"Live: {LIVE} points at {expected}")
                return
        time.sleep(2)
    sys.exit(f"Deployed, but {LIVE} does not point at {expected} yet.")


if len(sys.argv) > 1:
    write(Path(sys.argv[1]))
else:
    deploy()
