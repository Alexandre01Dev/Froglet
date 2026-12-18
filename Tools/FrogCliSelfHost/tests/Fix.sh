#!/usr/bin/env bash
# Checks `frog fix` (Tools/FrogCliSelfHost/src/Cli/Fix.flet, step P3.6) of the frog written in Froglet: a file that
# compiles stays byte for byte, a certain repair is applied, a repair to check is printed and not applied, a file that
# needs too many repairs is refused and left as it was, --dry-run writes nothing, and a project folder. The CLI runs
# hosted on the C# frog's IL tier, as in FirstUse.sh: the script assembles the CLI's sources into the work folder and
# calls Cli.Commands.runCli from one program.
#
#   Tools/FrogCliSelfHost/tests/Fix.sh <C# frog> <work folder>
#
# <C# frog>: Tools/FrogCli/bin/Debug/net10.0/frog (dotnet build Tools/FrogCli -c Debug). <work folder>: a new or empty
# folder; it keeps the assembled sources, the files and run.log. Takes two to four minutes. Exit 0 when every check
# passes.
set -u
csfrog=$(cd "$(dirname "${1:?usage: Fix.sh <C# frog> <work folder>}")" && pwd)/$(basename "$1")
work=${2:?usage: Fix.sh <C# frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "Fix.sh: $work is not empty" >&2
    exit 2
fi

# ── the CLI's sources, assembled as Tools/FrogCliSelfHost/assemble.ps1 does ──
src=$work/src
mkdir -p "$src/Ccmel" "$src/Llvm/Bytecode" "$src/Llvm/Ir"
for d in "$root"/Tools/FletSelfHost/*/; do
    case $(basename "$d") in build|bin|obj|tests) ;; *) cp -R "$d" "$src/" ;; esac
done
cp "$root"/Tools/FletSelfHost/CompileDriver.flet "$root"/Tools/FletSelfHost/Driver.flet "$src/"
cp "$root"/Tools/Ccmel/src/Ccmel/ByteSink.flet "$root"/Tools/Ccmel/src/Ccmel/BytecodeWriter.flet "$src/Ccmel/"
cp "$root"/Tools/Ccmel/src/Host/Numbers.flet "$src/Host/"
for f in Bytecode/ByteSource.flet Bytecode/Module.flet Bytecode/OpCode.flet Ir/FullEmitter.flet; do
    sed -e 's/import Bytecode\./import Llvm.Bytecode./g' -e 's/import Ir\./import Llvm.Ir./g' \
        "$root/Tools/FletLlvm/$f" > "$src/Llvm/$f"
done
cp -R "$root"/Tools/FrogCliSelfHost/src/* "$src/"
rm -f "$src/Bench.flet"
sed -i 's/^    capability process .*/&\n    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, USERPROFILE, WINDIR, FROG_RUNTIME_GC_THRESHOLD\n    capability fs "\/"/' "$src/project.pad"

# ── the files ──
f=$work/files
mkdir -p "$f/project/lib"
cat > "$f/compiles.flet" <<'X'
// Already Froglet.
var total = 0
for (n in [1, 2, 3]) {
    total += n
}
print(total)
X
cat > "$f/certain.flet" <<'X'
var cart = ["pen", "ink"]
print("${cart.size} items")
X
printf 'var cart = ["pen", "ink"]\nprint("${cart.length} items")\n' > "$f/certain.expected"
cat > "$f/tocheck.flet" <<'X'
fun banner(name: String): String {
    return "== " + name + " =="
}
Map<String, String> capitals = {"fr": "Paris"}
print(banner(capitals.get("fr")))
X
# Six kinds of repair (more than five): refused. The same repair six times is one kind: repeated.flet is repaired.
# Another language's syntax and type names count as one kind (syntaxmany.flet, below), so the six kinds here are
# members and names of other libraries.
cat > "$f/toomany.flet" <<'X'
var xs = [1, 2]
xs.Add(3)
var s = "frog"
print(s.length())
var m = {"a": 1}
m.put("b", 2)
var n = Math.max(3, 4)
var o: String? = nil
var st = Set<Int>()
print(st.size(), xs.size, n, o)
X
# Another language's syntax on every line, more than five rules and twenty repairs: one kind, repaired. Its two bare
# `for` loops compile since 2026-12-18 (shortcuts.bare-condition); `s` and `t` keep the count at twenty.
cat > "$f/syntaxmany.flet" <<'X'
fn sum_to(n: int) -> int {
    let mut total = 0
    for i in 0..n {
        total += i
    }
    return total
}
fn double_all(xs: List<int>) -> List<int> {
    let mut out = List<int>()
    for x in xs {
        out.add(x * 2)
    }
    return out
}
let a = sum_to(4)
let b = sum_to(5)
let c = sum_to(6)
let d = double_all([a, b, c])
let e = 1
let g = 2
let h = 3
let j = 4
let k = 5
let l = 6
let p = 7
let q = 8
let r = 9
let s = 10
let t = 11
print(d, e + g + h + j + k + l + p + q + r + s + t)
X
cat > "$f/repeated.flet" <<'X'
var xs = [1, 2, 3]
print(xs.size)
print(xs.size + 1)
print(xs.size + 2)
print(xs.size + 3)
print(xs.size + 4)
print(xs.size + 5)
X
cp "$f/certain.flet" "$f/dry.flet"
# The rules ported from the harness's repair box: five certain repairs (the most a file may need), over three rounds.
cat > "$f/ported.flet" <<'X'
enum class Color { Red, Green }
enum Shape { Circle(radius: Float), Square(side: Float) }
fun positive(x: Int): Boolean { return x > 0 }
let start = 2
List<Int> xs = [1]
xs = []
xs.add(start)
print(positive(start))
print(xs.length)
X
cat > "$f/ported.expected" <<'X'
enum Color { Red, Green }
enum Shape { Circle(Float), Square(Float) }
fun positive(x: Int): Bool { return x > 0 }
var start = 2
List<Int> xs = [1]
xs = List<Int>()
xs.add(start)
print(positive(start))
print(xs.length)
X
# And the two ported rules that are to check.
cat > "$f/ported-check.flet" <<'X'
fun pair(): List<Int> {
    var a = 1
    var b = 2
    return [a, b]
}
print(pair())
fun count() {
    total = 0
    total = total + 1
    print(total)
}
count()
X
cat > "$f/foreign1.flet" <<'X'
class Square {
    val side: Int

    init(side: Int) {
        this.side = side
    }

    open fun area(): Int {
        return this.side * this.side
    }
}

fn twice(n: i32) -> i32 {
    total: Int = n * 2
    return total
}

pub fn label(sq: Square, names: Vec<String>) -> Option<String> {
    if (names.length == 0) {
        return null
    }
    return "${names[0]}: ${sq.area()}"
}

func half(n int) int {
    return n / 2
}

fun apply(f: fn(i64) -> i64, x: i64) -> i64 {
    return f(x)
}

print(twice(21))
print(label(Square(3), ["sq"]) ?? "none")
print(half(9))
print(apply(fun(v: Int): Int { return v + 1 }, 4))
X
# A bare `if c {` compiles since 2026-12-18 (shortcuts.bare-condition); in a project that denies it, `frog fix` writes
# the parentheses. foreign2 and foreign2b live in such a project.
mkdir -p "$f/bare"
cat > "$f/bare/project.pad" <<'X'
project bare {
    include std
    syntax.deny = [shortcuts.bare-condition]
}
X
cat > "$f/bare/foreign2.flet" <<'X'
enum Light {
    Red,
    Green
}

fun wait(light: Light): Int {
    return match light {
        Light.Red => 30,
        Light.Green => 20
    }
}

fun longest(words: List<String>): Int {
    var best = 0
    for (w in words) {
        if w.length > best {
            best = w.length
        }
    }
    return best
}

print(wait(Light.Red))
print(longest(["ab", "frog"]))
X
cat > "$f/bare/foreign2b.flet" <<'X'
fun f(words: List<String>): Int {
    var n = 0
    for (w in words) {
        if len(w) >= 2 {
            n += 1
        }
    }
    return n
}
print(f(["a", "bcd"]))
X
cat > "$f/foreign3.flet" <<'X'
fun absolute(x: Int): Int {
    var a = if (x < 0) { -x } else { x }
    return a
}

fun grade(score: Int): String {
    return if (score >= 90) { "A" } else if (score >= 70) { "B" } else { "C" }
}

fun area(w: Int, h: Int): Int = w * h

fun inside(x: Int, low: Int, high: Int): Bool {
    var done = false
    if (x >= low and x < high and not done) {
        return true
    }
    return false
}

print(absolute(-4))
print(grade(75))
print(area(3, 4))
print(inside(5, 0, 10))
X
cat > "$f/foreignB10.flet" <<'X'
class Stock {
    var counts: Map<String, Int> = {}

    fun add(name: String, n: Int) {
        held = counts.get(name) ?? 0
        counts.put(name, held + n)
    }

    fun total(): Int {
        var sum = 0
        for (k in this.counts) {
            sum += this.counts[k]
        }
        return sum
    }
}

fun lookup(m: Map<String, Int>, key: String): Int {
    v = m.get(key) ?? -1
    return v
}

var s = Stock()
s.add("apple", 3)
s.add("apple", 2)
print(s.total())
print(lookup({"a": 1}, "b"))
X
# A chained repair has one link: a field reached with this. whose line then shows two foreign members is left.
cat > "$f/chain2.flet" <<'X'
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
# The pair of a chained repair stops when either category is skipped; the report names both rules.
cat > "$f/chainskip.flet" <<'X'
class Stock {
    var counts: Map<String, Int> = {}

    fun add(name: String, n: Int) {
        held = counts.get(name) ?? 0
        counts.put(name, held + n)
    }

    fun total(): Int {
        var sum = 0
        for (k in this.counts) {
            sum += this.counts[k]
        }
        return sum
    }
}

fun lookup(m: Map<String, Int>, key: String): Int {
    v = m.get(key) ?? -1
    return v
}

var s = Stock()
s.add("apple", 3)
s.add("apple", 2)
print(s.total())
print(lookup({"a": 1}, "b"))
X
cp "$f/chainskip.flet" "$f/chainrep.flet"
cp "$f/chain2.flet" "$f/chain2.orig"
cat > "$f/keysfor.flet" <<'X'
var stock = {"pens": 3, "cups": 5};
for (item in stock.keys()) {
    print(item);
}
var names = "";
for (item in stock.keys()) {
    names = names + item + ";";
}
print(names);
X
cat > "$f/project/project.pad" <<'X'
project fixme {
    version = "0.1.0"
    froglet = "0.1"
}
X
cp "$f/compiles.flet" "$f/project/main.flet"
# Two repairs in one file, over two rounds (a parse error first, then a checker error), with Windows line ends.
printf 'let mut count = 0\r\nvar word = "frog"\r\ncount = word.length()\r\nprint(count)\r\n' > "$f/project/lib/count.flet"
printf 'var count = 0\r\nvar word = "frog"\r\ncount = word.length\r\nprint(count)\r\n' > "$f/project/lib/count.expected"
for x in compiles tocheck toomany syntaxmany dry ported-check repeated; do cp "$f/$x.flet" "$f/$x.orig"; done
cp "$f/project/main.flet" "$f/project/main.orig"

# ── one program: each call prints "=== <name>", then the CLI's output, then "exit <code>" ──
calls=(
    "help|\"help\""
    "compiles|\"fix\", \"$f/compiles.flet\""
    "certain|\"fix\", \"$f/certain.flet\""
    "tocheck|\"fix\", \"$f/tocheck.flet\""
    "toomany|\"fix\", \"$f/toomany.flet\""
    "syntaxmany|\"fix\", \"$f/syntaxmany.flet\""
    "repeated|\"fix\", \"$f/repeated.flet\""
    "dry|\"fix\", \"--dry-run\", \"$f/dry.flet\""
    "ported|\"fix\", \"$f/ported.flet\""
    "ported-check|\"fix\", \"$f/ported-check.flet\""
    "project|\"fix\", \"$f/project\""
    "project-again|\"fix\", \"$f/project\""
    "foreign1|\"fix\", \"$f/foreign1.flet\""
    "foreign2|\"fix\", \"$f/bare/foreign2.flet\""
    "foreign2b|\"fix\", \"$f/bare/foreign2b.flet\""
    "foreign3|\"fix\", \"$f/foreign3.flet\""
    "foreignB10|\"fix\", \"$f/foreignB10.flet\""
    "chain2|\"fix\", \"$f/chain2.flet\""
    "chainskip|\"fix\", \"--dry-run\", \"--skip\", \"maps\", \"$f/chainskip.flet\""
    "chainrep|\"fix\", \"--dry-run\", \"--report\", \"$f/chain.json\", \"$f/chainrep.flet\""
    "keysfor|\"fix\", \"$f/keysfor.flet\""
    "check-certain|\"check\", \"$f/certain.flet\""
)
boot=$src/fix_boot.flet
{
    echo 'import Cli.Commands.{runCli};'
    for c in "${calls[@]}"; do
        echo "print(\"=== ${c%%|*}\");"
        echo "print(\"exit \${runCli([${c#*|}])}\");"
    done
} > "$boot"
(cd "$src" && USERPROFILE="$work/home" HOME="$work/home" timeout 660 "$csfrog" run --il fix_boot.flet > "$work/run.log" 2>&1)
echo "hosted run exited $? (log: $work/run.log)"

section() {
    awk -v s="=== $1" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$work/run.log" |
        awk '/^warning FLET[0-9]+: /{skip=1; next} skip && (/^ *-->/ || /^ *[0-9]* *\|/ || /^$/){next} {skip=0; print}'
}
total=0
failed=0
check() { # <name> <condition as a command…>
    local name=$1; shift
    total=$((total + 1))
    if "$@" >/dev/null 2>&1; then echo "ok   $name"; else echo "FAIL $name"; failed=$((failed + 1)); fi
}
has() { section "$1" | grep -qF -- "$2"; }
lacks() { ! section "$1" | grep -qF -- "$2"; }
exits() { section "$1" | grep -qx "exit $2"; }
lines() { test "$(section "$1" | grep -vc '^exit ')" -eq "$2"; }

check "help: frog help lists fix" has help "fix <file|folder> [--dry-run]"
check "compiles: one line saying there is nothing to fix" lines compiles 1
check "compiles: that line" has compiles "nothing to fix: $f/compiles.flet compiles."
check "compiles: exit 0" exits compiles 0
check "compiles: the file is byte for byte the same" cmp "$f/compiles.flet" "$f/compiles.orig"
check "certain: prints the change with its line" has certain "fixed $f/certain.flet:2 FLET1213"
check "certain: the old line" has certain '  - print("${cart.size} items")'
check "certain: the new line" has certain '  + print("${cart.length} items")'
check "certain: says it compiles" has certain "compiles after 1 repair."
check "certain: exit 0" exits certain 0
check "certain: the file is rewritten" cmp "$f/certain.flet" "$f/certain.expected"
check "check after fix: the file is canonical Froglet" exits check-certain 0
check "to check: printed as not applied" has tocheck "to check $f/tocheck.flet:5 FLET1216, not applied:"
check "to check: with the line it would write" has tocheck '  + print(banner(capitals.get("fr", "")))'
check "to check: what still fails, in the agent format" has tocheck "$f/tocheck.flet:5:14 FLET1216 Argument for parameter 'name'"
check "to check: no write line repeated under it" lacks tocheck "  write: "
check "to check: exit 1" exits tocheck 1
check "to check: the file is untouched" cmp "$f/tocheck.flet" "$f/tocheck.orig"
check "too many: refused in one line" lines toomany 1
check "too many: as not being Froglet" has toomany "refused: $f/toomany.flet needs more than 5 kinds of repair (or 20 repairs), so it is not Froglet yet"
check "too many: exit 1" exits toomany 1
check "too many: the file is untouched" cmp "$f/toomany.flet" "$f/toomany.orig"
check "syntax: another language's syntax counts as one kind, not refused" lacks syntaxmany "refused:"
check "syntax: the file compiles after its 20 repairs" has syntaxmany "syntaxmany.flet compiles after 20 repairs."
check "syntax: exit 0" exits syntaxmany 0
check "repeated: one kind of repair six times is not refused" lacks repeated "refused:"
check "repeated: the six repairs applied" has repeated "compiles after 6 repairs."
check "repeated: exit 0" exits repeated 0
check "dry run: prints the change" has dry "  + print(\"\${cart.length} items\")"
check "dry run: says nothing is written" has dry "(dry run: nothing written)"
check "dry run: exit 0" exits dry 0
check "dry run: the file is untouched" cmp "$f/dry.flet" "$f/dry.orig"
check "ported: enum class" has ported "  + enum Color { Red, Green }"
check "ported: enum payload labels" has ported "  + enum Shape { Circle(Float), Square(Float) }"
check "ported: Boolean, let and a typed empty list" has ported "  + xs = List<Int>()"
check "ported: five repairs, and it compiles" has ported "compiles after 5 repairs."
check "ported: the file is rewritten" cmp "$f/ported.flet" "$f/ported.expected"
check "ported, to check: the cast of a list literal" has ported-check "  + return [a, b] as List<Int>"
check "ported, to check: var at the first assignment, now certain (a new name)" has ported-check "fixed $f/ported-check.flet:8 FLET1202"
check "ported, to check: exit 1" exits ported-check 1
check "ported, to check: the cast is not applied" grep -qF "    return [a, b]" "$f/ported-check.flet"
check "project: the refused file's two repairs, over two rounds" has project "fixed lib/count.flet:1 FLET1101"
check "project: the second one" has project "fixed lib/count.flet:3 FLET1213"
check "project: the file that compiles is not named" lacks project "main.flet"
check "project: exit 0" exits project 0
check "project: the file is rewritten, its line ends kept" cmp "$f/project/lib/count.flet" "$f/project/lib/count.expected"
check "project: the file that compiles is byte for byte the same" cmp "$f/project/main.flet" "$f/project/main.orig"
check "project: once fixed, nothing to fix" has project-again "nothing to fix: the 2 .flet files of $f/project compile."
check 'foreign syntax 1: compiles after its 8 repairs' has foreign1 'foreign1.flet compiles after 8 repairs.'
check 'foreign syntax 1: a Rust header in one repair' has foreign1 '  + fun twice(n: Int): Int {'
check 'foreign syntax 1: a typed local gets var' has foreign1 '  + var total: Int = n * 2'
check 'foreign syntax 1: a val field becomes var' has foreign1 '  + var side: Int'
check 'foreign1: the repaired file prints what it means' test "$(cd "$f" && HOME="$work/home" USERPROFILE="$work/home" timeout 120 "$csfrog" run foreign1.flet 2>&1)" = '42
sq: 9
4
5'
check 'foreign syntax 2: compiles after its 2 repairs' has foreign2 'foreign2.flet compiles after 2 repairs.'
check 'foreign syntax 2: a Rust match gets its brackets' has foreign2 '  + return match (light) {'
check 'foreign syntax 2: a bare if, denied by the project, gets its brackets' has foreign2 '  + if (w.length > best) {'
check 'foreign2: the repaired file prints what it means' test "$(cp "$f/bare/foreign2.flet" "$f/foreign2.flet" && cd "$f" && HOME="$work/home" USERPROFILE="$work/home" timeout 120 "$csfrog" run foreign2.flet 2>&1)" = '30
4'
check 'foreign syntax 2b: the brackets go on around an accepted len(), the bare if denied' has foreign2b '  + if (len(w) >= 2) {'
check 'foreign syntax 2b: compiles after its repair' has foreign2b 'foreign2b.flet compiles after 1 repair.'
check 'foreign2b: the repaired file prints what it means' test "$(cp "$f/bare/foreign2b.flet" "$f/foreign2b.flet" && cd "$f" && HOME="$work/home" USERPROFILE="$work/home" timeout 120 "$csfrog" run foreign2b.flet 2>&1)" = '1'
check 'foreign syntax 3: an if expression without braces' has foreign3 '  + var a = if (x < 0) -x else x'
check 'foreign syntax 3: an expression body as a block' has foreign3 '  + fun area(w: Int, h: Int): Int { return w * h }'
check 'foreign syntax 3: an else-if chain without braces' has foreign3 '  + return if (score >= 90) "A" else if (score >= 70) "B" else "C"'
check 'foreign3: the repaired file prints what it means' test "$(cd "$f" && HOME="$work/home" USERPROFILE="$work/home" timeout 120 "$csfrog" run foreign3.flet 2>&1)" = '4
B
12
true'
check 'names 1: a field gets this and its Map put in one change' has foreignB10 '  + this.counts[name] = (held + n)'
check 'names 1: a one-letter name is new when used again' has foreignB10 '  + var v = m.get(key) ?? -1'
check 'names 1: compiles after its repairs' has foreignB10 'foreignB10.flet compiles after 5 repairs.'
check 'foreignB10: the repaired file prints what it means' test "$(cd "$f" && HOME="$work/home" USERPROFILE="$work/home" timeout 120 "$csfrog" run foreignB10.flet 2>&1)" = '5
-1'
check "chain: two links needed, the field repair is undone and says why" has chain2 "undone $f/chain2.flet:5 FLET1202 names hint.FLET1202.is-a-field-of-a-method: it adds FLET1213 at line 5"
check "chain: that file is left as it was" cmp "$f/chain2.flet" "$f/chain2.orig"
check "chain: --skip maps stops the pair (the field repair is undone)" has chainskip "undone $f/chainskip.flet:6 FLET1202"
check "chain: --skip maps writes no map rule" lacks chainskip "map.put()"
check "chain: the dry run shows the second link with its rule" has chainrep "FLET1213 maps map.put()"
check "chain: the report names the first link" grep -qF "hint.FLET1202.is-a-field-of-a-method" "$f/chain.json"
check "chain: the report names the second link" grep -qF "map.put()" "$f/chain.json"
check 'maps 2: a for over keys() walks the map itself' has keysfor '  + for (item in stock) {'
check 'maps 2: both loops repaired, and it compiles' has keysfor 'keysfor.flet compiles after 2 repairs.'
check 'keysfor: the repaired file prints what it means' test "$(cd "$f" && HOME="$work/home" USERPROFILE="$work/home" timeout 120 "$csfrog" run keysfor.flet 2>&1)" = 'pens
cups
pens;cups;'
echo "$((total - failed)) of $total checks pass"
[ "$failed" -eq 0 ]
