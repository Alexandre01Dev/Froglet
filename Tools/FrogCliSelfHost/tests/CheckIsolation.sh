#!/usr/bin/env bash
# bash CheckIsolation.sh <self-hosted frog> <scratch parent>
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd -P)
frog=$(cd "$(dirname "$1")" && pwd -P)/$(basename "$1")
work=$(mktemp -d "$2/check-isolation.XXXXXX")
work=$(cd "$work" && pwd -P)
export FROG_REPO_ROOT=$(cd "$here/../../.." && pwd -P)
export HOME="$work/home" USERPROFILE="$work/home" TMPDIR="$work" FROG_JOBS=4
mkdir "$HOME"
cp -R "$here/check_isolation" "$work/project"
cp "$here/check_isolation.flet" "$here/../src/Cli/Framing.flet" "$work/"
"$frog" build --native --dev "$work/check_isolation.flet" -o "$work/client"
mkfifo "$work/replies"
cd "$work"
timeout 90 "$work/client" "$frog" "$work/project" <replies | timeout 90 "$frog" lsp >replies
