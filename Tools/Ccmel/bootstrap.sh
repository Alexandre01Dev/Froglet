#!/usr/bin/env bash
# Compile standalone CCMEL and run its output on FletVm. The old multi-tier comparison is at aa94f6bcfba4.
set -euo pipefail
: "${FROG:?Set FROG to the full path of a native frog}" "${FLETVM:?Set FLETVM to the full path of fletvm}"
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
export FROG_REPO_ROOT="$root"
case "$("$FROG" --version)" in *"native Froglet"*) ;; *) exit 2 ;; esac
[[ "$FROG" = /* && "$FLETVM" = /* && $# = 0 ]] || exit 64
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cd "$work"
export HOME="$PWD" USERPROFILE="$PWD" FROG_HOME="$PWD/.frog" FLETVM_TIER=off
cp -R "$root/Tools/FletSelfHost" src
cp -R "$here/src/." src/
# Use the pure Froglet host adapters used by the current front end. Keep CCMEL's bytecode writer.
cp "$root"/Tools/FrogCliSelfHost/src/Host/System.flet src/Host/
cp "$here/host-surface.txt" src/
cd src
# The bytecode host currently lacks std.fs.exists. Keep that route separately reproducible.
case "${CCMEL_DRIVER:-native}" in
    native) "$FROG" build --native --dev main.flet -o "$PWD/ccmel-driver" ;;
    vm) "$FROG" build --bytecode main.flet -o "$PWD/ccmel.fletbc" ;;
    *) exit 64 ;;
esac
printf 'print(6 * 7);\n' > answer.flet
export CCMEL_IN="$PWD/answer.flet" CCMEL_OUT="$PWD/answer.fletbc" CCMEL_SURFACE="$PWD/host-surface.txt" CCMEL_CWD="$PWD"
if [[ "${CCMEL_DRIVER:-native}" = vm ]]; then
    FLETVM_FILE="$PWD/ccmel.fletbc" "$FLETVM"
else
    ./ccmel-driver
fi
test -s "$CCMEL_OUT"
answer=$(FLETVM_FILE="$CCMEL_OUT" "$FLETVM")
test "$answer" = 42
echo 'CCMEL compiled a program that returned 42 on FletVm.'
