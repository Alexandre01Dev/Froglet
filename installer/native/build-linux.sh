#!/usr/bin/env bash
# Run from the repository root. No bootstrap or managed compiler is used.
set -euo pipefail
umask 077
case "${1:-}" in verify|release) mode=$1 ;; *) echo 'Expected verify or release' >&2; exit 64 ;; esac
test "$(uname -sm)" = "Linux x86_64"
test "$(id -u)" != 0
revision=$(git rev-parse HEAD)
work=$(mktemp -d /tmp/frog-native.XXXXXXXX)
trap 'rm -rf "$work"' EXIT
seed=b84a889531044528b339fbf63cd79749ed2f5bb6
digest=5c916a8fd2fb59b18eda841c0fa62c64add2425bc2d5547018ce3017cd74190d
base=https://get.froglet.run
curl -fsS --proto '=https' --max-time 180 --retry 3 "$base/frog-$seed-linux-x64.tar.gz" -o "$work/seed.tar.gz"
echo "$digest  $work/seed.tar.gz" | sha256sum --check -
tar -xzf "$work/seed.tar.gz" -C "$work"
export FROG="$work/bin/frog" OUT="$work/out" FROG_JOBS=3
"$FROG" --version | grep -F 'native Froglet, zero .NET'
if [[ "$mode" == verify ]]; then
    (cd "$work" && "$FROG" doctor && "$FROG" new hello && cd hello && "$FROG" check)
    exit 0
fi
# Match the Debian 13 build that passed the installed CLI suite.
export PATH="$PWD/installer/native/toolchain:$PATH"
export HOME="$work/home" USERPROFILE="$work/home" FROG_HOME="$work/home/.frog"
mkdir -p "$HOME"
# The seed is an older frog, which may write other bytecode for these sources: what it compiles is a frog of today, and that one
# compiles them again, to the same bytecode twice.
OUT="$work/first" bash Tools/FrogCliSelfHost/selfcompile.sh
export FROG="$work/first/frog-next"
bash Tools/FrogCliSelfHost/selfcompile.sh --fixed-point
rm -rf "$work/first"
cmp "$OUT/stage-a.fletbc" "$OUT/stage-b.fletbc"
bash Tools/FrogCliSelfHost/tests/InstalledRun.sh "$OUT/frog-next" "$work/standalone"
python3 -B Tools/FrogCliSelfHost/tests/cli_welcome.py "$OUT/frog-next"
# Use the release language server against the positive examples before any channel changes.
python3 -B Tools/FrogCliSelfHost/tests/lsp_examples.py "$OUT/frog-next" --output "$work/lsp-examples"
FROG="$OUT/frog-next" bash Tools/FletVm/build-runners.sh "$work/fletvm" dom
python3 installer/native/package.py "$PWD" "$OUT/frog-next" "$revision" "$PWD/native-dist" "$work/fletvm"
