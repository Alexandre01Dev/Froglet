#!/usr/bin/env bash
# Proves that the library-syntax slots (FROGLET_SPEC.md §15.1, Extensions/LibrarySlotsPass.flet) are general: the test
# package demo.trace (tests/fixtures/demo.trace), which is not std.contracts, brings a function clause `traced` (the
# function prints its name on entry) and a module declaration `constant NAME = value` (a `const`). A project installs
# it with `extensions = ["demo.trace/froglet-package.json"]`; then, like std.contracts' syntax:
# on with `syntax = [demo.trace]` or `import demo.trace.* with syntax`; off otherwise (FLET1709, naming both); denied
# by `syntax.deny` (FLET1759, and FLET1760 on `with syntax`); declined in one file by `without syntax`. It also checks
# the line numbers after a lowered form, a lowering's problem at its place, two features in one file (with
# std.contracts), that each form is lowered once (the pass is idempotent), misplaced forms (FLET1710), a function inside
# another lowered first, a feature with no lowering compiled in (FLET1601), and that the copy of std.contracts' manifest
# in Extensions/LibrarySlotsRegistry.flet is the file's.
#
#   Tools/FletSelfHost/tests/library_slots.sh <native frog> <work folder> [<FletVm binary>]
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <FletVm binary>: Tools/FletVm
# built natively; without it the FletVm checks are skipped, and said. One `FAIL` line per failing check, then
# `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: library_slots.sh <native frog> <work folder> [<FletVm binary>]}
work=${2:?usage: library_slots.sh <native frog> <work folder> [<FletVm binary>]}
fletvm=${3:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
if [ -n "$fletvm" ]; then fletvm=$(cd "$(dirname "$fletvm")" && pwd)/$(basename "$fletvm"); fi
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home NO_COLOR=1
unset FROG_FLETVM
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff --strip-trailing-cr "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -4 "$work/$1.diff" | tr '\n' ' ')"; fi
}
# project <folder> <lines of project.pad inside the block>: a fresh project folder with demo.trace installed (its
# manifest, and the module `demo.trace` that `import demo.trace.*` names).
project() {
    rm -rf "$1"; mkdir -p "$1/demo.trace" "$1/demo"
    cp "$here/fixtures/demo.trace/froglet-package.json" "$1/demo.trace/froglet-package.json"
    printf 'export fun traceVersion(): Int {\n    return 1;\n}\n' > "$1/demo/trace.flet"
    printf 'project probe {\n    include std\n    extensions = ["demo.trace/froglet-package.json"]\n%s\n}\n' "$2" > "$1/project.pad"
}
# codes <folder> <file>: `frog check --no-fix` there, one line per diagnostic code, then the exit status.
codes() {
    (cd "$1" && timeout 300 "$frog" check --no-fix "$2" > "$1/check.out" 2>&1; echo "exit $?" >> "$1/check.out")
    { grep -oE '(error|warning) FLET[0-9]+' "$1/check.out" | sed 's/^[a-z]* //'; grep '^exit' "$1/check.out"; } > "$1/codes.got"
}
# run <name> <folder> <file>: its output and exit status natively, and on FletVm when given.
run() {
    (cd "$2" && timeout 300 "$frog" run --gc-warning off "$3" > "$work/$1.llvm" 2>&1; echo "exit $?" >> "$work/$1.llvm")
    if [ -n "$fletvm" ]; then
        (cd "$2" && timeout 300 "$frog" build --bytecode "$3" -o "$work/$1.fletbc" > "$work/$1.bclog" 2>&1)
        FLETVM_FILE=$work/$1.fletbc timeout 30 "$fletvm" > "$work/$1.fletvm" 2>&1 < /dev/null
        echo "exit $?" >> "$work/$1.fletvm"
        sed 's/^error FLET/FLET/' "$work/$1.fletvm" > "$work/$1.vm-output"
    fi
}
same() { # same <name> <expected file>: native and FletVm against it
    local native=$2
    # Native runtime errors include the source frame. Verify every line,
    # including the location after both syntax passes.
    if [ -f "$2.native" ]; then native=$2.native; fi
    check "$1-llvm" "$work/$1.llvm" "$native"
    if [ -n "$fletvm" ]; then check "$1-fletvm" "$work/$1.vm-output" "$2"; fi
}
[ -n "$fletvm" ] || echo "skip fletvm: no FletVm binary given"
echo 1 > "$work/one.want"

# The program every case starts from: a constant written over three lines, a traced function, a call.
cat > "$work/main.flet" <<'FLET'
constant LIMIT = 10 +
    2 +
    3;

fun area(w: Int, h: Int): Int traced {
    return w * h;
}
print(area(LIMIT, 2));
print(area(1, 1));
FLET

# 1. On: the project's `syntax` names the package. The constant is a const, the function prints its name on entry,
#    once a call (the entry is lowered twice: the pass leaves its own output alone).
project "$work/on" "    syntax = [demo.trace]"
cp "$work/main.flet" "$work/on/main.flet"
run on "$work/on" main.flet
printf 'enter area\n30\nenter area\n1\nexit 0\n' > "$work/on.want"
same on "$work/on.want"

# 2. Off: installed but not turned on. FLET1709 at each form, naming both ways to turn it on.
project "$work/off" ""
cp "$work/main.flet" "$work/off/main.flet"
codes "$work/off" main.flet
printf 'FLET1709\nFLET1709\nexit 1\n' > "$work/off.want"
check off-refused "$work/off/codes.got" "$work/off.want"
{ grep -c "syntax = \[demo.trace\]" "$work/off/check.out"; grep -c "import demo.trace.\* with syntax" "$work/off/check.out"; } > "$work/off.names"
printf '2\n2\n' > "$work/off.names.want"
check off-names-both-ways "$work/off.names" "$work/off.names.want"
grep -oE 'main.flet:[0-9]+:[0-9]+' "$work/off/check.out" | sort -u > "$work/off.places"
printf 'main.flet:1:1\nmain.flet:5:31\n' > "$work/off.places.want"
check off-at-each-keyword "$work/off.places" "$work/off.places.want"

# 3. One file turns it on with `import demo.trace.* with syntax`, in a project that does not.
project "$work/file" ""
{ echo 'import demo.trace.* with syntax;'; cat "$work/main.flet"; } > "$work/file/main.flet"
run file "$work/file" main.flet
same file "$work/on.want"

# 4. Denied: `syntax.deny = [demo.trace]` refuses each form (FLET1759) and `with syntax` on the package (FLET1760).
project "$work/deny" "    syntax.deny = [demo.trace]"
cp "$work/main.flet" "$work/deny/main.flet"
codes "$work/deny" main.flet
printf 'FLET1759\nFLET1759\nexit 1\n' > "$work/deny.want"
check deny-refused "$work/deny/codes.got" "$work/deny.want"
{ echo 'import demo.trace.* with syntax;'; echo 'print(traceVersion());'; } > "$work/deny/with.flet"
codes "$work/deny" with.flet
printf 'FLET1760\nexit 1\n' > "$work/deny-with.want"
check deny-with-syntax "$work/deny/codes.got" "$work/deny-with.want"

# 5. Declined: a file of a project that turns it on writes `import demo.trace.* without syntax`.
project "$work/declined" "    syntax = [demo.trace]"
{ echo 'import demo.trace.* without syntax;'; cat "$work/main.flet"; } > "$work/declined/main.flet"
codes "$work/declined" main.flet
check declined "$work/declined/codes.got" "$work/off.want"
grep -c "without syntax' on line 1" "$work/declined/check.out" > "$work/declined.line"
echo 2 > "$work/declined.line.want"
check declined-names-the-line "$work/declined.line" "$work/declined.line.want"

# 6. Line numbers: after a constant lowered over three lines, a mistake on line 9 is reported on line 9.
project "$work/lines" "    syntax = [demo.trace]"
sed 's/print(area(1, 1));/print(arae(1, 1));/' "$work/main.flet" > "$work/lines/main.flet"
codes "$work/lines" main.flet
grep -oE 'main.flet:[0-9]+:[0-9]+' "$work/lines/check.out" | head -1 > "$work/lines.place"
echo 'main.flet:9:7' > "$work/lines.place.want"
check lines-kept "$work/lines.place" "$work/lines.place.want"

# 7. A lowering's problem is reported with its code at its place: a constant's name is written in capitals.
project "$work/problem" "    syntax = [demo.trace]"
printf 'print(1);\nconstant small = 3;\nprint(small);\n' > "$work/problem/main.flet"
codes "$work/problem" main.flet
printf 'FLET1710\nexit 1\n' > "$work/problem.want"
check problem-code "$work/problem/codes.got" "$work/problem.want"
grep -oE 'main.flet:[0-9]+:[0-9]+' "$work/problem/check.out" | head -1 > "$work/problem.place"
echo 'main.flet:2:10' > "$work/problem.place.want"
check problem-place "$work/problem.place" "$work/problem.place.want"

# 8. Two features in one file: std.contracts and demo.trace, on one function and in one class.
project "$work/two" "    syntax = [contracts, demo.trace]"
cat > "$work/two/main.flet" <<'FLET'
contract Small(x: Int) {
    x < 100
}

fun half(n: Int): Int
    requires n % 2 == 0
    traced
{
    return n / 2;
}

class Counter {
    var count: Int = 0;
    invariant this.count >= 0

    fun take(n: Int): Int traced requires Small(n) {
        this.count -= n;
        return this.count;
    }
}

print(half(8));
Counter counter = Counter();
counter.count = 5;
print(counter.take(2));
print(counter.take(4));
FLET
run two "$work/two" main.flet
cat > "$work/two.want" <<'WANT'
enter half
4
enter Counter.take
3
enter Counter.take
FLET2017: Counter.take(n = 4) breaks the invariant of Counter: this.count >= 0
exit 2
WANT
sed -e 's/^FLET/error FLET/' -e '/^exit /d' "$work/two.want" > "$work/two.want.native"
cat >> "$work/two.want.native" <<'WANT'
   --> main.flet:16:27
   |
16 |     fun take(n: Int): Int traced requires Small(n) {
   |                           ^^^^^^
error: Runtime error
exit 2
WANT
same two "$work/two.want"

# 9. Idempotent on a module that is not the entry: an imported module's traced function prints once a call.
project "$work/imported" "    syntax = [demo.trace]"
printf 'export fun twice(n: Int): Int traced {\n    return n * 2;\n}\n' > "$work/imported/helpers.flet"
printf 'import helpers.{twice};\nprint(twice(21));\n' > "$work/imported/main.flet"
run imported "$work/imported" main.flet
printf 'enter twice\n42\nexit 0\n' > "$work/imported.want"
same imported "$work/imported.want"

# 10. A descriptor's slot feature that no lowering of this compiler knows is FLET1601 where it is used.
project "$work/unknown" ""
printf 'project probe {\n    include std\n    extensions = ["demo.audit/froglet-package.json"]\n    syntax = [demo.audit]\n}\n' > "$work/unknown/project.pad"
mkdir -p "$work/unknown/demo.audit"
cat > "$work/unknown/demo.audit/froglet-package.json" <<'JSON'
{
  "schemaVersion": 1,
  "id": "demo.audit",
  "version": "1.0.0",
  "features": [
    {
      "name": "demo.audit.slots",
      "permissions": ["declarative", "lowering-code"],
      "syntaxes": [{ "id": "audited", "category": "function-clause", "keyword": "audited" }]
    }
  ]
}
JSON
printf 'fun f(): Int audited {\n    return 1;\n}\nprint(f());\n' > "$work/unknown/main.flet"
codes "$work/unknown" main.flet
printf 'FLET1601\nexit 1\n' > "$work/unknown.want"
check no-lowering "$work/unknown/codes.got" "$work/unknown.want"

# 11. Misplaced forms are FLET1710 at their keyword: a class member written as a function's clause, a module
#     declaration inside a block, a class member at module scope.
project "$work/misplaced" "    syntax = [contracts, demo.trace]"
cat > "$work/misplaced/main.flet" <<'FLET'
fun f(x: Int): Int invariant x > 0 {
    constant INNER = 1;
    return x;
}
invariant 1 > 0
print(f(1));
FLET
codes "$work/misplaced" main.flet
printf 'FLET1710\nFLET1710\nFLET1710\nexit 1\n' > "$work/misplaced.want"
check misplaced-refused "$work/misplaced/codes.got" "$work/misplaced.want"
grep -oE 'main.flet:[0-9]+:[0-9]+' "$work/misplaced/check.out" | sort -u > "$work/misplaced.places"
printf 'main.flet:1:20\nmain.flet:2:5\nmain.flet:5:1\n' > "$work/misplaced.places.want"
check misplaced-places "$work/misplaced.places" "$work/misplaced.places.want"

# 12. A function inside another is lowered first, by both features, and the outer one around its lowered text.
project "$work/nested" "    syntax = [contracts, demo.trace]"
cat > "$work/nested/main.flet" <<'FLET'
fun outer(x: Int): Int
    requires x > 0
{
    fun inner(y: Int): Int requires y > 1 traced {
        return y * 10;
    }
    return inner(x + 1);
}
print(outer(1));
print(outer(0));
FLET
run nested "$work/nested" main.flet
printf 'enter inner\n20\nFLET2016: outer(x = 0) breaks its requires: x > 0\nexit 2\n' > "$work/nested.want"
sed -e 's/^FLET/error FLET/' -e '/^exit /d' "$work/nested.want" > "$work/nested.want.native"
cat >> "$work/nested.want.native" <<'WANT'
  --> main.flet:2:5
  |
2 |     requires x > 0
  |     ^^^^^^^^^^^^^^
error: Runtime error
exit 2
WANT
same nested "$work/nested.want"

# 13. The copy of std.contracts' manifest compiled in is the bundled file, white space aside.
tr -d ' \t\r\n' < "$root/Tools/FletSelfHost/Bundled/std.contracts/froglet-package.json" > "$work/manifest.file"
grep '^const STD_CONTRACTS_MANIFEST = ' "$root/Tools/FletSelfHost/Extensions/LibrarySlotsRegistry.flet" |
    sed 's/^const STD_CONTRACTS_MANIFEST = "//; s/";[[:space:]]*$//; s/\\"/"/g' | tr -d '\r\n' > "$work/manifest.copy"
check manifest-copy "$work/manifest.copy" "$work/manifest.file"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
