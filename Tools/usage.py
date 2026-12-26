#!/usr/bin/env python3
"""Shows how many copies of Snapario are in use, from the totals functions/count.js keeps, and
how often it was downloaded. GitHub gives download totals without days, so each run saves today's.

    Tools/usage.py            the counts on snapario.com, through your wrangler login
    Tools/usage.py --local    those of a local `wrangler pages dev`

A week starts on Monday and all days are in UTC. A copy counts once per day, week and month, so
the current day, week and month still grow. Downloads include our own release checks, and one
person can download several versions.
"""

import json
import os
import re
import subprocess
import sys
from pathlib import Path

ACCOUNT = "6b3aae456181251be7f00aa8b976cc41"
REPO = "repos/ugzv/snapario"
WEEK = "date(day, '-6 days', 'weekday 1')"
# The latest whole day, or today when counting began today.
LAST_DAY = "(SELECT coalesce(max(CASE WHEN day < date('now') THEN day END), max(day)) FROM counts)"


def share(column):
    return f"SELECT {column}, sum(copies) AS copies FROM counts WHERE day = {LAST_DAY} GROUP BY 1 ORDER BY 2 DESC LIMIT 15"


# Each kind of file a release holds.
FILES = {
    "mac": r"Snapario\.dmg",
    "mac_updates": r"Snapario-update\.dmg",
    "windows": r"Snapario-win-.*-Setup\.exe",
    "windows_portable": r"Snapario-win-.*-Portable\.zip",
    "windows_updates": r"Snapario-.*\.nupkg",
}


def gained(column):
    """The total, and what came since the day before it that was saved."""
    more = f"{column} - lag({column}) OVER (ORDER BY day)"
    return f"{column} || iif({more} IS NULL, '', printf(' (%+d)', {more})) AS {column}"


TABLES = {
    "Downloads so far, and since the line below": f"SELECT day, {', '.join(map(gained, [*FILES, 'stars']))} FROM downloads ORDER BY day DESC LIMIT 14",
    "Copies per day": "SELECT day, sum(copies) AS copies, sum(copies * (platform = 'mac')) AS mac, sum(copies * (platform = 'windows')) AS windows, "
    "sum(copies * (age = 'new')) AS new FROM counts GROUP BY day ORDER BY day DESC LIMIT 14",
    "Copies per week": f"SELECT {WEEK} AS week_from, sum(week) AS copies, sum(copies * (age = 'new')) AS new FROM counts GROUP BY 1 ORDER BY 1 DESC LIMIT 12",
    "Copies per month, by how long they had been in use": "SELECT substr(day, 1, 7) AS month, sum(month) AS copies, "
    "sum(month * (age = 'new')) AS new, sum(month * (age IN ('week', 'month'))) AS under_a_month, "
    "sum(month * (age = 'quarter')) AS under_three, sum(month * (age = 'older')) AS older FROM counts GROUP BY 1 ORDER BY 1 DESC LIMIT 12",
    "Versions, latest whole day": share("platform || ' ' || version AS version"),
    "Systems, latest whole day": share("platform || ' ' || system || ' ' || chip AS system"),
    "Countries, latest whole day": share("country"),
}


def github(path):
    answer = subprocess.run(["gh", "api", "--paginate", "--slurp", path], capture_output=True, text=True)
    if answer.returncode:
        raise OSError(answer.stderr.strip())
    return json.loads(answer.stdout)


def save_downloads():
    """The statement that saves today's totals. Later runs of the day replace them."""
    files = [file for page in github(f"{REPO}/releases?per_page=100") for release in page for file in release["assets"]]
    totals = {kind: sum(file["download_count"] for file in files if re.fullmatch(form, file["name"])) for kind, form in FILES.items()}
    totals["stars"] = github(REPO)[0]["stargazers_count"]
    return f"INSERT OR REPLACE INTO downloads (day, {', '.join(totals)}) VALUES (date('now'), {', '.join(map(str, totals.values()))})"


def main(where):
    try:
        save = [save_downloads()]
    except OSError as error:
        save = []
        print(f"Today's downloads are not saved, GitHub did not answer: {error}", file=sys.stderr)
    # One call for all of them: each start of wrangler takes seconds.
    answer = subprocess.run(
        ["npx", "wrangler", "d1", "execute", "snapario-counts", where, "--json", "--command", ";".join([*save, *TABLES.values()])],
        cwd=Path(__file__).resolve().parent.parent, capture_output=True, text=True,
        env={**os.environ, "CLOUDFLARE_ACCOUNT_ID": ACCOUNT})
    if answer.returncode:
        sys.exit(answer.stdout + answer.stderr)
    for title, result in zip(TABLES, json.loads(answer.stdout)[len(save):]):
        rows = result["results"]
        print(f"\n{title}")
        if not rows:
            print("  none yet")
            continue
        lines = [list(rows[0])] + [[str(value) for value in row.values()] for row in rows]
        widths = [max(len(line[i]) for line in lines) for i in range(len(lines[0]))]
        for line in lines:
            print("  " + "  ".join(cell.replace("_", " ").ljust(width) for cell, width in zip(line, widths)).rstrip())


if __name__ == "__main__":
    if sys.argv[1:] not in ([], ["--local"]):
        sys.exit(__doc__)
    main("--local" if sys.argv[1:] else "--remote")
