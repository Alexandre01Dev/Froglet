#!/usr/bin/env bash
# PageUnits.sh <frog> <work folder>: a page's library built with --dev is cut into units, and a build writes again only what
# a change reaches (Cli/LibBuild.flet, FullUnits). After each change here, the library made from what was kept is, byte
# for byte, the one made from nothing; and a small host in C drives it as it drives the one built without --dev. Prints one
# line a check.
set -u
[ $# -ge 2 ] || { echo "usage: PageUnits.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "PageUnits.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$root HOME=$work
cd "$work" || exit 1
case $(uname -s) in Darwin) ext=dylib ;; *) ext=so ;; esac
all=0 bad=0
pass() { all=$((all + 1)); echo "ok    $1"; }
fail() { all=$((all + 1)); bad=$((bad + 1)); echo "FAIL  $1"; [ -z "${2:-}" ] || head -12 "$2"; }
check() { # check <what> <file shown when it fails> <command...>
    what=$1 shown=$2; shift 2
    if "$@" > /dev/null 2>&1; then pass "$what"; else fail "$what" "$shown"; fi
}

# The host of PageLibrary.sh, with the library built with --dev.
cp -R "$here"/page_library host
( cd host && "$frog" build --lib --dev page.flet --shared -o lib ) > lib.txt 2>&1
check "a page's library is built with --dev" lib.txt eval '[ -s host/lib/libpage.$ext ] && [ -s host/lib/page.h ]'
check "in units, with no module in its sources" lib.txt eval '[ -s host/lib/.work/unit_top.ll ] && [ ! -e host/lib/src/page.ll ]'
( cd host && "$frog" build --lib page.flet --shared -o other ) > other.txt 2>&1
for one in lib other; do
    ( cd host && ${CC:-clang} -O1 host.c -I$one -DFLETLLVM_PAGE=1 $one/libpage.$ext -Wl,-rpath,"$PWD/$one" -lm -o driven-$one && ./driven-$one ) > $one.out 2> $one.err
done
diff other.out lib.out > driven.diff
check "a host drives it as it drives the one built without --dev" driven.diff eval '[ -s lib.out ] && [ $(wc -l < lib.out) -gt 40 ] && cmp other.out lib.out'

mkdir -p app/ui && cd app || exit 1
printf 'project units {\n    include std\n    sources = "ui"\n    site    = "dist"\n}\n' > project.pad
cat > ui/app.moss <<'X'
style box { color: #112233; padding: 4px }
X
cat > ui/shapes.fletx <<'X'
export record Point { x: Int, y: Int }
export enum Shape { Dot, Circle(Float), Box(Float, Float) }
export class Count {
    var n: Int = 0;
    var name: String;
    init(name: String) { this.name = name; }
    fun up(by: Int): Int { this.n += by; return this.n; }
}
export fun area(s: Shape): Float {
    return match (s) { Shape.Dot => 0.0, Shape.Circle(r) => 3.0 * r * r, Shape.Box(w, h) => w * h };
}
export fun middle(a: Point, b: Point): Point { return Point(x: (a.x + b.x) / 2, y: (a.y + b.y) / 2); }
X
{ # enough functions for several units
    echo 'import shapes.{Point, Shape, Count, area, middle};'
    for i in $(seq 1 60); do
        echo "export fun f$i(a: Int): String { List<Int> xs = [a, $i]; Count c = Count(\"n$((i % 7))\"); for (x in xs) { c.up(x); }; return \"v$((i % 11)) \${c.n} \${c.name}\"; }"
    done
} > ui/many.fletx
cat > ui/app.fletx <<'X'
include std.dom;
include "app.moss" as s;
import shapes.{Point, Shape, Count, area, middle};
import many.{f1, f2, f33};
var total = 0;
fun Row(label: String): Node { return <p class={s.box}>{label} {f33(3)}</p>; }
export fun App(): Node {
    Count c = Count("clicks");
    return <main><Row label="one"/><Row label={f1(2)}/><button onClick={() -> { total += c.up(1); }}>{f2(4)}</button><i>{area(Shape.Circle(2.0))}</i><b>{middle(Point(x: 1, y: 2), Point(x: 3, y: 4)).x}</b></main>;
}
X
library=dist/.lily/froglet/libapp.$ext
build() { "$frog" build --lib --dev ui/app.fletx --shared > ../build.txt 2>&1; }
same() { # same <what>: what was kept, then from nothing
    FROG_CHECK_NATIVE_MODULE=1 build || { fail "$1: built" ../build.txt; return; }
    cp $library ../kept.$ext; (cd dist/.lily/froglet/.work && cat *.ll) > ../kept.ll
    rm -rf dist && build || { fail "$1: built from nothing" ../build.txt; return; }
    (cd dist/.lily/froglet/.work && cat *.ll) > ../made.ll
    if cmp -s $library ../kept.$ext && cmp -s ../kept.ll ../made.ll; then pass "$1"; else fail "$1: the library differs from one made from nothing"; fi
}
edit() { perl -0pi -e "$2" "ui/$1"; }
same "the first build"
written() { ls -l dist/.lily/froglet/.work/*.ll | awk '{ print $6, $7, $8, $9 }' | sort; }
touch -t 202001010000 dist/.lily/froglet/.work/*.ll; written > ../before.txt
edit many.fletx 's/"v5 /"w5 /'; build; written > ../after.txt
changed=$(diff ../before.txt ../after.txt | grep -c '^>')
check "a changed text writes few units ($changed of $(wc -l < ../after.txt | tr -d ' '))" ../after.txt test "$changed" -ge 1 -a "$changed" -le 3
same "a text changed"
edit many.fletx 's/\[a, 7\]/[a, 7007, 8]/'; same "a number changed, a list longer"
edit many.fletx 's/(export fun f9\()/export fun before9(s: String): Int { return s.length + 77; }\n$1/'; same "a function added in the middle"
edit many.fletx 's/export fun f12\(.*\n//'; same "a function removed"
edit many.fletx 's/(export fun f20\(.*\n)((?:.*\n)*?)(export fun f25\(.*\n)/$3$2$1/'; same "two functions exchanged"
edit shapes.fletx 's/var n: Int = 0;/var first: String = "x";\n    var n: Int = 0;/'; same "a field added before another"
edit shapes.fletx 's/    var first: String = "x";\n//'; same "and removed"
edit shapes.fletx 's/Dot, Circle\(Float\)/Dot, Line(Float, Int), Circle(Float)/; s/Shape.Dot => 0.0,/Shape.Dot => 0.0, Shape.Line(l, m) => l,/'; same "a variant added"
edit shapes.fletx 's/record Point \{ x: Int, y: Int \}/record Point { z: Int, x: Int, y: Int }/; s/Point\(x:/Point(z: 5, x:/'; edit app.fletx 's/Point\(x:/Point(z: 1, x:/g'; same "a field added to a record"
edit shapes.fletx 's/fun up\(by: Int\): Int/fun up(by: Int, twice: Bool = false): Int/; s/this.n \+= by;/this.n += if (twice) 2 * by else by;/'; same "a parameter added to a method"
edit shapes.fletx 's/(export fun area)/export fun unused(n: Int): Int { return n * 3; }\n$1/'; same "a function that nothing calls"
edit app.fletx 's/var total = 0;/var before = "b";\nvar total = 0;/; s/total \+= c.up\(1\);/total += c.up(1); before = before + "!";/'; same "a global before another, captured"
edit app.fletx 's/Count c = Count\("clicks"\);/Count c = Count("clicks"); Int step = 2;/; s/c.up\(1\)/c.up(step)/'; same "a closure that holds one more local"
edit app.fletx 's/<i>/<i class="thin">/'; same "a tag changed"
edit app.moss 's/4px/6px/'; same "a style changed"
edit app.moss 's/(style box)/style other { color: red }\n$1/'; same "a style added"
edit many.fletx 's/(export fun f30\(a: Int\)): String \{/$1: String { try { if (a > 99) { throw Error("E1", "far"); }; } catch (e: Error) { return e.code; };/'; same "a try added"
edit many.fletx 's/export fun f40\(a: Int\)/export fun f40(a: Any)/; s/(export fun f40.*)\[a, 40\]/$1\[40, 40\]/'; same "a parameter of any type"

# What is kept is used only as it was written.
build; printf 'x' >> dist/.lily/froglet/.work/unit_1.o; build
(cd dist/.lily/froglet/.work && cat *.ll) > ../kept.ll; cp $library ../kept.$ext; rm -rf dist; build
check "a kept object that was changed is made again" ../build.txt cmp $library ../kept.$ext
build; cp dist/.lily/froglet/.work/unit_1.o dist/.lily/froglet/.work/unit_2.o; touch -t 203801010000 dist/.lily/froglet/.work/*; build
check "so is one put in the place of another, whatever the dates say" ../build.txt cmp $library ../kept.$ext
"$frog" build --lib ui/app.fletx --shared > ../build.txt 2>&1
check "without --dev after it, the library is one unit, with its sources" ../build.txt eval '[ -s dist/.lily/froglet/src/app.ll ] && ! cmp -s $library ../kept.$ext'
build; check "and with --dev again, the same as before" ../build.txt eval 'cmp $library ../kept.$ext && [ ! -e dist/.lily/froglet/src/app.ll ]'

echo "PageUnits.sh: $((all - bad)) of $all"
[ "$bad" = 0 ]
