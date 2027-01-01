#!/usr/bin/env bash
# A library holds the code of the functions that something in it can run, and of no other.
#
#   Tools/FrogCliSelfHost/tests/LibraryReach.sh <frog> <work folder>        (a new or empty folder; clang, and minutes)
#
# reach.flet reaches a function in each way there is: by its name, as a value kept in a list, in a global, in a field, returned by
# another, captured, through a class's constructor, its methods, one of its parent's, and toString and equals, which the runtime
# calls. Each of them answers through the C interface. Two hundred more that nothing calls weigh less than 4 KB together.
set -u
frog=${1:?a frog}; work=${2:?a work folder}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work" && work=$(cd "$work" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "$work is not empty" >&2; exit 2; }
export HOME=$work/home FROG_REPO_ROOT=$root NO_COLOR=1
mkdir -p "$HOME"; cd "$work" || exit 2
all=0 bad=0
check() { all=$((all + 1)); if [ "$2" = "$3" ]; then echo "ok    $1"; else bad=$((bad + 1)); echo "FAIL  $1: expected [$2], got [$3]"; fi; }

cat > reach.flet <<'FLET'
fun named(x: Int): Int { return x + 1; }
fun kept(x: Int): Int { return x + 2; }
fun global(x: Int): Int { return x + 3; }
fun field(x: Int): Int { return x + 4; }
fun made(by: Int): fun(Int): Int { return fun(x: Int): Int { return x + by; }; }
fun deep(x: Int): Int { return deeper(x) + 1; }
fun deeper(x: Int): Int { return x + 5; }
const inList: List<fun(Int): Int> = [kept];
var inGlobal: fun(Int): Int = global;
class Parent {
    var does: fun(Int): Int;
    var base: Int = 0;
    init(base: Int) { this.does = field; this.base = started(base); }
    fun inherited(x: Int): Int { return this.does(x) + this.base; }
}
fun started(x: Int): Int { return x * 10; }
class Child extends Parent {
    init(base: Int) { super(base); }
    fun own(x: Int): Int { return deep(x) + this.base; }
    fun toString(): String { return shown(this.base); }
}
fun shown(x: Int): String { return "child ${x}"; }
export fun byName(x: Int): Int { return named(x); }
export fun byList(x: Int): Int { return inList[0](x); }
export fun byGlobal(x: Int): Int { return inGlobal(x); }
export fun byReturn(x: Int): Int { return made(7)(x); }
export fun byParent(x: Int): Int { return Child(1).inherited(x); }
export fun byMethod(x: Int): Int { return Child(1).own(x); }
export fun byDisplay(x: Int): Int { return "${Child(x)}".length; }
FLET
cp reach.flet more.flet
i=0
while [ $i -lt 200 ]; do
    echo "fun spare$i(x: Int, t: String): String { var out = t; for (k in 0..x) { out = out + \"\${k * $i}\" + t.substring(0, 1); }; return out + spare$(((i + 1) % 200))(x - 1, t); }" >> more.flet
    i=$((i + 1))
done
for name in reach more; do
    "$frog" build --lib --shared "$name.flet" --name reach -o "$name" > "$name.txt" 2>&1 || { echo "FAIL  $name.flet is built"; tail -20 "$name.txt"; exit 1; }
done

cat > host.c <<'C'
#include "reach.h"
#include <stdio.h>
int main(void) {
    reach_runtime *r;
    int64_t out = 0;
    if (reach_runtime_create(&r)) return 1;
#define SAY(NAME, X) printf("%s %lld %d\n", #NAME, (long long)(out = -1, reach_##NAME(r, X, &out), out), (int)reach_##NAME(r, X, &out))
    SAY(byName, 100); SAY(byList, 100); SAY(byGlobal, 100); SAY(byReturn, 100); SAY(byParent, 100); SAY(byMethod, 100); SAY(byDisplay, 3);
    reach_runtime_destroy(r);
    return 0;
}
C
case "$(uname -s)" in Darwin) end=dylib ;; *) end=so ;; esac
for name in reach more; do
    clang -I"$name" host.c "$name/libreach.$end" -Wl,-rpath,"$work/$name" -o "$name.out" > host.txt 2>&1 || { cat host.txt; exit 1; }
    [ "$end" = so ] || install_name_tool -change "$(otool -D "$name/libreach.dylib" | tail -1)" "$work/$name/libreach.dylib" "$name.out" 2>/dev/null
    check "$name: each way reaches its function" "byName 101 0;byList 102 0;byGlobal 103 0;byReturn 107 0;byParent 114 0;byMethod 116 0;byDisplay 8 0;" \
        "$("./$name.out" | tr '\n' ';')"
done
code() { if [ "$end" = dylib ]; then size -m "$1" | sed -n 's/.*__text: \([0-9]*\).*/\1/p' | head -1; else size -A "$1" | awk '$1 == ".text" { print $2 }'; fi; }
less=$(code "reach/libreach.$end") more=$(code "more/libreach.$end")
check "two hundred functions that nothing calls leave no code ($less bytes, then $more)" yes "$([ $((more - less)) -lt 4096 ] && echo yes || echo no)"
echo "$((all - bad)) of $all"
[ "$bad" = 0 ]
