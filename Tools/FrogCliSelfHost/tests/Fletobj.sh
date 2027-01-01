#!/usr/bin/env bash
# fletobj (Tools/FletLlvm/runtime/fletobj.c), which writes the objects of `frog build` and links them in place of clang
# and lld on x86-64 Windows, and what frog does with it (Cli/NativeToolchain.flet, writeUnits, link). On one small
# program:
#   written     every unit written by fletobj, none compiled by clang; the program prints what clang's prints
#   changed     one function's body changed: its unit written again (and the initialization, whose constants changed), the
#               others reused; same bytes as from scratch
#   corrupted   a reused unit's object with a byte changed: written again, same bytes
#   refused     a fletobj that refuses every unit: clang compiles them, the program is right
#   broken      a fletobj that cannot run: clang compiles the units, the program is right
#   level       FROG_DEV_OPT=1: clang compiles the units, fletobj is not called
#   folder      a project folder with spaces
#   unnamed     a program that calls Windows' own libraries does not name the folder it was built in
#   linked      the first program was linked by fletobj, and imports kernel32.dll and ucrtbase.dll only
#   unlinked    an object fletobj does not link (not one of x86-64): said; with frog, lld then links the program (refused,
#               broken: that fletobj does not link either)
#   clang       --clang: no unit of fletobj's, no link of fletobj's, the same output
#   arguments   arguments with accents and another script reach the program
#   once        a loop that runs once: a remainder whose two sides are known only once the loop is gone
#   far         an index so large that no instruction can hold it: no unit refused
#   large       a sum of two constants too large for an instruction, which overflows, fails as it must
#   remainders  what a loop sets to remainders only, of sums and products: negative ones, and overflows, are seen
#   zeros       a program run a hundred times at once does what it does alone (the start-up code, the threads' data)
#   shapes      an IR with an instruction it does not know, one cut short and one missing: each said on its own line,
#               the good one beside them written
#   entered     a loop with two entries, one of them never taken, whose first block only the loop itself still leads to: that
#               block is kept, or goes when nothing leads there after all; linked by clang (FROGLET_CC) and run, the
#               answers are right. For ARM64 the unit is refused, so that clang compiles it
#   linux       -target linux-x64 and linux-arm64: an ELF object of that machine, which ld.lld, when it is beside clang
#               (FROGLET_CC), links into a position-independent program without a relocation in its code. That programs
#               run is FletobjProbes.sh's, on Linux
#
#   bash Tools/FrogCliSelfHost/tests/Fletobj.sh <native frog> [work folder]
#
# Last line: "Fletobj.sh: N of N cases". Elsewhere than on Windows: nothing to test, "0 of 0".
set -u
usage="usage: Fletobj.sh <native frog> [work folder]"
frog=${1:?$usage}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${2:-$(mktemp -d /tmp/fletobj.XXXXXX)}
if [ -z "${WINDIR:-}" ]; then
    echo "Fletobj.sh: 0 of 0 cases (not on Windows)"
    exit 0
fi
mkdir -p "$work"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT="$root"
export FROG_JOBS="${FROG_JOBS:-4}"
unset FROG_DEV_OPT FROG_NO_CACHE
cache="$work/home/.frog/cache/selfhost-rt"
rm -rf "$work/home" "$work/scratch" "$work/p" "$work/out"
mkdir -p "$work/scratch" "$cache" "$work/p" "$work/out"
passed=0
total=0

case_is() {
    # case_is <name> <0 when right> <what happened>
    total=$((total + 1))
    if [ "$2" = 0 ]; then
        passed=$((passed + 1))
        echo "ok   $1"
    else
        echo "FAIL $1: $3"
    fi
}

write_program() {
    # write_program <file> <body of square>
    cat > "$1" <<END
class Shape {
    var side: Int;
    init(side: Int) { this.side = side; }
    fun area(): Int { return square(this.side); }
}
fun square(x: Int): Int {
    return $2;
}
fun half(x: Float): Float {
    return x / 2.0;
}
fun scaled(i: Int): Float {
    // 2.0 waits, in its bits, while the loop of map runs.
    return 2.0 * [-1, -1].map(fun(v: Int): Float { return v * 1.25; })[i];
}
fun total(xs: List<Int>): Int {
    var sum = 0;
    for (x in xs) {
        sum += x;
    }
    return sum;
}
fun checked(n: Int): String {
    try {
        if (n > 2) {
            throw Error("BIG", "too big: \${n}");
        }
        return "fine";
    } catch (e: Error) {
        return e.message;
    }
}
fun main() {
    List<Shape> shapes = [Shape(3), Shape(4)];
    List<Int> areas = [];
    for (shape in shapes) {
        areas.add(shape.area());
    }
    print(total(areas), half(5.0), scaled(0), checked(1), checked(7));
}
END
}

build() {
    # build <log name> <source> [extra environment...]: in the cache, or in an empty one for the name scratch.
    local name="$1" source="$2" home="$work/home"
    shift 2
    [ "$name" = scratch ] && home="$work/scratch"
    env "$@" HOME="$home" USERPROFILE="$home" sh -c 'exec "$@" ${ADD:-}' sh "$frog" build --native --dev --verbose --chunks 2 --entry main \
        -o "$work/out/$name" "$source" > "$work/$name.log" 2>&1
}

line() {
    # line <log name> <words>: the first line of a build's log with these words.
    grep -m1 -F "$2" "$work/$1.log" | sed 's/^ *//' | tr -d '\r'
}

prints() {
    # prints <program> <text>
    [ "$("$work/out/$1.exe" 2>&1 | tr -d '\r')" = "$2" ]
}

right="25 2.5 -2.5 fine too big: 7"
write_program "$work/p/p.flet" "x * x"
build written "$work/p/p.flet"
units=$(ls -d "$cache"/work_p-* | head -1)
all=$(line written "fletobj wrote" | sed -E 's/fletobj wrote ([0-9]+) of ([0-9]+) objects/\1 \2/')
[ "${all% *}" = "${all#* }" ] && [ "${all% *}" -gt 3 ] && prints written "$right"
case_is written $? "$(line written "fletobj wrote") / $("$work/out/written.exe" 2>&1 | head -3)"

line written "linked by fletobj" | grep -q '^linked by fletobj in'
case_is linked $? "$(line written "linked")"
dlls=$(LC_ALL=C grep -aoiE '[a-z0-9_-]+\.dll' "$work/out/written.exe" | tr 'A-Z' 'a-z' | sort -u | tr '\n' ' ')
[ "$dlls" = "kernel32.dll ucrtbase.dll " ]
case_is imports $? "$dlls"

runs=$(seq 100 | xargs -P 16 -I{} sh -c '"$1" 2>&1 | tr -d "\r"' sh "$work/out/written.exe" | sort | uniq -c | sed 's/^ *//')
[ "$runs" = "100 $right" ]
case_is zeros $? "$runs"

cat > "$work/p/words.flet" <<'END'
include std.cli as cli;
fun main() {
    for (word in cli.args()) { print(word, word.length); }
}
END
build words "$work/p/words.flet"
[ "$("$work/out/words.exe" 'héhé' '' 'a b"c' 'Ωμ' | tr -d '\r' | tr '\n' '|')" = 'héhé 4| 0|a b"c 5|Ωμ 2|' ]
case_is arguments $? "$("$work/out/words.exe" 'héhé' '' 'a b"c' 'Ωμ')"

cat > "$work/p/once.flet" <<'END'
record Point { x: Int, name: String }
enum Mark { None, At(Point) }
class Holder {
    var point: Point;
    init(x: Int) { this.point = Point(x: x, name: "p"); }
}
fun once(kept: List<Point>) {
    // The loop runs once: what depends on i is worked out when compiling.
    for (i in 1..8) {
        kept[0] = [Holder(2), Holder(3)][i % 3].point;
        if (Mark.At(Point(x: 1, name: "q")) == Mark.None || -1.5 < 2.5) { break; }
    }
}
fun main() {
    List<Point> kept = [Point(x: 1, name: "a")];
    once(kept);
    print(kept[0].x);
}
END
build once "$work/p/once.flet"
prints once 3
case_is once $? "$("$work/out/once.exe" 2>&1 | head -3)"

cat > "$work/p/far.flet" <<'END'
fun far(xs: List<Int>): Int {
    try { return xs[9000000000]; } catch (e: Error) { return -1; }
}
fun main() {
    print(far([1, 2, 3]));
}
END
build far "$work/p/far.flet"
line far "fletobj wrote" | grep -q 'fletobj wrote \([0-9]*\) of \1 objects' && prints far -1
case_is far $? "$(tail -3 "$work/far.log")"

cat > "$work/p/large.flet" <<'END'
fun twice(): Int { return 9223372036854775807 + 9223372036854775807; }
fun lists(): Int { List<Int> xs = [9223372036854775807 + 9223372036854775807]; return xs.length; }
fun main() {
    try { print(twice()); } catch (e: Error) { print(e.code); }
    try { print(lists()); } catch (e: Error) { print(e.code); }
}
END
build large "$work/p/large.flet"
prints large $'FLET2003\nFLET2003'
case_is large $? "$("$work/out/large.exe" 2>&1 | head -3)"

cat > "$work/p/remainders.flet" <<'END'
fun walk(seed: Int, by: Int, n: Int): Int {
    var x = seed; var sum = 0;
    for (i in 0..n) { x = (x * 48271) % 2147483647; sum = (sum + x * by) % 1000003; }
    return sum;
}
fun fast(n: Int): Int {
    var x = 1; var sum = 0;
    for (i in 0..n) { x = (x * 48271 + i) % 2147483647; sum = (sum + x % 1000) % 97; }
    return sum;
}
fun back(n: Int): Int {
    var x = 5;
    for (i in 0..n) { x = (x * 7 - 100) % 1009; }
    return x;
}
fun wide(n: Int): Int {
    var x = 3;
    for (i in 0..n) { x = (x * 6700417) % 9000000000000000007; }
    return x;
}
fun main() {
    print(walk(1, 1, 1000), walk(-7, 1, 1000), walk(7, -3, 1000), fast(1000), back(1000), back(1001));
    try { print(wide(100)); } catch (e: Error) { print(e.code); }
}
END
build remainders "$work/p/remainders.flet"
prints remainders $'764120 -987371 -962107 78 -247 -820\nFLET2003'
case_is remainders $? "$("$work/out/remainders.exe" 2>&1 | head -3)"

write_program "$work/p/p.flet" "x * x + 1"
build changed "$work/p/p.flet"
build scratch "$work/p/p.flet"
line changed "fletobj wrote" | grep -qE '^fletobj wrote [12] of [12] objects' && prints changed "27 2.5 -2.5 fine too big: 7" \
    && cmp -s "$work/out/changed.exe" "$work/out/scratch.exe"
case_is changed $? "$(line changed "fletobj wrote") / $(line changed "LLVM objects")"

object=$(ls "$units"/unit_[0-9]*.o | head -1)
printf 'X' | dd of="$object" bs=1 seek=200 conv=notrunc 2> /dev/null
rm -rf "$cache/builds"
build corrupted "$work/p/p.flet"
[ "$(line corrupted "fletobj wrote")" = "fletobj wrote 1 of 1 objects" ] && cmp -s "$work/out/corrupted.exe" "$work/out/scratch.exe"
case_is corrupted $? "$(line corrupted "fletobj wrote")"

# A program of the same command line that refuses every unit, in the place of fletobj.
writer=$(ls "$cache"/fletobj-*.exe | head -1)
cp "$writer" "$work/fletobj.exe"
cat > "$work/refuse.flet" <<'END'
include std.cli as cli;
include std.fs as fs;
fun main() {
    List<String> words = cli.args();
    var list = "";
    var report = "";
    for (i in 0..words.length - 1) {
        if (words[i] == "-list") { list = words[i + 1]; }
        if (words[i] == "-report") { report = words[i + 1]; }
    }
    List<String> lines = [];
    String units = fs.readText(list);
    for (i in 0..units.length) {
        if (units.substring(i, 1) == "\n") { lines.add("refused by the test"); }
    }
    fs.writeText(report, lines.join("\n") + "\n");
}
main();
END
HOME="$work/home" USERPROFILE="$work/home" "$frog" build --native --dev -o "$work/refuse.exe" "$work/refuse.flet" > "$work/refuse.log" 2>&1
cp "$work/refuse.exe" "$writer"
rm -rf "$units" "$cache/builds"
build refused "$work/p/p.flet"
line refused "fletobj wrote" | grep -q '^fletobj wrote 0 of' && grep -q 'clang compiles unit_top.ll: fletobj refused by the test' "$work/refused.log" \
    && prints refused "27 2.5 -2.5 fine too big: 7"
case_is refused $? "$(line refused "fletobj") / $(tail -2 "$work/refuse.log")"

printf 'not a program' > "$writer"
rm -rf "$units" "$cache/builds"
build broken "$work/p/p.flet"
grep -q 'did not run: clang compiles the units' "$work/broken.log" && prints broken "27 2.5 -2.5 fine too big: 7"
case_is broken $? "$(tail -3 "$work/broken.log")"
cp "$work/fletobj.exe" "$writer"

rm -rf "$units" "$cache/builds"
build level "$work/p/p.flet" FROG_DEV_OPT=1
! grep -q 'fletobj wrote\|did not run' "$work/level.log" && prints level "27 2.5 -2.5 fine too big: 7"
case_is level $? "$(line level fletobj)"

build clang "$work/p/p.flet" ADD=--clang
! grep -q 'fletobj wrote\|by fletobj\|program: fletobj' "$work/clang.log" && prints clang "27 2.5 -2.5 fine too big: 7"
case_is clang $? "$(line clang fletobj)"

mkdir -p "$work/Mes programmes"
write_program "$work/Mes programmes/un essai.flet" "x"
build folder "$work/Mes programmes/un essai.flet"
line folder "fletobj wrote" | grep -q 'fletobj wrote' && ! line folder "fletobj wrote" | grep -q 'wrote 0 of' && prints folder "7 2.5 -2.5 fine too big: 7"
case_is folder $? "$(tail -3 "$work/folder.log")"

mkdir -p "$work/built zq7 here"
printf 'extern "kernel32" fun GetCurrentProcessId(): UInt32\nfun main() { print(Int(GetCurrentProcessId()) > 0); }\n' > "$work/built zq7 here/process.flet"
build unnamed "$work/built zq7 here/process.flet"
[ "$("$work/out/unnamed.exe" 2> /dev/null | tr -d '\r')" = true ] && ! grep -qaF "zq7" "$work/out/unnamed.exe"
case_is unnamed $? "$(tail -3 "$work/unnamed.log")"

cp "$units/unit_top.ll" "$work/good.ll"
sed 's/^  ret /  freeze /' "$work/good.ll" > "$work/unknown.ll"
awk '{ lines[NR] = $0; if ($0 ~ /^  ret /) last = NR } END { for (i = 1; i < last; i++) print lines[i] }' "$work/good.ll" > "$work/cut.ll"
place=$(cygpath -m "$work")
printf '%s\t%s\n' "$place/unknown.ll" "$place/unknown.o" "$place/good.ll" "$place/good.o" "$place/cut.ll" "$place/cut.o" \
    "$place/missing.ll" "$place/missing.o" > "$work/list.txt"
"$work/fletobj.exe" -j 2 -list "$place/list.txt" -report "$place/report.txt"
code=$?
said=$(cut -c1-7 "$work/report.txt" | tr -d '\r' | tr '\n' '|')
[ $code = 0 ] && [ "$said" = "refused|ok $(sha256sum "$work/good.o" | cut -c1-4)|refused|failed |" ]
case_is shapes $? "exit $code: $(cut -c1-120 "$work/report.txt")"

printf '%s\n' "$place/none.exe" "$place/good.o" "$place/list.txt" > "$work/link.txt"
printf 'an object of no machine, longer than the header of one\0' > "$work/list.txt"
"$work/fletobj.exe" -j 2 -link "$place/link.txt" -report "$place/report.txt"
code=$?
[ $code = 0 ] && grep -q '^unlinked not an object of x86-64 Windows' "$work/report.txt" && [ ! -e "$work/none.exe" ]
case_is unlinked $? "exit $code: $(cut -c1-120 "$work/report.txt")"

lld=$(dirname "${FROGLET_CC:-none/clang}")/ld.lld
right=0
for machine in x64:3e00 arm64:b700; do
    "$work/fletobj.exe" -target linux-${machine%:*} "$place/good.ll" "$place/good.elf" 2> "$work/linux.log"
    code=$?
    kind=$(od -An -tx1 -N20 "$work/good.elf" | tr -d ' \n')
    [ $code = 0 ] && [ "$kind" = 7f454c460201010000000000000000000100${machine#*:} ] || right=1
    if [ $right = 0 ] && [ -x "$lld" ]; then
        "$lld" -pie -z text -e 0 --unresolved-symbols=ignore-all "$place/good.elf" -o "$place/good.pie" > "$work/linux.log" 2>&1 \
            || right=1
    fi
    [ $right = 0 ] || break
done
case_is linux $right "$machine: exit $code, $kind: $(head -3 "$work/linux.log")"

# entered_ir <name> <what the loop's test %x3 is, one instruction a line>: %m is written before %x, which alone still leads to it.
entered_ir() {
    cat <<END
declare void @touch()

define i64 @$1(i64 %p, i64 %c) {
entry:
  %v = alloca i64
  %w = alloca i64
  %u = alloca i64
  store i64 0, ptr %v
  store i64 7, ptr %w
  store i64 0, ptr %u
  %e = icmp sgt i64 %c, 100
  br i1 %e, label %b, label %a
b:
  store i64 5, ptr %v
  store i64 1, ptr %w
  br label %x
a:
  store i64 1000, ptr %v
  %z = load i64, ptr %u
  %t = icmp ne i64 %z, 0
  br i1 %t, label %m, label %out
m:
  %m1 = load i64, ptr %v
  %m2 = add i64 %m1, 10
  store i64 %m2, ptr %v
  br label %x
x:
  call void @touch()
  %x1 = load i64, ptr %v
  %x2 = add i64 %x1, 1
  store i64 %x2, ptr %v
$2
  br i1 %x3, label %m, label %out
out:
  %r1 = load i64, ptr %v
  %r2 = load i64, ptr %w
  %r3 = mul i64 %r1, %r2
  ret i64 %r3
}
END
}
entered_ir late '  %x3 = icmp slt i64 %x2, %p' > "$work/late.ll"
entered_ir never '  %x4 = load i64, ptr %u
  %x3 = icmp ne i64 %x4, 0' > "$work/never.ll"
cat > "$work/entered.c" <<'END'
#include <stdio.h>
long long late(long long, long long), never(long long, long long);
static int touched;
void touch(void) { touched++; }
static long long loop(long long p, long long c, int again) {
    long long v = 1000, w = 7;
    if (c > 100) {
        v = 5;
        w = 1;
        while (++v < p && again) v += 10;
    }
    return v * w;
}
int main(void) {
    int wrong = 0;
    for (long long p = -20; p < 200; p++)
        for (long long c = 98; c < 104; c++) wrong += (late(p, c) != loop(p, c, 1)) + (never(p, c) != loop(p, c, 0));
    printf("%d wrong\n", wrong);
    return wrong != 0;
}
END
right=0
said=""
for name in late never; do
    "$work/fletobj.exe" "$place/$name.ll" "$place/$name.o" 2> "$work/entered.log" || right=1
    "$work/fletobj.exe" -target linux-arm64 "$place/$name.ll" "$place/$name.elf" 2> "$work/entered.log" && right=1
    grep -q 'a loop entered from its own end only' "$work/entered.log" || right=1
done
if [ $right = 0 ] && [ -x "${FROGLET_CC:-}" ]; then
    "$FROGLET_CC" -w "$place/entered.c" "$place/late.o" "$place/never.o" -o "$place/entered.exe" > "$work/entered.log" 2>&1 \
        && said=$("$work/entered.exe" | tr -d '\r') && [ "$said" = "0 wrong" ] || right=1
fi
case_is entered $right "$said $(head -3 "$work/entered.log")"

echo "Fletobj.sh: $passed of $total cases"
[ "$passed" = "$total" ]
