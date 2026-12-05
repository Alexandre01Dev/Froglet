#!/usr/bin/env bash
# Puts a release's formula (frog.rb, written by installer/release/build-release.sh) into the Homebrew tap
# alexandre/homebrew-frog on the forge, as Formula/frog.rb, and pushes it. Over SSH: no token needed.
#
#   bash installer/homebrew/update-tap.sh artifacts/release/0.1.0/frog.rb
set -euo pipefail

formula="${1:?usage: update-tap.sh <frog.rb>}"
TAP="${FROG_TAP_REMOTE:-ssh://git@192.168.0.78/alexandre/homebrew-frog.git}"
grep -q '^class Frog < Formula' "$formula" || { echo "error: $formula is not the frog formula" >&2; exit 1; }
if grep -q '"missing"' "$formula"; then
    echo "error: $formula lacks a platform's checksum (built without every rid?)" >&2
    exit 1
fi
version="$(sed -n 's/^  version "\(.*\)"/\1/p' "$formula")"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
git clone -q "$TAP" "$work/tap"
mkdir -p "$work/tap/Formula"
cp "$formula" "$work/tap/Formula/frog.rb"
cd "$work/tap"
git add Formula/frog.rb
if git diff --cached --quiet; then
    echo "The tap already has frog $version."
    exit 0
fi
git commit -q -m "frog $version"
git push -q origin HEAD
echo "Tap updated: frog $version ($TAP)"
