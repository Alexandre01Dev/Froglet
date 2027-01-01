#!/usr/bin/env bash
# Upgrade.sh <native frog> <work folder>: `frog upgrade` in an empty home, its channel served by a curl of this test: nothing goes on the
# network, and nothing is asked of it but by frog upgrade. --check says and changes nothing; the newest frog is put beside, and `frog`
# starts it; --back starts the one before, and going forward again fetches no archive; an archive whose SHA-256 is another, one that is of
# another commit, and one that does not start leave everything as it was; --clean keeps the last two; a frog that the installer did not
# put there is told so. macOS and Linux. Prints one line a check.
set -u
[ $# -eq 2 ] || { echo "usage: Upgrade.sh <native frog> <work folder>" >&2; exit 2; }
given=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "Upgrade.sh: $work is not empty" >&2; exit 2; }
root=$(cd "$(dirname "$0")/../../.." && pwd)
cd "$work" || exit 1
export HOME=$work/home NO_COLOR=1
case "$(uname -s)-$(uname -m)" in
    Darwin-arm64) rid=osx-arm64 ;; Darwin-x86_64) rid=osx-x64 ;; Linux-x86_64) rid=linux-x64 ;; *) rid=linux-arm64 ;;
esac
digest() { if command -v sha256sum > /dev/null; then sha256sum "$1"; else shasum -a 256 "$1"; fi | cut -c1-64; }
native=$HOME/.frog/native
mkdir -p "$native/bin" channel path
printf '%s\n' '#!/bin/sh' "echo \"\$*\" >> '$work/asked.txt'" 'while [ $# -gt 0 ]; do case $1 in https://get.froglet.run/*) from=${1#https://get.froglet.run/} ;; -o) to=$2 ;; esac; shift; done' \
    "cp '$work/channel/'\"\$from\" \"\$to\"" > path/curl
chmod 755 path/curl
export PATH=$native/bin:$work/path:/usr/bin:/bin

all=0 bad=0
check() { all=$((all + 1)); if eval "$2"; then echo "ok    $1"; else bad=$((bad + 1)); echo "FAIL  $1"; cat said.txt; ls -a "$native"; fi; }
revision() { printf '%s' "$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1$1" | cut -c1-40; }
says=$("$given" --version)
release() { # release <folder> <letter of its commit>
    mkdir -p "$1/bin" "$1/runtime/native" "$1/runtime/llvm"
    cp "$given" "$1/bin/frog"; : > "$1/runtime/native/froglet-rt.c"; : > "$1/runtime/llvm/fletllvm-full-rt.c"
    printf '%s\n%s\n%s\n' "$says" "$(revision "$2")" "$rid" > "$1/VERSION"
}
publish() { # publish <folder> <letter>: the channel's newest
    tar -czf "channel/frog-$(revision "$2")-$rid.tar.gz" -C "$1" .
    printf '%s %s\n' "$(revision "$2")" "$(digest "channel/frog-$(revision "$2")-$rid.tar.gz")" > "channel/native-$rid.txt"
}
started() { sed -n 's|^exec "$HOME/.frog/native/\(.\).*|\1|p' "$native/bin/frog"; }
install() { # install <letter> <day it came>
    release "$native/$(revision "$1")-$rid-Ab1" "$1"; touch -t "$2" "$native/$(revision "$1")-$rid-Ab1/VERSION"
    printf '%s\n' '#!/bin/sh' "exec \"\$HOME/.frog/native/$(revision "$1")-$rid-Ab1/bin/frog\" \"\$@\"" > "$native/bin/frog"; chmod 755 "$native/bin/frog"
}
unfinished() { ls -d "$native"/.download* 2> /dev/null; }

"$given" upgrade > said.txt 2>&1; code=$?
check "a frog that the installer did not put there is told so" '[ $code = 1 ] && grep -q "installer" said.txt && [ ! -e asked.txt ]'
install a 202612010000
release new b; publish new b
frog upgrade --check > said.txt 2>&1; code=$?
check "--check says that there is another one, and changes nothing" '[ $code = 0 ] && grep -q "Another frog is there, of bbbbbbbbb; this one is .*aaaaaaaaa" said.txt && [ "$(started)" = a ] && [ "$(wc -l < asked.txt | tr -d " ")" = 1 ]'
frog upgrade > said.txt 2>&1; code=$?
check "the newest is put beside, and frog starts it" '[ $code = 0 ] && [ "$(started)" = b ] && grep -q "bbbbbbbbb), instead of .*aaaaaaaaa" said.txt && [ -z "$(unfinished)" ] && [ "$(frog --version)" = "$says" ]'
frog upgrade > said.txt 2>&1
check "and it is then the newest" 'grep -q "is the newest" said.txt && [ "$(started)" = b ]'
frog upgrade --back > said.txt 2>&1
check "--back starts the one before" '[ "$(started)" = a ]'
: > asked.txt; frog upgrade > said.txt 2>&1
check "going forward again fetches no archive" '[ "$(started)" = b ] && ! grep -q tar.gz asked.txt'

release other c; publish other c; printf '%s %s\n' "$(revision c)" "$(digest path/curl)" > "channel/native-$rid.txt"
frog upgrade > said.txt 2>&1; code=$?
check "an archive whose SHA-256 is another leaves everything as it was" '[ $code = 1 ] && grep -q SHA-256 said.txt && [ "$(started)" = b ] && [ -z "$(unfinished)" ]'
publish new c
frog upgrade > said.txt 2>&1; code=$?
check "so does one of another commit" '[ $code = 1 ] && [ "$(started)" = b ] && [ -z "$(unfinished)" ]'
printf '#!/bin/sh\nexit 1\n' > other/bin/frog; publish other c
frog upgrade > said.txt 2>&1; code=$?
check "and one that does not start" '[ $code = 1 ] && grep -q "does not start" said.txt && [ "$(started)" = b ] && [ -z "$(unfinished)" ]'
echo nonsense > "channel/native-$rid.txt"; frog upgrade > said.txt 2>&1; code=$?
check "and a channel that says something else" '[ $code = 1 ] && [ "$(started)" = b ]'

rm -rf other; release other c; publish other c; frog upgrade > said.txt 2>&1
check "the older ones are offered for removal" '[ "$(started)" = c ] && grep -q "frog upgrade --clean removes it" said.txt'
frog upgrade --clean > said.txt 2>&1
check "--clean keeps the last two" '[ "$(ls "$native" | grep -v "^bin$" | cut -c1 | tr -d "\n")" = bc ] && frog --version > /dev/null'
: > asked.txt; printf 'print("here");\n' > here.flet
FROG_REPO_ROOT=$root frog run here.flet > said.txt 2>&1
check "a build asks nothing of the network" 'grep -q "^here$" said.txt && [ ! -s asked.txt ]'

echo "$((all - bad)) of $all"
[ "$bad" -eq 0 ]
