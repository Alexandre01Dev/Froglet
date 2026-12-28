#!/usr/bin/env python3
"""Check or refresh the current LilyFrame package licences and contributor agreements.

    python3 -I Packages/lilyframe/tools/licences.py ../LilyFrame --check
    python3 -I Packages/lilyframe/tools/licences.py ../LilyFrame --write
"""
import argparse
from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
PACKAGES = ("all", "compiler", "cronet", "host", "jsbridge", "ui", "webview")
SPDX = "AGPL-3.0-only"
CLA_VERSION = "2.1"
FILES = (SPDX + ".txt", "Community.md", "Enterprise.md", "EXCLUSIONS.md")
# Keep these package-specific notices when refreshing the common terms.
NOTICES = {
    "jsbridge": "The library this package loads (lilyframe_jsbridge) is built with quickjs-ng",
    "webview": "native/win-x64/WebView2Loader.dll: Microsoft's redistributable WebView2 loader",
}


def contents(source):
    files = {ROOT / path: (source / path).read_bytes() for path in
             ("LICENSE", "CLA.md", "LICENSES/Corporate-CLA.md")}
    for rel in ("CLA.md", "LICENSES/Corporate-CLA.md"):
        heading = files[ROOT / rel].decode("utf-8").partition("\n")[0].strip()
        if not heading.endswith(f"version {CLA_VERSION}"):
            sys.exit(f"Review the contributor agreement version in {source / rel} before updating.")
    terms = files[ROOT / "LICENSE"].decode("utf-8").replace("\r\n", "\n")
    if SPDX not in terms:
        sys.exit(f"Expected {SPDX} in {source / 'LICENSE'}. Review the licence change first.")
    texts = {name: (source / "LICENSES" / name).read_bytes() for name in FILES}
    if not all(texts.values()):
        sys.exit("A LilyFrame licence file is empty.")
    files.update({ROOT / "LICENSES" / name: body for name, body in texts.items()})
    for name in PACKAGES:
        folder = ROOT / name
        manifest = (folder / "project.pad").read_text(encoding="utf-8")
        if re.findall(r'^\s*license\s*=\s*"([^"]+)"', manifest, re.M) != [SPDX]:
            sys.exit(f"{name}/project.pad must declare {SPDX} as the open-source option.")
        licence = folder / "LICENSE"
        text = (f"lilyframe.{name}\n\n"
                "These terms cover LilyFrame's own files in this package. Third-party\n"
                "components retain their own licences. See LICENSES/EXCLUSIONS.md.\n\n"
                + terms)
        if name in NOTICES:
            previous = licence.read_text(encoding="utf-8")
            _, marker, body = previous.partition(NOTICES[name])
            if not marker or not body.strip():
                sys.exit(f"Missing third-party notice in {licence}. Restore it before proceeding.")
            text = text.rstrip() + "\n\n" + "-" * 80 + "\n\n" + marker + body
        files[licence] = text.encode("utf-8")
        for filename, body in texts.items():
            files[folder / "LICENSES" / filename] = body
    return files


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("lilyframe", type=Path, help="LilyFrame source tree")
    modes = parser.add_mutually_exclusive_group(required=True)
    modes.add_argument("--check", action="store_true", help="report differences without writing")
    modes.add_argument("--write", action="store_true", help="refresh shared terms, contributor agreements and package licences")
    args = parser.parse_args()
    changed = []
    for path, data in contents(args.lilyframe).items():
        if path.is_symlink() or path.parent.is_symlink() or path.parent.parent.is_symlink():
            sys.exit(f"Review linked path {path} before updating.")
        if path.is_file() and path.read_bytes().replace(b"\r\n", b"\n") == data.replace(b"\r\n", b"\n"):
            continue
        changed.append(str(path.relative_to(ROOT)))
        if args.write:
            path.parent.mkdir(exist_ok=True)
            path.write_bytes(data)
    if changed and args.check:
        sys.exit("Outdated LilyFrame licences:\n" + "\n".join(changed))
    print(f"{len(PACKAGES)} LilyFrame packages and CLA {CLA_VERSION} checked, {len(changed)} files updated.")


if __name__ == "__main__":
    main()
