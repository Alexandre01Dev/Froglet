#!/usr/bin/env bash
# Proves that `frog fix` of the frog written in Froglet reads a MOSS style as a style (HANDOVER-gaps-after-p3.md,
# gap 11): `frog fix app.moss` compiles it as `include "app.moss" as s;` does (Tools/FletSelfHost/Moss) and applies the
# moss table's repairs (Diagnostics/MossHints.flet), where it used to read the style as Froglet and print FLET1001 and
# FLET1101. A style that compiles is left byte for byte; a file that is neither Froglet nor a style is refused.
#
#   Tools/FrogCliSelfHost/tests/FixStyle.sh <native frog> <work folder>
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). One `FAIL` line per failing
# check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: FixStyle.sh <native frog> <work folder>}
work=${2:?usage: FixStyle.sh <native frog> <work folder>}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home" "$work/s"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
passed=0; total=0
check() { # check <name> <command...>
    total=$((total + 1))
    local name=$1; shift
    if "$@" > /dev/null 2>&1; then passed=$((passed + 1)); echo "ok   $name"; else echo "FAIL $name"; fi
}

# A style with a CSS property name: the moss table writes MOSS's.
printf 'style card {\n    flex-direction: column;\n    padding: 8px;\n}\n' > "$work/s/app.moss"
cp "$work/s/app.moss" "$work/before.moss"
(cd "$work/s" && timeout 300 "$frog" fix --dry-run app.moss > "$work/dry.out" 2>&1)
check "dry run: the moss repair is shown" grep -qF '+ direction: column;' "$work/dry.out"
check "dry run: read as a style, not as Froglet" sh -c "! grep -q 'FLET1001\|FLET1101' '$work/dry.out'"
check "dry run: it compiles after the repair" grep -qF 'app.moss compiles after 1 repair (dry run: nothing written).' "$work/dry.out"
check "dry run: nothing written" cmp -s "$work/s/app.moss" "$work/before.moss"
(cd "$work/s" && timeout 300 "$frog" fix app.moss > "$work/fix.out" 2>&1)
printf 'style card {\n    direction: column;\n    padding: 8px;\n}\n' > "$work/after.want"
check "fix: the style is rewritten" cmp -s "$work/s/app.moss" "$work/after.want"
# The repaired style compiles where a program includes it.
printf 'include "app.moss" as s;\nprint("x");\n' > "$work/s/main.flet"
check "fix: a program that includes it compiles" sh -c "cd '$work/s' && timeout 300 '$frog' check --no-fix main.flet"

# A style of the repository that compiles is left as it is.
style=$root/Examples/Extensions/lilyframe/templates/desktop-app/ui/app.moss
cp "$style" "$work/s/clean.moss"
(cd "$work/s" && timeout 300 "$frog" fix clean.moss > "$work/clean.out" 2>&1)
check "a style that compiles: nothing to fix" grep -qF 'nothing to fix: clean.moss compiles.' "$work/clean.out"
check "a style that compiles: byte for byte" cmp -s "$work/s/clean.moss" "$style"

# A file that is neither Froglet nor a style is refused, unread.
echo 'hello' > "$work/s/notes.txt"
(cd "$work/s" && timeout 300 "$frog" fix notes.txt > "$work/txt.out" 2>&1)
status=$?
check "another file: refused" test "$status" = 1
check "another file: says what frog fix repairs" grep -qF "is not Froglet code (.flet, .fletx) nor a MOSS style (.moss)" "$work/txt.out"

echo "$passed of $total checks passed"
[ "$passed" = "$total" ]
