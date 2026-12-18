#!/usr/bin/env bash
# Checks the tables of foreign forms in `frog fix` (Tools/FletSelfHost/Diagnostics/FixTable.flet, called from
# Tools/FrogCliSelfHost/src/Cli/Fix.flet), with the frog written in Froglet hosted on the C# frog's IL tier (as Fix.sh):
#
# - every row of Tools/FletSelfHost/Diagnostics/data/foreign-forms.tsv whose probe runs (`print`, `stmt`, `bare`) and
#   that `frog fix` repairs with certain repairs: its foreign probe, after `frog fix`, compiles and prints `expect`;
# - the same member name on a class of the user's is left alone; a repair that adds an error is undone and said so; a
#   file that compiles is byte for byte the same; `--skip`, `--only`, the project's `fix { skip = [...] }`, `--list`
#   and `--report`;
# - the example library Examples/Froglet/fix_table_library: its table repairs code that uses the library, leaves the
#   same spelling on another type alone, and its row aimed at a type that is not the library's is refused;
# - the bundled library std.http's table (Bundled/std.http/foreign-forms.tsv).
#
#   Tools/FrogCliSelfHost/tests/FixTable.sh <C# frog> <work folder> [--rows <first>-<last> | --rows none] [--frog <native frog>]
#
# <C# frog>: Tools/FrogCli/bin/Debug/net10.0/frog; it hosts the Froglet frog and runs the repaired probes. --rows takes
# the table's lines (the header is line 1), as foreign_forms.sh; `none` runs only the other checks. --frog runs a
# native frog built by selfcompile.sh instead of the hosted one. The rows run 150 per hosted process (two to five
# minutes each on a quiet machine). One line per check, then `N of N checks pass`; exit 0 when every check passes.
set -u
csfrog=$(cd "$(dirname "${1:?usage: FixTable.sh <C# frog> <work folder> [--rows a-b|none] [--frog <native frog>]}")" && pwd)/$(basename "$1")
work=${2:?usage: FixTable.sh <C# frog> <work folder> [--rows a-b|none] [--frog <native frog>]}
shift 2
rows=""; native=""
while [ $# -gt 0 ]; do
    case $1 in
        --rows) rows=$2; shift 2;;
        --frog) native=$(cd "$(dirname "$2")" && pwd)/$(basename "$2"); shift 2;;
        *) echo "unknown argument $1" >&2; exit 2;;
    esac
done
root=$(cd "$(dirname "$0")/../../.." && pwd)
table=$root/Tools/FletSelfHost/Diagnostics/data/foreign-forms.tsv
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "FixTable.sh: $work is not empty" >&2
    exit 2
fi
mkdir -p "$work/home"

# ── the CLI's sources, assembled as Tools/FrogCliSelfHost/assemble.ps1 does ──
src=$work/src
if [ -z "$native" ]; then
    mkdir -p "$src/Ccmel" "$src/Host" "$src/Llvm/Bytecode" "$src/Llvm/Ir"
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
    cat > "$src/project.pad" <<'PAD'
project frog_selfhost {
    version     = "0.1.0"
    froglet     = "0.1"
    include std
    capability process "Invoke clang/linker and run compiled programs"
    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, USERPROFILE, WINDIR, FROG_RUNTIME_GC_THRESHOLD
    capability fs "/"
}
PAD
fi

# frog_batch <name> <calls file>: runs each call of the file (a line: name|"arg", "arg"...) in one frog; the output of
# each is in $work/<name>.log after a line "=== <call name>", with a last line "exit <code>".
frog_batch() {
    local name=$1 calls=$2 log=$work/$1.log
    if [ -n "$native" ]; then
        : > "$log"
        while IFS= read -r c; do
            echo "=== ${c%%|*}" >> "$log"
            local args
            eval "args=(${c#*|})"
            args=("${args[@]//,/}")
            (cd "$work" && HOME="$work/home" USERPROFILE="$work/home" timeout 300 "$native" "${args[@]}" >> "$log" 2>&1; echo "exit $?" >> "$log")
        done < "$calls"
        return
    fi
    local boot=$src/${name}_boot.flet
    # The calls go in functions of 25: the IL tier refuses a module body over 32 KB of IL.
    {
        echo 'import Cli.Commands.{runCli};'
        local k=0 parts=0
        while IFS= read -r c; do
            if [ $((k % 25)) -eq 0 ]; then
                [ $k -gt 0 ] && echo '}'
                echo "fun part${parts}() {"
                parts=$((parts + 1))
            fi
            echo "    print(\"=== ${c%%|*}\");"
            echo "    print(\"exit \${runCli([${c#*|}])}\");"
            k=$((k + 1))
        done < "$calls"
        [ $k -gt 0 ] && echo '}'
        for ((p = 0; p < parts; p++)); do echo "part${p}();"; done
        echo 'print("=== end");'
    } > "$boot"
    (cd "$src" && USERPROFILE="$work/home" HOME="$work/home" timeout 690 "$csfrog" run --il "$(basename "$boot")" > "$log" 2>&1)
    grep -q '^=== end$' "$log" || echo "FixTable.sh: the hosted frog did not finish $name (log: $log)" >&2
}
section() { # <log> <call name>
    awk -v s="=== $2" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$1" |
        awk '/^warning FLET[0-9]+: /{skip=1; next} skip && (/^ *-->/ || /^ *[0-9]* *\|/ || /^$/){next} {skip=0; print}'
}

total=0
failed=0
check() { # <name> <condition as a command…>
    local name=$1; shift
    total=$((total + 1))
    if "$@" >/dev/null 2>&1; then echo "ok   $name"; else echo "FAIL $name"; failed=$((failed + 1)); fi
}

# ── 1. the rows of the core table ──
if [ "$rows" != "none" ]; then
    first=2; last=999999
    if [ -n "$rows" ]; then first=${rows%-*}; last=${rows#*-}; fi
    awk -F '\t' -v a="$first" -v b="$last" 'NR == 1 || (NR >= a && NR <= b) { print; next } { print "#" }' "$table" > "$work/table.tsv"
    awk -F '\t' -v out="$work/probes" -f "$root/Tools/FletSelfHost/tests/foreign_forms_probes.awk" "$work/table.tsv" > "$work/manifest.tsv" 2> /dev/null
    # The runnable rows: their foreign probe, its mode and its expected output.
    awk -F '\t' 'NR == 1 { for (i = 1; i <= NF; i++) col[$i] = i; next }
        /^#/ || NF < 3 { next }
        $col["probe"] ~ /^(print|stmt|bare)/ { print FNR "\t" $col["expect"] "\t" $col["foreign"] }' "$work/table.tsv" > "$work/runnable.tsv"
    cut -f1 "$work/runnable.tsv" | split -l 150 -d - "$work/rowbatch."
    for b in "$work"/rowbatch.*; do
        : > "$b.calls"
        while read -r r; do
            echo "$r|\"fix\", \"$work/probes/$r/f/main.flet\"" >> "$b.calls"
        done < "$b"
        frog_batch "$(basename "$b")" "$b.calls"
    done
    cat "$work"/rowbatch.*.log > "$work/rows.log" 2> /dev/null
    # Each row: what frog fix did, then the repaired probe run by the C# frog.
    : > "$work/rows.tsv"
    while IFS=$'\t' read -r r expect foreign; do
        out=$(section "$work/rows.log" "$r")
        applied=$(printf '%s\n' "$out" | grep -c '^fixed ')
        if printf '%s\n' "$out" | grep -q 'compiles after [0-9]* repair' && [ "$applied" -gt 0 ]; then
            status=repaired
        elif [ "$applied" -gt 0 ]; then
            status=partly
        elif printf '%s\n' "$out" | grep -q '^nothing to fix'; then
            status=accepted
        else
            status=left
        fi
        rules=$(printf '%s\n' "$out" | sed -n 's/^fixed [^ ]* \([A-Z0-9]*\) \([^ ]*\) \(.*\)$/\1 \2 \3/p' | tr '\n' ';')
        printf '%s\t%s\t%s\t%s\n' "$r" "$status" "$foreign" "$rules" >> "$work/rows.tsv"
    done < "$work/runnable.tsv"
    awk -F '\t' '$2 == "repaired" { print $1 }' "$work/rows.tsv" |
        xargs -P 3 -I{} sh -c 'cd "'"$work"'/probes/{}/f" && timeout 30 "'"$csfrog"'" run main.flet > run.txt 2>&1; true'
    while IFS=$'\t' read -r r status foreign rules; do
        [ "$status" = repaired ] || continue
        expect=$(awk -F '\t' -v r="$r" '$1 == r { print $2 }' "$work/runnable.tsv")
        want=$(printf '%b' "$(printf '%s' "$expect" | sed 's/\\\\/\\/g')")
        got=$(cat "$work/probes/$r/f/run.txt")
        if [ -z "$expect" ]; then
            check "row $r: $foreign, repaired ($rules), runs" grep -qv 'error' "$work/probes/$r/f/run.txt"
        else
            check "row $r: $foreign, repaired ($rules), prints $expect" test "$got" = "$want"
        fi
    done < "$work/rows.tsv"
    echo "rows: $(awk -F '\t' '{ n[$2]++ } END { for (k in n) printf "%s %d, ", k, n[k] }' "$work/rows.tsv")(table in $work/rows.tsv)"
fi

# ── 2. the other checks ──
f=$work/files
mkdir -p "$f/proj" "$f/lib"
# A member of List that no hint repairs: the core table's rule list.Add().
printf 'var xs = [3, 1, 2]\nxs.Add(4)\nprint(xs.length)\n' > "$f/list.flet"
printf 'var xs = [3, 1, 2]\nxs.add(4)\nprint(xs.length)\n' > "$f/list.expected"
# The same name on a class of the user's.
cat > "$f/user.flet" <<'X'
class Box {
    var n: Int = 0;
}
var b = Box()
b.Add(4)
print(b.n)
X
# A repair that adds an error: Add on a List<String> with an Int is undone.
printf 'List<String> names = ["a"]\nnames.Add(4)\nprint(names.length)\n' > "$f/undone.flet"
printf 'var total = 0\nfor (n in [1, 2, 3]) {\n    total += n\n}\nprint(total)\n' > "$f/clean.flet"
for x in skip1 skip2 only1 only2; do cp "$f/list.flet" "$f/$x.flet"; done
cat > "$f/report.flet" <<'X'
var xs = [3, 1, 2]
xs.Add(4)
List<String> names = ["a"]
names.Add(5)
print(xs.length, names.length)
X
cat > "$f/proj/project.pad" <<'X'
project skips_lists {
    version = "0.1.0"
    froglet = "0.1"
    fix {
        skip = [lists]
    }
}
X
cp "$f/list.flet" "$f/proj/main.flet"
# The example library, and two more files in its project: a row of its table aimed at a List (refused), and the
# library's name on another type.
cp -R "$root/Examples/Froglet/fix_table_library/." "$f/lib/"
printf 'var xs = [1, 2]\nxs.shuffle()\nprint(xs)\n' > "$f/lib/shuffle.flet"
# The bundled std.http's table: on its types, and not on a class of the user's that has the same member name.
cat > "$f/http.flet" <<'X'
include std.http;

fun hello(request: HttpRequest, response: HttpResponse): Void {
    response.setHeader("X-Frog", "1");
    response.text(request.getHeader("Host") ?? "none");
}

HttpServer server = HttpServer();
server.get("/", hello);
print(server.listening)
X
cat > "$f/http-other.flet" <<'X'
include std.http;

class Sender {
    var n: Int = 0;
}
var s = Sender()
s.setHeader("X-Frog", "1")
print(s.n)
X
# Repairs in a row: each one lets the parser or the checker reach the next error, which was hidden, not caused.
printf 'fun add(a: Int, b: Int) -> Int {\n    return a + b\n}\nprint(add(2, 3))\n' > "$f/arrow.flet"
printf 'def add(a: Int, b: Int) -> Int {\n    return a + b\n}\nprint(add(2, 3))\n' > "$f/defarrow.flet"
cat > "$f/ftype.flet" <<'X'
fun compose(f: (Int) -> Int, g: (Int) -> Int): (Int) -> Int {
    return fun(x: Int): Int { return f(g(x)); }
}
print(compose(fun(x: Int): Int { return x + 1; }, fun(x: Int): Int { return x * 2; })(5))
X
cat > "$f/klass.flet" <<'X'
class Counter {
    var count: Int = 0
    public void inc() {
        this.count += 1
    }
    int get() {
        return this.count
    }
}
var c = Counter()
c.inc()
print(c.get())
X
cat > "$f/header.flet" <<'X'
var xs = [1, 2, 3]
if xs.size > 2 {
    print("big")
}
print(xs.size)
X
cat > "$f/known.flet" <<'X'
fun known(phones: Map<string, string>, name: string): Bool {
    return phones.has(name)
}
print(known({"ann": "1"}, "ann"))
X
# The same hint on two classes of other names: one rule name.
cat > "$f/stock.flet" <<'X'
class Stock {
    var count: Int = 0
    fun add() {
        count += 1
    }
}
var s = Stock()
s.add()
print(s.count)
X
cat > "$f/ring.flet" <<'X'
class RingBuffer {
    var count: Int = 0
    fun add() {
        count += 1
    }
}
var r = RingBuffer()
r.add()
print(r.count)
X
# Rewrites that only look like a row's form (the audit of the judge's relaxations): a keyword the row deletes in another
# place, a keyword put for a word in another statement, a match arm's '=>', a List's rule on a Set.
cat > "$f/keepvar.flet" <<'X'
fun sign(neg: Bool, n: Int): Int {
    var r = if (neg) { -n } else { n }
    const g: String = if (neg) { "minus" } else { "plus" }
    print(g)
    return r
}
print(sign(true, 3))
X
cat > "$f/keepclass.flet" <<'X'
class Account:
    def deposit(self, amount):
        self.total = amount
X
cat > "$f/valfield.flet" <<'X'
class Square {
    val side: Int
    init(side: Int) {
        this.side = side
    }
}
print(Square(3).side)
X
cat > "$f/matcharm.flet" <<'X'
fun half(n: Int): Int {
    match (n % 2) {
        0 => return n / 2,
        _ => return -1
    }
}
print(half(4))
X
cat > "$f/setsort.flet" <<'X'
var st = Set<Int>()
st.add(3)
st.add(1)
var zs = sorted(st)
var copy = [...st]
print(zs, copy)
X
for x in keepvar keepclass valfield matcharm setsort; do cp "$f/$x.flet" "$f/$x.orig"; done
for x in user undone clean skip1 skip2 only1 report proj/main lib/meter lib/shuffle http-other; do cp "$f/$x.flet" "$f/$x.orig"; done
cat > "$work/calls" <<X
list|"fix", "$f/list.flet"
list-check|"check", "$f/list.flet"
user|"fix", "$f/user.flet"
undone|"fix", "$f/undone.flet"
clean|"fix", "$f/clean.flet"
skip1|"fix", "--skip", "lists", "$f/skip1.flet"
skip2|"fix", "--skip", "strings", "--skip", "lists", "$f/skip2.flet"
only1|"fix", "--only", "strings", "$f/only1.flet"
only2|"fix", "--only", "lists", "--only", "maps", "$f/only2.flet"
report|"fix", "--report", "$work/report.json", "$f/report.flet"
proj|"fix", "$f/proj"
proj-list|"fix", "--list", "$f/proj"
lib|"fix", "$f/lib"
lib-check|"check", "$f/lib/main.flet"
lib-list|"fix", "--list", "$f/lib"
http|"fix", "$f/http.flet"
http-check|"check", "$f/http.flet"
http-other|"fix", "$f/http-other.flet"
arrow|"fix", "$f/arrow.flet"
defarrow|"fix", "$f/defarrow.flet"
ftype|"fix", "$f/ftype.flet"
klass|"fix", "$f/klass.flet"
header|"fix", "$f/header.flet"
known|"fix", "$f/known.flet"
stock|"fix", "$f/stock.flet"
ring|"fix", "$f/ring.flet"
keepvar|"fix", "--dry-run", "$f/keepvar.flet"
keepclass|"fix", "--dry-run", "$f/keepclass.flet"
valfield|"fix", "--dry-run", "$f/valfield.flet"
matcharm|"fix", "--dry-run", "$f/matcharm.flet"
setsort|"fix", "--dry-run", "$f/setsort.flet"
X
frog_batch checks "$work/calls"
log=$work/checks.log
has() { section "$log" "$1" | grep -qF -- "$2"; }
lacks() { ! section "$log" "$1" | grep -qF -- "$2"; }
exits() { section "$log" "$1" | grep -qx "exit $2"; }

check "table: List.Add is repaired, with its category and rule" has list "fixed $f/list.flet:2 FLET1213 lists list.Add()"
check "table: the new line" has list "  + xs.add(4)"
check "table: the file is rewritten" cmp "$f/list.flet" "$f/list.expected"
check "table: frog check then passes" exits list-check 0
check "user's class: Add on a class of the user's is not rewritten" lacks user "fixed "
check "user's class: the compiler's message is left" has user "Class 'Box' has no method 'Add'"
check "user's class: the file is untouched" cmp "$f/user.flet" "$f/user.orig"
check "undone: the repair that adds an error is undone" has undone "undone $f/undone.flet:2 FLET1213 lists list.Add(): it adds FLET"
check "undone: the line it would have written is shown" has undone "  + names.add(4)"
check "undone: the file is untouched" cmp "$f/undone.flet" "$f/undone.orig"
check "undone: exit 1" exits undone 1
check "clean: one line" has clean "nothing to fix: $f/clean.flet compiles."
check "clean: the file is byte for byte the same" cmp "$f/clean.flet" "$f/clean.orig"
check "--skip lists: nothing applied" lacks skip1 "fixed "
check "--skip lists: the file is untouched" cmp "$f/skip1.flet" "$f/skip1.orig"
check "--skip twice: nothing applied" lacks skip2 "fixed "
check "--only strings: nothing applied to a list" lacks only1 "fixed "
check "--only strings: the file is untouched" cmp "$f/only1.flet" "$f/only1.orig"
check "--only lists --only maps: the list is repaired" has only2 "fixed $f/only2.flet:2 FLET1213 lists list.Add()"
check "report: written" test -s "$work/report.json"
check "report: the applied repair, with file, line, code, rule, category and library" grep -qF '{"status": "applied", "file": "'"$f/report.flet"'", "line": 2, "code": "FLET1213", "rule": "list.Add()", "category": "lists", "library": "core", "source": "table"' "$work/report.json"
check "report: the undone repair, with its reason" grep -qF '"status": "undone", "file": "'"$f/report.flet"'", "line": 4' "$work/report.json"
check "report: the reason of the undone repair" grep -qF '"reason": "it adds FLET' "$work/report.json"
check "report: the file keeps the undone line" grep -qxF 'names.Add(5)' "$f/report.flet"
check "project setting: fix { skip = [lists] } applies nothing" lacks proj "fixed "
check "project setting: the file is untouched" cmp "$f/proj/main.flet" "$f/proj/main.orig"
check "--list: the core categories, with their rules" has proj-list "  strings: "
check "--list: lists is off by the project" has proj-list "  lists: "
check "--list: and says why" grep -q "^  lists: .*, off (project.pad)$" <(section "$log" proj-list)
check "--list: strings is on" grep -q "^  strings: [0-9]* rules, and hints, core table, on$" <(section "$log" proj-list)
check "--list: the bundled library std.http and its sub-categories" grep -q "^  std.http.responses: [0-9]* rules\?, bundled library std.http, on$" <(section "$log" proj-list)
check "library: magnitude() repaired by geometry's table" has lib "fixed main.flet:6 FLET1403 geometry.vectors vec2.magnitude()"
check "library: the new line" has lib "  + print(a.length())"
check "library: add(w) repaired" has lib "  + print(a.plus(b).toString())"
check "library: a call of the library's function" has lib "  + print(distance(a, b))"
check "library: Vector2.Distance, a qualified call" has lib "fixed main.flet:10 FLET1202 geometry.points Vector2.Distance()"
check "library: main.flet compiles after the repairs" has lib "main.flet compiles after 5 repairs."
check "library: frog check then passes" exits lib-check 0
check "library: the same spelling on another type is left alone" cmp "$f/lib/meter.flet" "$f/lib/meter.orig"
check "library: its message is left" has lib "Class 'Meter' has no method 'magnitude'"
check "library: the row aimed at a List is refused" grep -q "^  refused in geometry (geometry/foreign-forms.tsv): line 10: 'List' is not a type of library geometry" <(section "$log" lib-list)
check "library: and does not rewrite xs.shuffle()" cmp "$f/lib/shuffle.flet" "$f/lib/shuffle.orig"
check "library: --list shows its categories" grep -q "^  geometry.vectors: [0-9]* rules, library geometry (geometry/foreign-forms.tsv), on$" <(section "$log" lib-list)
check "bundled: setHeader on an HttpResponse" has http "  + response.header(\"X-Frog\", \"1\");"
check "bundled: getHeader on an HttpRequest" has http "  + response.text(request.header(\"Host\") ?? \"none\");"
check "bundled: frog check then passes" exits http-check 0
check "bundled: setHeader on a class of the user's is left alone" cmp "$f/http-other.flet" "$f/http-other.orig"
fixes() { section "$log" "$1" | grep -c "^fixed $f/$1.flet:"; }
check "in a row: fun f(a: Int) -> Int, the return type after a colon" has arrow "fixed $f/arrow.flet:1 FLET1101 syntax hint.FLET1101.froglet-writes-a-functions-return-type"
check "in a row: fun f(a: Int) -> Int compiles" has arrow "$f/arrow.flet compiles after 1 repair."
check "in a row: def, then -> on the same line, the whole header in one fixed line" test "$(fixes defarrow)" = 1
check "in a row: def ... -> Int compiles" has defarrow "$f/defarrow.flet compiles after 1 repair."
check "in a row: three function types on one line, one fixed line" test "$(fixes ftype)" = 1
check "in a row: the function types compile" has ftype "$f/ftype.flet compiles after 1 repair."
check "in a row: a class whose members need public dropped, then fun, then fun" test "$(fixes klass)" = 3
check "in a row: the class compiles" has klass "$f/klass.flet compiles after 3 repairs."
check "in a row: size twice (the bare header compiles since 2026-12-18)" test "$(fixes header)" = 2
check "in a row: the header compiles" has header "$f/header.flet compiles after 2 repairs."
check "in a row: a type that once known reveals a member error" test "$(fixes known)" = 2
check "in a row: it compiles" has known "$f/known.flet compiles after 2 repairs."
check "in a row: no repair of these was undone" bash -c "! grep -q '^undone $f/\(arrow\|defarrow\|ftype\|klass\|header\|known\)' '$log'"
rulename() { section "$log" "$1" | sed -n "s|^fixed $f/$1.flet:4 FLET1202 names \\(hint[^ ]*\\).*|\\1|p"; }
check "rule names: one hint on two classes has one name ($(rulename stock))" test -n "$(rulename stock)" -a "$(rulename stock)" = "$(rulename ring)"
check "rule names: no class name in it" bash -c "! echo '$(rulename stock)' | grep -qi 'stock\\|ring'"
check "audit: a declaration's var is never deleted" lacks keepvar "  + r = if"
check "audit: a declaration's const is never deleted" lacks keepvar "  + g: String = if"
check "audit: a class keyword is never deleted" lacks keepclass "  + Account:"
check "audit: a field's val does not become const" lacks valfield "  + const side: Int"
check "audit: a match arm's => is left as it is" lacks matcharm "  + 0 -> return"
check "audit: a List's sorted copy is not applied on a Set" lacks setsort "fixed $f/setsort.flet:4"
check "audit: a spread of a Set is copied with toList(), not [:]" has setsort "  + var copy = st.toList()"
echo "$((total - failed)) of $total checks pass"
[ "$failed" -eq 0 ]
