#!/usr/bin/env bash
# Proves the claims of Docs/froglet/guarantees.md ("What Froglet guarantees, and what it does not") that a program can
# show, with the frog written in Froglet: what `frog check` refuses (with its code), what compiles and then fails when
# it runs natively (`frog run`, with the run's code), and the known gaps (what compiles and runs wrongly). Each case
# is a program of a few lines written here; the page names each case by its name.
#
#   Tools/FrogCliSelfHost/tests/Guarantees.sh <native frog> <work folder>
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <work folder>: a new or empty
# folder; HOME and USERPROFILE point inside it, FROG_REPO_ROOT at this repository (the runtime `frog run` links). One
# line per check (`ok` or `FAIL`), then `N of M checks passed`; exit 0 when all do. A few minutes: each run builds a
# native program.
set -u
usage="usage: Guarantees.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "Guarantees.sh: $work is not empty" >&2
    exit 2
fi
mkdir -p "$work/home"
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home
cd "$work"

passed=0; total=0
check() { # check <name> <condition as a command...>
    local name=$1; shift
    total=$((total + 1))
    if "$@" > /dev/null 2>&1; then passed=$((passed + 1)); echo "ok   $name"; else echo "FAIL $name"; fi
}
program() { printf '%s\n' "$2" > "$1.flet"; }
# refused <name> <code>: `frog check` exits 1 and names the code.
refused() {
    timeout 120 "$frog" check --no-fix --format agent "$1.flet" > "$1.check" 2>&1
    check "refused: $1 ($2)" sh -c "! timeout 120 '$frog' check --no-fix '$1.flet' > /dev/null 2>&1 && grep -q ' $2 ' '$1.check'"
}
# fails <name> <code>: `frog check` passes; `frog run` exits non-zero and names the code.
fails() {
    timeout 120 "$frog" check --no-fix "$1.flet" > "$1.check" 2>&1; local c=$?
    timeout 170 "$frog" run "$1.flet" > "$1.run" 2>&1; local r=$?
    check "fails when run: $1 ($2)" sh -c "[ $c = 0 ] && [ $r != 0 ] && grep -q '$2' '$1.run'"
}
# runs <name> <expected output>: `frog check` passes; `frog run` exits 0 and prints the output.
runs() {
    timeout 120 "$frog" check --no-fix "$1.flet" > "$1.check" 2>&1; local c=$?
    timeout 170 "$frog" run "$1.flet" > "$1.run" 2>&1; local r=$?
    printf '%s\n' "$2" > "$1.expected"
    check "runs: $1" sh -c "[ $c = 0 ] && [ $r = 0 ] && cmp -s '$1.run' '$1.expected'"
}

# ── refused when compiling ──
program null-to-plain 'fun find(n: Int): String? { return if (n > 0) "yes" else null; }
String s = find(1);
print(s.length)'
refused null-to-plain FLET1215
program null-literal 'String s = null;
print(s)'
refused null-literal FLET1215
program wrong-type 'Int n = "three";
print(n)'
refused wrong-type FLET1215
program unknown-member 'String s = "a";
print(s.size())'
refused unknown-member FLET1218
program string-slice 'String s = "abcdef";
print(s[1:3])'
refused string-slice FLET2503
program join-never-string 'fun show(): String {
    var n = 1;
    return "count: " + n;
}
print(show())'
refused join-never-string FLET1224
program substring-past-end 'String w = "abc";
print(w.substring(1, w.length))'
refused substring-past-end FLET3002
program join-at-top-level 'var n = 1;
print("count: " + n)'
refused join-at-top-level FLET1224
program divide-by-literal-zero 'print(10 / 0)'
refused divide-by-literal-zero FLET2002

# ── compiles, runs, the null narrowed ──
program null-narrowed 'fun find(n: Int): String? { return if (n > 0) "yes" else null; }
String? s = find(1);
if (s != null) { print(s.length); }'
runs null-narrowed 3

# ── compiles, then fails when it runs (natively) ──
program map-key 'Map<String, Int> m = {"a": 1};
String k = "b";
print(m[k])'
fails map-key FLET2502
program divide-by-variable 'fun half(d: Int): Int { return 10 / d; }
print(half(0))'
fails divide-by-variable FLET2002
program list-index 'List<Int> xs = [1, 2];
Int i = 5;
print(xs[i])'
fails list-index FLET2501
program cast 'Any a = "x";
Int n = a as Int;
print(n)'
fails cast FLET2012
program float-to-int 'Float f = 10000000000000000000000.0;
print(Int(f))'
fails float-to-int FLET2009
program overflow 'Int big = 9223372036854775807;
Int one = 1;
print(big + one)'
fails overflow FLET2003
program read-missing 'include std.fs as fs;
print(fs.readText("no-such-file.txt"))'
fails read-missing FLET3005
program substring-bounds 'String w = "abc";
Int n = 5;
print(w.substring(1, n))'
fails substring-bounds FLET3002

program any-argument 'fun one(n: Int): Int { return n; }
Any a = "x";
print(one(a))'
fails any-argument FLET2005
program any-field 'class Box { var n: Int = 1; }
Any a = "x";
const b = Box();
b.n = a;
print(b.n)'
fails any-field FLET2403
program end-without-return 'fun f(n: Int): Int {
    if (n > 0) { return 1; }
}
print(f(0))'
fails end-without-return FLET2006

# ── known gaps: compiles, and runs wrongly or fails although it could have been refused ──
program future-not-awaited 'async fun f(): Int { return 1; }
f()
print("done")'
runs future-not-awaited done

# ── the project's own code is held to its project.pad: a host module whose capability it does not grant is refused ──
mkdir -p nocap
printf 'project nocap {\n    include std\n}\n' > nocap/project.pad
printf 'include std.fs as fs;\nprint(fs.readText("x.txt"))\n' > nocap/main.flet
(cd nocap && timeout 120 "$frog" check --no-fix --format agent main.flet > ../nocap.check 2>&1)
check "refused: a host module whose capability project.pad does not grant (FLET4202)" sh -c "! grep -q '^OK main.flet' nocap.check && grep -q ' FLET4202 ' nocap.check"

# ── the AI pack carries the page: installer/ai/assemble.sh on a checkout made of the files it needs ──
fake=$work/checkout
mkdir -p "$fake/installer/ai/examples" "$fake/Tools/FrogletEvals/text" "$fake/Tools/FrogletEvals/starters" "$fake/Docs/froglet"
cp "$root/installer/ai/README.md" "$fake/installer/ai/README.md"
printf 'rules\n' > "$fake/Tools/FrogletEvals/text/froglet-rules.md"
cp "$root/Docs/froglet/guarantees.md" "$fake/Docs/froglet/guarantees.md"
sh "$root/installer/ai/assemble.sh" "$fake" "$work/ai" > /dev/null 2>&1
check "the AI pack: guarantees.md copied" cmp -s "$work/ai/guarantees.md" "$root/Docs/froglet/guarantees.md"
check "the AI pack: its README names it" grep -q 'guarantees.md' "$work/ai/README.md"
echo "$passed of $total checks passed"
[ "$passed" = "$total" ]
