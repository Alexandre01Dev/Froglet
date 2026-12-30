#!/usr/bin/env bash
# Move to a fresh profile outside the checkout. Never use the user's profile, network or PATH setup.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
work=${1:?expected new directory}
mkdir "$work"
work=$(cd "$work" && pwd)
bash "$root/installer/release/build-release.sh" "$work/release"
cd "$work"
export HOME="$work" USERPROFILE="$work" FROG_HOME="$work/prefix"
unset FROG_REPO_ROOT FROGLET_PROGRAM FROG_CWD FROG FLETVM FLETVM_FROG
archive=$(echo "$work"/release/frog-*.tar.gz)
(cd release && shasum -a 256 -c ./*.sha256)
sh "$root/installer/frog/install.sh" --from "$archive" --no-registry --no-modify-path --yes
test ! -f .profile && test ! -f .zshenv && test ! -f "$FROG_HOME/config"
frog="$FROG_HOME/bin/frog"
"$frog" --version
printf 'print(40 + 2);\n' > answer.flet
"$frog" check --no-fix answer.flet
ln -s "$frog" ./linked-frog
./linked-frog build --native answer.flet -o answer
test "$(./answer)" = 42
"$frog" build --bytecode answer.flet -o answer.fletbc
for tier in off auto; do
    answer=$(FLETVM_FROG="$frog" FLETVM_TIER="$tier" FLETVM_FILE="$PWD/answer.fletbc" "$FROG_HOME/bin/fletvm")
    test "$answer" = 42
done
"$frog" build --lib --for csharp "$root/Examples/Interop/library/scoring.flet" -o "$PWD/lib" --quiet
for file in Scoring.cs Native.cs Scoring.csproj; do
    test -s "$work/lib/csharp/Scoring/$file"
done
if sh "$root/installer/frog/install.sh" --from "$archive" --no-registry --no-modify-path --yes > again.log 2>&1; then
    echo 'Unexpected overwrite of existing prefix'; exit 1
fi
grep -q 'Existing bin/frog' again.log
echo 'Installed CLI, bytecode, VM off/auto, native program, C# binding files and existing-prefix refusal passed.'
