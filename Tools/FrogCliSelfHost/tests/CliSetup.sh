#!/usr/bin/env bash
# `frog setup --only registry`: frog has no registry of its own, takes the one it is given, and refuses an address that
# anyone on the network could answer at.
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

setup --yes; check "without an address, nothing is configured" "1 " "$? $(line)"
check "and frog says how to name one" 1 "$(grep -c -- '--registry <https address or folder>' "$work/out")"

for bad in http://192.168.0.81:8790 http://pkg.example.com http://127.0.0.1.example.com http://localhost.example.com:80 \
    HTTP://10.0.0.1 http://127.0.0.1:80x ftp://pkg.example.com https:// 'https://user@pkg.example.com' ' ' $'https://a.example\nregistry = http://b.example'; do
    setup --yes --registry "$bad"; code=$?
    check "refused: $(printf '%q' "$bad")" "1 " "$code $(line)"
done

setup --registry https://pkg.example.com; check "nothing is written without --yes" "1 " "$? $(line)"
setup --yes --registry https://pkg.example.com; check "an https address" "0 registry = https://pkg.example.com" "$? $(line)"
setup --yes --registry https://other.example.com; check "one that is there is kept" "0 registry = https://pkg.example.com" "$? $(line)"

printf 'editor = code\nregistry = https://old.example.com\n' > "$config"
setup --yes --force --registry http://127.0.0.1:8790; check "one of this machine, with --force" "0 registry = http://127.0.0.1:8790" "$? $(line)"
check "the other settings stay" "editor = code" "$(head -1 "$config")"
setup --yes --force --registry packages; check "a folder, by its full path" "0 registry = $work/packages" "$? $(line)"

rm -f "$config"; "$frog" doctor > "$work/out" 2>&1
check "frog doctor: no registry is no fault" 1 "$(grep -c '^  optional  registry' "$work/out")"

if grep -rnE '192\.168\.|registry = ' "$root/installer/frog/install.sh" "$root/installer/frog/install.ps1" "$root/Tools/FrogCliSelfHost/src/Cli/SetupCommand.flet" |
    grep -v 'lines.add("registry = " + registrySetting(wanted))'; then echo "FAIL a registry is written in the sources"; failed=1; else echo "ok   no registry is written in the installers"; fi
exit $failed
