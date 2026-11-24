#!/usr/bin/env python3
"""Verify the resolved graph and package hashes against exactly one feed."""
import base64
import hashlib
import json
import os
import pathlib
import sys

sys.dont_write_bytecode = True
from package_validation import package_path, validate_version

if len(sys.argv) != 6:
    raise SystemExit("Usage: check-assets.py ASSETS FEED VERSION SCRATCH sdk|plain")
assets_path, feed, version, scratch, mode = sys.argv[1:]
try:
    version = validate_version(version)
except ValueError as error:
    raise SystemExit(str(error)) from error
assets = json.loads(pathlib.Path(assets_path).read_text())
restore = assets["project"]["restore"]
real = os.path.realpath


def require(condition, message):
    if not condition:
        raise SystemExit(message)


require({real(s) for s in restore.get("sources", {})} == {real(feed)}, f"Wrong sources: {restore}")
require({real(s) for s in restore.get("fallbackFolders", [])} == {real(f"{scratch}/fallback")},
        f"Wrong fallback folders: {restore}")
require(real(restore["packagesPath"]) == real(f"{scratch}/packages"), f"Wrong packages cache: {restore}")
require(restore["restoreAuditProperties"]["enableAudit"] == "true", f"Audit not enabled: {restore}")
names = ["Froglet", "Froglet.InterfaceModel"]
if mode == "sdk":
    names.append("Froglet.Sdk")
else:
    require(mode == "plain", f"Unknown mode: {mode}")
expected = {f"{name}/{version}" for name in names}
require(set(assets["libraries"]) == expected, f"Unexpected libraries: {assets['libraries']}")
for name in names:
    item = assets["libraries"][f"{name}/{version}"]
    archive = package_path(feed, name, version)
    expected_hash = base64.b64encode(hashlib.sha512(archive.read_bytes()).digest()).decode()
    require(item["type"] == "package" and item["sha512"] == expected_hash,
            f"Resolved package does not match the requested feed: {name}: {item}")
print(f"Effective restore sources and {mode} package hashes match the requested feed.")
