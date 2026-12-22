#!/usr/bin/env bash
# What crosses between the workers of a native program (Froglet/Native/froglet-rt.c, "what crosses"; the classes of
# Tools/FletLlvm/runtime/fletllvm-full-rt.c), in a --dev build:
#   repeated    a text, or an object, found twice in what a worker is given or gives back: each argument, and the
#               second one as the first, arrives as it was sent
#   defaults    twelve workers making objects of a class whose fields start with a text, ROUNDS (20) runs: a text's
#               count belongs to one thread, each worker counts its own
#
#   bash Tools/FrogCliSelfHost/tests/WorkerValues.sh <native frog> [work folder]
#
# Last line: "WorkerValues.sh: N of N cases".
set -u
usage="usage: WorkerValues.sh <native frog> [work folder]"
frog=${1:?$usage}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${2:-$(mktemp -d /tmp/worker-values.XXXXXX)}
mkdir -p "$work/home"
work=$(cd "$work" && pwd)
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root"
export FROG_JOBS="${FROG_JOBS:-4}"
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

cat > "$work/repeated.flet" <<'END'
class Pair {
    var left: List<String>;
    var right: List<String>;
    init(left: List<String>, right: List<String>) {
        this.left = left;
        this.right = right;
    }
}
fun show(first: List<String>, second: List<String>, name: String): String {
    return "${first.join("|")} ${second.join("|")} ${name}";
}
fun twice(name: String): Pair {
    List<String> list = [name, "b", name];
    return Pair(list, list);
}
fun main() {
    String name = "x${1}";
    List<String> first = [name, "", name, "é", "", "é"];
    List<String> second = ["b", name, "b"];
    String here = show(first, second, name);
    var firstCopy = first[:];
    var secondCopy = second[:];
    var there = Worker.spawn(show, move firstCopy, move secondCopy, name);
    String said = there.joinBlocking();
    print(if (said == here) "same" else "${here} became ${said}");
    var back = Worker.spawn(twice, name);
    Pair pair = back.joinBlocking();
    pair.left.add("c");
    print(pair.right.join("|"));
}
END
"$frog" build --native --dev --entry main -o "$work/repeated" "$work/repeated.flet" > "$work/repeated.log" 2>&1
said=$("$work/repeated" 2>&1 | tr -d '\r')
[ "$said" = "same
x1|b|x1|c" ]
case_is repeated $? "$said $(grep -m1 error "$work/repeated.log")"

cat > "$work/defaults.flet" <<'END'
class Entry {
    var name: String = "a default text";
    var n: Int;
    init(n: Int) { this.n = n; }
}
fun work(rounds: Int): Int {
    var right = 0;
    for (r in 0..rounds) {
        List<Entry> made = [];
        for (i in 0..50) {
            made.add(Entry(i));
        }
        for (e in made) {
            if (e.name == "a default text") {
                right += 1;
            }
            e.name = "other ${r}";
        }
    }
    return right;
}
fun main() {
    List<Worker<Int>> workers = [];
    for (k in 0..12) {
        workers.add(Worker.spawn(work, 10000));
    }
    var right = 0;
    for (w in workers) {
        right += w.joinBlocking();
    }
    print(right, Entry(1).name);
}
END
"$frog" build --native --dev --entry main -o "$work/defaults" "$work/defaults.flet" > "$work/defaults.log" 2>&1
bad=0
for run in $(seq 1 "${ROUNDS:-20}"); do
    said=$("$work/defaults" 2> /dev/null | tr -d '\r')
    [ "$said" = "6000000 a default text" ] || bad=$((bad + 1))
done 2> /dev/null
[ "$bad" = 0 ]
case_is defaults $? "$bad bad runs of ${ROUNDS:-20} $(grep -m1 error "$work/defaults.log")"

echo "WorkerValues.sh: $passed of $total cases"
[ "$passed" = "$total" ]
