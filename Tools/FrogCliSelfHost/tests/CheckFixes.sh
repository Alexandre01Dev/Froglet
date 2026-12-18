#!/usr/bin/env bash
# Proves that `frog check` applies frog fix's certain repairs before it checks (the author's ruling of 2026-12-18;
# Tools/FrogCliSelfHost/src/Cli/Fix.flet, repairBeforeCheck), in the frog written in Froglet: each change printed
# (file, line, rule, before and after) in the plain and agent formats with one count line, then the check of what is
# left; a repair to check printed as a hint and not applied; `--no-fix`, `fix { auto = off }` (block and line forms) and
# a category skipped by the project; `--dry-run`; a read-only file; a library with its own project.pad and a generated
# file never touched; a file of the project imported by the entry repaired too; Windows line ends and a missing final
# newline kept; a repair that would add an error undone; `frog run` writes nothing. Also runs the commands of
# Examples/Froglet/check-fixes/README.md on a copy and compares their output with the README's.
#
#   Tools/FrogCliSelfHost/tests/CheckFixes.sh <native frog> <work folder>
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <work folder>: a new or empty
# folder; HOME and USERPROFILE point inside it. One line per check (`ok` or `FAIL`), then `N of M checks passed`; exit 0
# when all do. About a minute.
set -u
usage="usage: CheckFixes.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "CheckFixes.sh: $work is not empty" >&2
    exit 2
fi
mkdir -p "$work/home" "$work/cases"
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home
example=$root/Examples/Froglet/check-fixes
c=$work/cases

passed=0; total=0
check() { # check <name> <condition as a command...>
    local name=$1; shift
    total=$((total + 1))
    if "$@" > /dev/null 2>&1; then passed=$((passed + 1)); echo "ok   $name"; else echo "FAIL $name"; fi
}
run() { # run <name> <folder> <frog arguments...>: output in $work/<name>.out, exit code in $work/<name>.exit
    local name=$1 dir=$2; shift 2
    (cd "$dir" && timeout 300 "$frog" "$@" < /dev/null > "$work/$name.out" 2>&1; echo $? > "$work/$name.exit")
}
has() { grep -qF -- "$2" "$work/$1.out"; }
lacks() { ! grep -qF -- "$2" "$work/$1.out"; }
exits() { [ "$(cat "$work/$1.exit")" = "$2" ]; }
# The change lines of a case (not the count line), its folder taken out of the paths.
changes() { grep -E '^(fixed [^ ]+:[0-9]+ |not applied |undone |not repaired: |  [-+] )' "$work/$1.out" | sed "s|$c/$1/||"; }
same_changes() { [ -n "$(changes "$1")" ] && [ "$(changes "$1")" = "$(changes "$2")" ]; }
fresh() { rm -rf "$c/$1"; cp -R "$example" "$c/$1"; }

# The example's main.flet once repaired: four repairs of four categories (syntax, shortcuts, types, lists).
cat > "$work/main.repaired" <<'X'
// Written with habits of other languages, as an agent might write it. `frog check` applies the repairs `frog fix` is
// certain of, prints each change, then checks what is left: this file then compiles. Run it on a copy (README.md).
var count = 0
var names = ["frog", "newt", "toad", "eft"]
for (name in names) {
    if (name.length > 3) {
        count += 1
    }
}
Bool many = count > 1
print("${names.length} names")
if (many) {
    print("${count} long names")
}
X

# ── plain: repaired, each change printed, the count line, then the check of the repaired file ──
fresh plain
run plain "$c/plain" check main.flet
check "plain: the let mut line (syntax)" has plain "fixed $c/plain/main.flet:3 FLET1101 syntax "
check "plain: its old line" has plain "  - let mut count = 0"
check "plain: its new line" has plain "  + var count = 0"
check "plain: the bare if, denied by the project (shortcuts)" has plain "fixed $c/plain/main.flet:6 FLET1759 shortcuts.bare-condition "
check "plain: the if in parentheses" has plain "  + if (name.length > 3) {"
check "plain: Boolean (types)" has plain "fixed $c/plain/main.flet:10 FLET1214 types "
check "plain: size of a List (lists)" has plain "fixed $c/plain/main.flet:11 FLET1213 lists "
check "plain: one count line" has plain "fixed 4 in 1 file"
check "plain: the count line comes after the changes" test "$(grep -E '^(fixed |  [-+] )' "$work/plain.out" | tail -n 1)" = "fixed 4 in 1 file"
check "plain: then the check passes" has plain "OK main.flet ("
check "plain: exit 0" exits plain 0
check "plain: the file is repaired" cmp "$c/plain/main.flet" "$work/main.repaired"
run plain-again "$c/plain" check main.flet
check "plain, again: nothing to repair, nothing printed but OK" test "$(grep -c . "$work/plain-again.out")" -eq 1
check "plain, again: exit 0" exits plain-again 0
run plain-run "$c/plain" run main.flet
check "plain: the repaired program prints what it means" test "$(cat "$work/plain-run.out")" = "4 names
3 long names"

# ── a denied shortcut rewritten to its method ──
mkdir -p "$c/repeat"
printf 'project repeat {\n    include std\n    syntax.deny = [shortcuts.repeat]\n}\n' > "$c/repeat/project.pad"
printf 'var line = "-" * 3\nprint(line)\n' > "$c/repeat/main.flet"
run repeat "$c/repeat" check main.flet
check "shortcuts.repeat: rewritten to its method" has repeat "fixed $c/repeat/main.flet:1 FLET1759 shortcuts.repeat "
check "shortcuts.repeat: the method" grep -qxF 'var line = "-".repeat(3)' "$c/repeat/main.flet"
check "shortcuts.repeat: exit 0" exits repeat 0

# ── the agent formats print the same changes ──
fresh agent
run agent "$c/agent" check --format agent main.flet
check "agent: the same changes as plain" same_changes agent plain
check "agent: the count line" has agent "fixed 4 in 1 file"
check "agent: exit 0" exits agent 0
check "agent: the file is repaired" cmp "$c/agent/main.flet" "$work/main.repaired"
fresh agentline
run agentline "$c/agentline" check --format agent-line main.flet
check "agent-line: the same changes as plain" same_changes agentline plain
check "agent-line: exit 0" exits agentline 0

# ── a repair to check: a hint, not applied ──
fresh tocheck
cp "$example/tocheck.flet" "$work/tocheck.orig"
run tocheck "$c/tocheck" check --format agent tocheck.flet
check "to check: nothing fixed" lacks tocheck "fixed"
check "to check: the error is left" has tocheck "$c/tocheck/tocheck.flet:7:14 FLET1216 "
check "to check: the repair is a hint" has tocheck '  write: print(banner(capitals.get("fr", "")))'
check "to check: exit 1" exits tocheck 1
check "to check: the file is untouched" cmp "$c/tocheck/tocheck.flet" "$work/tocheck.orig"

# ── --no-fix: check only, as before ──
fresh nofix
run nofix "$c/nofix" check --no-fix --format agent main.flet
check "--no-fix: nothing fixed" lacks nofix "fixed"
check "--no-fix: the parse error and its write" has nofix "  write: var count = 0"
check "--no-fix: exit 1" exits nofix 1
check "--no-fix: the file is untouched" cmp "$c/nofix/main.flet" "$example/main.flet"

# ── fix { auto = off }, and its line form ──
fresh autooff
printf 'project check_fixes {\n    include std\n    syntax.deny = [shortcuts.bare-condition]\n    fix {\n        auto = off\n    }\n}\n' > "$c/autooff/project.pad"
run autooff "$c/autooff" check main.flet
check "auto = off: nothing fixed" lacks autooff "fixed"
check "auto = off: the error is reported" has autooff "error FLET1101"
check "auto = off: exit 1" exits autooff 1
check "auto = off: the file is untouched" cmp "$c/autooff/main.flet" "$example/main.flet"
fresh autoline
printf 'project check_fixes {\n    include std\n    syntax.deny = [shortcuts.bare-condition]\n    fix auto off\n}\n' > "$c/autoline/project.pad"
run autoline "$c/autoline" check main.flet
check "fix auto off: nothing fixed" lacks autoline "fixed"
check "fix auto off: the file is untouched" cmp "$c/autoline/main.flet" "$example/main.flet"
run autoline-fix "$c/autoline" fix --dry-run main.flet
check "fix auto off: frog fix still repairs" has autoline-fix "main.flet compiles after 4 repairs (dry run: nothing written)."

# ── a category the project skips ──
fresh skip
printf 'project check_fixes {\n    include std\n    syntax.deny = [shortcuts.bare-condition]\n    fix {\n        skip = [lists]\n    }\n}\n' > "$c/skip/project.pad"
run skip "$c/skip" check --format agent main.flet
check "skip lists: the three other repairs" has skip "fixed 3 in 1 file"
check "skip lists: no repair of the lists category" lacks skip "FLET1213 lists"
check "skip lists: its error is left, with its write" has skip "  write: print(\"\${names.length} names\")"
check "skip lists: exit 1" exits skip 1
check "skip lists: the line is as written" grep -qxF 'print("${names.size} names")' "$c/skip/main.flet"
check "skip lists: the others are repaired" grep -qxF 'Bool many = count > 1' "$c/skip/main.flet"
fresh skipflag
run skipflag "$c/skipflag" check --skip types main.flet
check "--skip types: the three other repairs" has skipflag "fixed 3 in 1 file"
check "--skip types: Boolean is left" grep -qxF 'Boolean many = count > 1' "$c/skipflag/main.flet"

# ── --dry-run: printed, nothing written ──
fresh dry
run dry "$c/dry" check --dry-run main.flet
check "--dry-run: the changes, as plain prints them" same_changes dry plain
check "--dry-run: says nothing is written" has dry "fixed 4 in 1 file (dry run: nothing written)"
check "--dry-run: then checks the file as it is" has dry "error FLET1101"
check "--dry-run: exit 1" exits dry 1
check "--dry-run: the file is untouched" cmp "$c/dry/main.flet" "$example/main.flet"

# ── a read-only file: the repairs are printed as not applied ──
fresh readonly
chmod 444 "$c/readonly/main.flet"
if [ -w "$c/readonly/main.flet" ]; then
    echo "skip read-only: this user can write a read-only file"
else
    run readonly "$c/readonly" check main.flet
    check "read-only: each repair printed as not applied" has readonly "not applied $c/readonly/main.flet:3 FLET1101 syntax "
    check "read-only: nothing counted as fixed" lacks readonly "fixed"
    check "read-only: exit 1" exits readonly 1
    check "read-only: the file is untouched" cmp "$c/readonly/main.flet" "$example/main.flet"
fi
chmod 644 "$c/readonly/main.flet"

# ── a library with its own project.pad, and a generated file: never touched; a module of the project: repaired ──
mkdir -p "$c/lib/geometry" "$c/lib/parts"
printf 'project uses_lib {\n    include std\n    dependencies {\n        geometry { path = "geometry" }\n    }\n}\n' > "$c/lib/project.pad"
printf 'project geometry {\n    include std\n}\n' > "$c/lib/geometry/project.pad"
cat > "$c/lib/geometry/sizes.flet" <<'X'
export fun count(xs: List<Int>): Int {
    return xs.size
}
X
cat > "$c/lib/main.flet" <<'X'
import geometry.sizes.{count};
print(count([1, 2, 3]))
X
cp "$c/lib/geometry/sizes.flet" "$work/sizes.orig"
run lib "$c/lib" check main.flet
check "library: its error is reported" has lib "sizes.flet"
check "library: its file is not repaired" lacks lib "fixed"
check "library: exit 1" exits lib 1
check "library: its file is untouched" cmp "$c/lib/geometry/sizes.flet" "$work/sizes.orig"
mkdir -p "$c/gen"
printf 'project gen {\n    include std\n}\n' > "$c/gen/project.pad"
cat > "$c/gen/table.flet" <<'X'
// Generated by a tool of this test: do not edit.
export fun total(xs: List<Int>): Int {
    return xs.size
}
X
cat > "$c/gen/main.flet" <<'X'
import table.{total};
print(total([1, 2]))
X
cp "$c/gen/table.flet" "$work/table.orig"
run gen "$c/gen" check main.flet
check "generated: its error is reported" has gen "table.flet"
check "generated: not repaired" lacks gen "fixed"
check "generated: untouched" cmp "$c/gen/table.flet" "$work/table.orig"
mkdir -p "$c/own"
printf 'project own {\n    include std\n}\n' > "$c/own/project.pad"
cat > "$c/own/sizes.flet" <<'X'
export fun count(xs: List<Int>): Int {
    return xs.size
}
X
cat > "$c/own/main.flet" <<'X'
import sizes.{count};
let mut n = count([1, 2, 3])
print(n)
X
run own "$c/own" check main.flet
check "own module: repaired" has own "fixed $c/own/sizes.flet:2 FLET1213 lists "
check "own module: the entry repaired too" has own "fixed $c/own/main.flet:2 FLET1101 syntax "
check "own module: two files in the count line" has own "fixed 2 in 2 files"
check "own module: then the project checks" exits own 0

# ── Windows line ends and no final newline: kept ──
mkdir -p "$c/crlf"
printf 'let mut count = 0\r\nvar word = "frog"\r\ncount = word.length()\r\nprint(count)' > "$c/crlf/main.flet"
printf 'var count = 0\r\nvar word = "frog"\r\ncount = word.length\r\nprint(count)' > "$work/crlf.expected"
run crlf "$c/crlf" check main.flet
check "line ends: two repairs" has crlf "fixed 2 in 1 file"
check "line ends: exit 0" exits crlf 0
check "line ends: CRLF and the missing final newline kept" cmp "$c/crlf/main.flet" "$work/crlf.expected"

# ── a repair that would add an error is undone ──
mkdir -p "$c/undo"
cat > "$c/undo/main.flet" <<'X'
class Stock {
    var counts: Map<String, Int> = {}

    fun add(name: String) {
        counts.put(name, counts.size)
    }
}
var s = Stock()
s.add("a")
print(s.counts.length)
X
cp "$c/undo/main.flet" "$work/undo.orig"
run undo "$c/undo" check main.flet
check "undone: said, with why" has undo "undone $c/undo/main.flet:5 FLET1202 names hint.FLET1202.is-a-field-of-a-method: it adds FLET1213 at line 5"
check "undone: nothing fixed" lacks undo "fixed"
check "undone: exit 1" exits undo 1
check "undone: the file is untouched" cmp "$c/undo/main.flet" "$work/undo.orig"

# ── a file that compiles: nothing printed but the OK line, nothing written; frog run writes nothing ──
mkdir -p "$c/clean"
printf 'var total = 0\nfor (n in [1, 2, 3]) {\n    total += n\n}\nprint(total)\n' > "$c/clean/main.flet"
cp "$c/clean/main.flet" "$work/clean.orig"
run clean "$c/clean" check main.flet
check "clean: one line" test "$(grep -c . "$work/clean.out")" -eq 1
check "clean: exit 0" exits clean 0
check "clean: byte for byte the same" cmp "$c/clean/main.flet" "$work/clean.orig"
fresh runonly
run runonly "$c/runonly" run main.flet
check "run: refuses the file, as before" lacks runonly "3 long names"
check "run: writes nothing" cmp "$c/runonly/main.flet" "$example/main.flet"

# ── Examples/Froglet/check-fixes/README.md: each command's output, as the README shows it ──
# The README runs on a copy at /tmp/check-fixes-demo; here the copy is $c/readme, and its path is put back in the output.
readme_block() { # <name>: the fenced block after the line `<!-- output: <name> -->` of the README
    awk -v m="<!-- output: $1 -->" '$0 == m { f = 1; next } f && /^```/ { if (b) exit; b = 1; next } f && b { print }' "$example/README.md"
}
readme_run() { # <name> <frog arguments...>: run on the copy, its path written as the README writes it
    local name=$1; shift
    (cd "$c/readme" && timeout 300 "$frog" "$@" < /dev/null 2>&1; echo "exit $?") | sed "s|$c/readme|/tmp/check-fixes-demo|g" > "$work/readme-$name.got"
    readme_block "$name" > "$work/readme-$name.want"
}
fresh readme
readme_run dry check --dry-run --format agent main.flet
check "README: frog check --dry-run" diff "$work/readme-dry.got" "$work/readme-dry.want"
readme_run check check main.flet
check "README: frog check" diff "$work/readme-check.got" "$work/readme-check.want"
readme_run run run main.flet
check "README: frog run" diff "$work/readme-run.got" "$work/readme-run.want"
readme_run tocheck check --format agent tocheck.flet
check "README: frog check tocheck.flet" diff "$work/readme-tocheck.got" "$work/readme-tocheck.want"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
