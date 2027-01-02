#!/usr/bin/env bash
# `frog setup --only registry`: the public registry, or the one it is given, but never an address that anyone on the
# network could answer at.
#
#   Tools/FrogCliSelfHost/tests/CliSetup.sh <frog> <work folder>        (a new or empty folder)
set -u
frog=${1:?a frog}; work=${2:?a work folder}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work" && work=$(cd "$work" && pwd -P)
[ -z "$(ls -A "$work")" ] || { echo "$work is not empty" >&2; exit 2; }
mkdir -p "$work/home" "$work/packages"
export HOME=$work/home USERPROFILE=$work/home FROG_HOME=$work/home/.frog NO_COLOR=1
unset FROG_REGISTRY
config=$FROG_HOME/config
failed=0
cd "$work" || exit 2

check() { if [ "$2" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1: expected [$2], got [$3]"; failed=1; fi; }
setup() { "$frog" setup --only registry "$@" < /dev/null > "$work/out" 2>&1; }
line() { grep '^registry' "$config" 2>/dev/null; }

setup; check "nothing is written without --yes" "1 " "$? $(line)"
setup --yes; check "without an address, the public registry" "0 registry = https://frogpkg.com" "$? $(line)"
rm -f "$config"

for bad in http://192.0.2.81:8790 http://pkg.example.com http://127.0.0.1.example.com http://localhost.example.com:80 \
    HTTP://10.0.0.1 http://127.0.0.1:80x ftp://pkg.example.com https:// 'https://user@pkg.example.com' ' ' $'https://a.example\nregistry = http://b.example'; do
    setup --yes --registry "$bad"; code=$?
    check "refused: $(printf '%q' "$bad")" "1 " "$code $(line)"
done

setup --yes --registry https://pkg.example.com; check "an https address" "0 registry = https://pkg.example.com" "$? $(line)"
setup --yes --registry https://other.example.com; check "one that is there is kept" "0 registry = https://pkg.example.com" "$? $(line)"

printf 'editor = code\nregistry = https://old.example.com\n' > "$config"
setup --yes --force --registry http://127.0.0.1:8790; check "one of this machine, with --force" "0 registry = http://127.0.0.1:8790" "$? $(line)"
check "the other settings stay" "editor = code" "$(head -1 "$config")"
setup --yes --force --registry packages; check "a folder, by its full path" "0 registry = $work/packages" "$? $(line)"

rm -f "$config"; "$frog" doctor > "$work/out" 2>&1
check "frog doctor: the public registry is the default" "ok registry https://frogpkg.com" \
  "$(awk '$2 == "registry" { $1=$1; print; exit }' "$work/out")"

# The first thing that people are asked to run: what an installer leaves on the PATH is two lines that start the program of its release.
release=$FROG_HOME/native/0123456789-test-Aa1; mkdir -p "$release/bin" "$FROG_HOME/native/bin" "$work/other"
cp "$frog" "$release/bin/frog"
printf '%s\n' '#!/bin/sh' 'exec "$HOME/.frog/native/0123456789-test-Aa1/bin/frog" "$@"' > "$FROG_HOME/native/bin/frog"
printf '%s\n' '#!/bin/sh' 'echo another' > "$work/other/frog"; chmod 755 "$FROG_HOME/native/bin/frog" "$work/other/frog"
says() { PATH=$1 "$2" doctor 2>&1 | sed -n 's/^  [a-z]* *frog  */&/p' | sed -n 's/^  \([a-z]*\) *frog  *\(.*\)$/\1 \2/p' | head -1; }
check "frog doctor: installed, and typed by the installer's launcher" "ok $FROG_HOME/native/bin/frog" "$(says "$FROG_HOME/native/bin:/usr/bin:/bin" frog)"
check "frog doctor: in its own folder" "ok $release/bin/frog" "$(says "$release/bin:/usr/bin:/bin" "$release/bin/frog")"
check "frog doctor: not on the PATH" "missing not on your PATH: this one is in $release/bin" "$(says /usr/bin:/bin "$release/bin/frog")"
check "frog doctor: another one comes first" "missing another one is started first: $work/other/frog; this one is in $release/bin" "$(says "$work/other:$FROG_HOME/native/bin:/usr/bin:/bin" "$release/bin/frog")"
check "frog doctor: built-in language server without a launcher" "ok language server built in (frog lsp --stdio)" \
  "$(PATH="$release/bin:/usr/bin:/bin" "$release/bin/frog" doctor 2>&1 | awk '/language server/ { $1=$1; print; exit }')"
rm -rf "$FROG_HOME/native"

if grep -rnE '192\.168\.|registry = ' "$root/installer/frog/install.sh" "$root/installer/frog/install.ps1"; then echo "FAIL an installer writes a registry"; failed=1; else echo "ok   no registry is written in the installers"; fi
exit $failed
