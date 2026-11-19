#!/usr/bin/env python3
"""Shared, strict validation for package workflow entry points."""
import os
import pathlib
import re
import sys
import unicodedata

VERSION = re.compile(r"(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\."
                     r"(?:0|[1-9][0-9]*)-preview\.(?:0|[1-9][0-9]*)")
COMMIT = re.compile(r"(?:[0-9a-fA-F]{40}|[0-9a-fA-F]{64})")
PACKAGE_IDS = frozenset(("Froglet", "Froglet.InterfaceModel", "Froglet.Sdk"))


def validate_version(version):
    if VERSION.fullmatch(version) is None:
        raise ValueError(f"Invalid preview version: {version!r}")
    return version


def validate_commit(commit):
    if COMMIT.fullmatch(commit) is None:
        raise ValueError("Invalid expected commit: must be a full 40- or 64-digit hexadecimal SHA")
    return commit.lower()


def validate_msbuild_directory(path):
    # Conservative: command-line property separators/escapes, MSBuild metacharacters and
    # control/line characters are unsafe even when the shell passes one quoted argument.
    forbidden = frozenset(";,%$@'\"()*?\\")

    def check(value):
        if any(character in forbidden or unicodedata.category(character) in ("Cc", "Cs", "Zl", "Zp")
               for character in value):
            raise ValueError(f"Unsafe MSBuild directory path: {value!r}")

    check(path)
    resolved = os.path.realpath(path)
    check(resolved)  # A harmless-looking symlink can resolve to an unsafe physical path.
    if not os.path.isdir(resolved):
        raise ValueError(f"MSBuild directory does not exist: {path!r}")
    return resolved


def package_path(feed, package_id, version):
    validate_version(version)
    if package_id not in PACKAGE_IDS:
        raise ValueError(f"Invalid package ID: {package_id!r}")
    root = pathlib.Path(feed)
    archive = root / f"{package_id}.{version}.nupkg"
    if archive.parent != root or archive.name != f"{package_id}.{version}.nupkg":
        raise ValueError("Invalid package archive path")
    return archive


def main():
    if len(sys.argv) != 3 or sys.argv[1] not in ("version", "commit", "msbuild-dir"):
        raise SystemExit("Usage: package_validation.py version|commit|msbuild-dir VALUE")
    try:
        if sys.argv[1] == "version":
            validate_version(sys.argv[2])
        elif sys.argv[1] == "commit":
            validate_commit(sys.argv[2])
        else:
            print(validate_msbuild_directory(sys.argv[2]))
    except ValueError as error:
        raise SystemExit(str(error)) from error


if __name__ == "__main__":
    main()
