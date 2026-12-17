#!/usr/bin/env python3
"""Signs Snapario's own Windows files with Azure Artifact Signing through Jsign.

vpk calls this from `vpk [win] pack --signTemplate "python3 windows/sign.py {{file}}"`, once
for every binary in the package. Only Snapario's files, the updater and Setup are signed;
Microsoft's and other third-party files keep their own signatures. Each signed file is noted in
SIGNED_LOG so the release can check that nothing was missed.

Needs JSIGN_JAR, JSIGN_ACCESS (an Azure access token), JSIGN_ENDPOINT (host of the signing
region) and JSIGN_PROFILE (account/certificate profile).
"""
import os
import subprocess
import sys
from pathlib import Path

OURS = {
    "snapario.exe", "snapario_executionstub.exe", "snapario.dll", "snapario.core.dll",
    "snapario-mcp.exe", "snapario-mcp.dll", "squirrel.exe",
}

files = [Path(arg.strip("\"'")) for arg in sys.argv[1:]]
if not files or not all(f.is_file() for f in files):
    sys.exit(f"Unexpected input to the signing step: {[f.name for f in files]}")
files = [f for f in files if f.name.lower() in OURS or f.name.lower().endswith("-setup.exe")]
if not files:
    sys.exit()

subprocess.run([
    "java", "-jar", os.environ["JSIGN_JAR"],
    "--storetype", "TRUSTEDSIGNING", "--keystore", os.environ["JSIGN_ENDPOINT"],
    "--alias", os.environ["JSIGN_PROFILE"], "--storepass", "env:JSIGN_ACCESS",
    "--alg", "SHA-256", "--tsmode", "RFC3161", "--tsaurl", "http://timestamp.acs.microsoft.com",
    "--name", "Snapario", *map(str, files),
], check=True)
with open(os.environ["SIGNED_LOG"], "a") as log:
    log.writelines(f.name + "\n" for f in files)
