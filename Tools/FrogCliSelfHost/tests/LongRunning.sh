#!/usr/bin/env bash
# A program that runs for long keeps its memory (Froglet/Native/froglet-rt.c's collector, fletllvm-full-rt.c): 300,000
# objects, each on a cycle through one kind of value and then forgotten, or as many errors made and caught, and the
# program never holds more than 24 MB. What it leaked before: 98 bytes an Error, 77 to 1,837 an object.
#
#   object, list, map, key, set, record, enum, struct, closure, deque, sorted     the cycle goes through one
#   error, message, kept, class, missing, cast, text                              the errors
#   variants    an enum of 300 variants tells them apart, and frees what they hold
#   apart       two failures of the runtime's kept keep each its own message
#
#   bash Tools/FrogCliSelfHost/tests/LongRunning.sh <native frog> [work folder] [more arguments of frog build, as --clang]
#
# Last line: "LongRunning.sh: N of N cases".
set -u
usage="usage: LongRunning.sh <native frog> [work folder] [frog build arguments]"
frog=${1:?$usage}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${2:-$(mktemp -d /tmp/longrunning.XXXXXX)}
shift; [ $# = 0 ] || shift
mkdir -p "$work"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT="$root"
export FROG_JOBS="${FROG_JOBS:-4}"
unset FROGLET_GC_THRESHOLD FROG_RUNTIME_GC_THRESHOLD
most=24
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

peak_of() {
    # peak_of <program>: prints the most memory it held, in MB; what it prints goes to $work/said
    if [ -n "${WINDIR:-}" ]; then
        powershell -NoProfile -Command "\$i = New-Object Diagnostics.ProcessStartInfo '$(cygpath -w "$1")'; \$i.UseShellExecute = \$false; \$i.RedirectStandardOutput = \$true; \$p = [Diagnostics.Process]::Start(\$i); \$null = \$p.Handle; \$most = 0; while (-not \$p.WaitForExit(20)) { \$p.Refresh(); try { \$most = [Math]::Max(\$most, \$p.PeakWorkingSet64) } catch {} }; [IO.File]::WriteAllText('$(cygpath -w "$work/said")', \$p.StandardOutput.ReadToEnd()); [int](\$most / 1MB)" | tr -d '\r'
    elif [ "$(uname)" = Darwin ]; then
        /usr/bin/time -l -o "$work/peak" "$1" > "$work/said"
        echo $(( $(awk '/maximum resident set size/ { print $1 }' "$work/peak") / 1048576 ))
    else
        /usr/bin/time -f %M -o "$work/peak" "$1" > "$work/said"
        echo $(( $(tail -n 1 "$work/peak") / 1024 ))
    fi
}

build() {
    # build <name> [arguments]
    name=$1; shift
    "$frog" build --native --quiet --entry main "$@" -o "$work/$name.exe" "$work/$name.flet" > "$work/$name.log" 2>&1
}

keeps() {
    # keeps <name> <the loop's body, where `a` is a new object and `i` counts>
    cat > "$work/$1.flet" <<END
class Node {
    var next: Any? = null;
    var v: Int = 0;
}
record Link { to: Any, n: Int }
enum Way { None, To(Any) }
struct Pair {
    var a: Any? = null;
    var b: Int = 0;
}
class Oops extends Error {
    var n: Int = 0;
    init(n: Int) { this.message = "number \${n}"; this.n = n; }
}
fun fails(i: Int): Int {
    if (i >= 0) { throw Error("BAD", "value \${i}"); }
    return i;
}
fun main() {
    var total = 0;
    Map<String, Int> few = {"x": 1};
    for (i in 0..300000) {
        var a = Node();
        $2
        total += a.v;
    }
    print(few.length + total);
}
END
    if ! build "$1" ${more[@]+"${more[@]}"}; then
        case_is "$1" 1 "$(head -n 3 "$work/$1.log")"
        return
    fi
    peak=$(peak_of "$work/$1.exe")
    said=$(tr -d '\r' < "$work/said")
    if [ "$said" = "${3:-1}" ] && [ "${peak:-999}" -le $most ]; then
        case_is "$1" 0
    else
        case_is "$1" 1 "held $peak MB, printed '$said'"
    fi
}

more=("$@")
keeps object 'a.next = a;'
keeps list 'a.next = [a];'
keeps map 'a.next = {"k": a};'
keeps key 'a.next = {a: 1};'
keeps set 'a.next = [a].toSet();'
keeps record 'a.next = Link(to: a, n: 1);'
keeps enum 'a.next = Way.To(a);'
keeps struct 'var p = Pair(); p.a = a; a.next = p;'
keeps closure 'var f = () => a.v; a.next = f;'
keeps deque 'var q = Deque<Node>(); q.pushBack(a); a.next = q;'
keeps sorted 'var s = SortedMap<Int, Node>(); s[1] = a; a.next = s;'
keeps error 'a.next = Error("A", "b ${i}");'
keeps message 'try { fails(i); } catch (e: Error) { a.v = if (e.message.startsWith("value ")) 1 else 0; }' 300001
keeps kept 'try { fails(i); } catch (e: Error) { a.next = e; }'
keeps class 'try { throw Oops(i); } catch (e: Oops) { a.v = e.n - i; }'
keeps missing 'try { a.v = few["k${i}"]; } catch (e: Error) { a.v = 0; }'
keeps cast 'var x = a as Any; try { String s = x as String; } catch (e: Error) { a.v = 1; }' 300001
keeps text 'try { throw "text ${i}"; } catch (e: Error) { a.v = 1; }' 300001

{
    echo "class Node { var next: Any? = null; }" | sed 's/{ var/{\n    var/; s/; }/;\n}/'
    printf 'enum Many { V0(Any)'
    for n in $(seq 1 299); do
        if [ $((n % 3)) = 0 ]; then printf ', V%s(Any)' "$n"; else printf ', V%s' "$n"; fi
    done
    echo " }"
    echo "fun number(m: Many): Int {"
    echo "    return match (m) {"
    for n in $(seq 0 299); do
        if [ $((n % 3)) = 0 ]; then echo "        .V$n(x) => $n,"; else echo "        .V$n => $n,"; fi
    done
    echo "    };"
    echo "}"
    echo "fun main() {"
    echo "    var total = 0;"
    echo "    for (i in 0..1000) {"
    for n in $(seq 0 299); do
        if [ $((n % 3)) = 0 ]; then
            echo "        var a$n = Node();"
            echo "        a$n.next = Many.V$n(a$n);"
            echo "        total += number(a$n.next as Many) - $n;"
        else
            echo "        total += number(Many.V$n) - $n;"
        fi
    done
    echo "    }"
    echo "    print(total);"
    echo "}"
} > "$work/variants.flet"
if build variants ${more[@]+"${more[@]}"}; then
    peak=$(peak_of "$work/variants.exe")
    said=$(tr -d '\r' < "$work/said")
    [ "$said" = 0 ] && [ "${peak:-999}" -le $most ]
    case_is variants $? "held $peak MB, printed '$said'"
else
    case_is variants 1 "$(head -n 3 "$work/variants.log")"
fi

cat > "$work/apart.flet" <<'END'
fun main() {
    Map<String, Int> few = {"x": 1};
    List<Error> kept = [];
    for (k in ["a", "b"]) {
        try { print(few[k]); } catch (e: Error) { kept.add(e); }
    }
    for (e in kept) { print(e.message); }
}
END
if build apart ${more[@]+"${more[@]}"}; then
    said=$("$work/apart.exe" | tr -d '\r')
    [ "$said" = "Map does not contain key 'a'.
Map does not contain key 'b'." ]
    case_is apart $? "printed '$said'"
else
    case_is apart 1 "$(head -n 3 "$work/apart.log")"
fi

echo "LongRunning.sh: $passed of $total cases"
[ "$passed" = "$total" ]
