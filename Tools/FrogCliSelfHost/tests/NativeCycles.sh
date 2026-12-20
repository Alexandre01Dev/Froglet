#!/usr/bin/env bash
# The native runtime's cycle collector frees a reference cycle whatever it runs through: an object's fields, a List,
# a Map, a Set, a Deque, a PriorityQueue, a SortedMap. Each shape is built many times over (an object holding the
# collection, the collection holding an object that points back), dropped, then std.memory.collect() runs: every
# node must be freed and the memory held must come back. A cycle through a Map or a Set was never collected before
# the FletLlvm runtime marked its collections as able to be on a cycle, which made `frog lsp` grow by megabytes per
# check (tests/LspMemory.sh). The values of an enum's variant 66 must be freed too: a variant numbered 64 to 127 once
# sat in the bit that says a cell is not counted, and every SyntaxKind keyword the compiler made stayed for ever.
#
#   bash Tools/FrogCliSelfHost/tests/NativeCycles.sh <native frog> <work folder>
#
# <work folder> is made if missing and holds the program, its build and the object cache. The program is built with
# the runtime of this checkout (FROG_REPO_ROOT). Last line: "N of N checks pass"; exit 1 when a check fails.
set -u
usage="usage: NativeCycles.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
export FROG_REPO_ROOT="$root" USERPROFILE="$work/home" HOME="$work/home"
unset FROG_CWD CCMEL_CWD
mkdir -p "$work/home" "$work/project"
project="$work/project"
cat > "$project/cycles.flet" <<'EOF2'
include std.memory as memory;

class FieldNode {
    var name: String = "";
    var next: FieldNode? = null;
}

class ListNode {
    var name: String = "";
    var children: List<ListNode> = [];
    var parent: ListNode? = null;
}

class MapNode {
    var name: String = "";
    var children: Map<String, MapNode> = {};
    var parent: MapNode? = null;
}

class SetNode {
    var name: String = "";
    var peers: Set<SetNode>;
}

class DequeNode {
    var name: String = "";
    var waiting: Deque<DequeNode>;

    init() {
        this.waiting = Deque<DequeNode>();
    }
}

class QueueNode {
    var name: String = "";
    var waiting: PriorityQueue<QueueNode>;

    init() {
        this.waiting = PriorityQueue<QueueNode>();
    }
}

class SortedNode {
    var name: String = "";
    var byName: SortedMap<String, SortedNode>;

    init() {
        this.byName = SortedMap<String, SortedNode>();
    }
}

// Seventy variants: a value's variant used to sit in the byte that also says whether a cell is counted, so a variant
// numbered 64 to 127 made its cells never freed.
enum Many { V0, V1, V2, V3, V4, V5, V6, V7, V8, V9, V10, V11, V12, V13, V14, V15, V16, V17, V18, V19, V20, V21, V22, V23, V24, V25, V26, V27, V28, V29, V30, V31, V32, V33, V34, V35, V36, V37, V38, V39, V40, V41, V42, V43, V44, V45, V46, V47, V48, V49, V50, V51, V52, V53, V54, V55, V56, V57, V58, V59, V60, V61, V62, V63, V64, V65, V66(String), V67, V68, V69 }

fun buildEnums(cycles: Int): Int {
    Int count = 0;
    for (i in 0..cycles) {
        Many value = Many.V66("enum " + str(i));
        match (value) {
            Many.V66(text) => count += 1,
            _ => count += 0
        }
    }
    return count;
}

fun build(shape: String, cycles: Int) {
    for (i in 0..cycles) {
        String name = shape + " " + str(i);
        if (shape == "fields") {
            FieldNode a = FieldNode();
            FieldNode b = FieldNode();
            a.name = name;
            a.next = b;
            b.next = a;
        } else if (shape == "List") {
            ListNode a = ListNode();
            ListNode b = ListNode();
            a.name = name;
            a.children.add(b);
            b.parent = a;
        } else if (shape == "Map") {
            MapNode a = MapNode();
            MapNode b = MapNode();
            a.name = name;
            a.children["b"] = b;
            b.parent = a;
        } else if (shape == "Set") {
            SetNode a = SetNode();
            SetNode b = SetNode();
            a.name = name;
            a.peers.add(b);
            b.peers.add(a);
        } else if (shape == "Deque") {
            DequeNode a = DequeNode();
            DequeNode b = DequeNode();
            a.name = name;
            a.waiting.pushBack(b);
            b.waiting.pushBack(a);
        } else if (shape == "PriorityQueue") {
            QueueNode a = QueueNode();
            QueueNode b = QueueNode();
            a.name = name;
            a.waiting.push(b, 1);
            b.waiting.push(a, 2);
        } else {
            SortedNode a = SortedNode();
            SortedNode b = SortedNode();
            a.name = name;
            a.byName["b"] = b;
            b.byName["a"] = a;
        }
    }
}

// Every node freed (two per cycle, more with the collections) and the bytes back to within 64 per cycle; a leaked
// cycle holds hundreds of bytes.
fun measure(shape: String, cycles: Int) {
    memory.collect();
    Int before = memory.bytes();
    build(shape, cycles);
    Int freed = memory.collect();
    Int held = memory.bytes() - before;
    if (freed >= 2 * cycles && held < 64 * cycles) {
        print(shape + ": collected");
    } else {
        print(shape + ": LEAK, " + str(freed) + " cells freed, " + str(held) + " bytes still held");
    }
}

// An enum value is not on a cycle: freed as soon as it is dropped, its payload with it.
fun measureEnums(cycles: Int) {
    memory.collect();
    Int before = memory.bytes();
    Int built = buildEnums(cycles);
    memory.collect();
    Int held = memory.bytes() - before;
    if (built == cycles && held < 64 * cycles) {
        print("enum variant 66: collected");
    } else {
        print("enum variant 66: LEAK, " + str(built) + " built, " + str(held) + " bytes still held");
    }
}

measureEnums(1000);
for (shape in ["fields", "List", "Map", "Set", "Deque", "PriorityQueue", "SortedMap"]) {
    measure(shape, 1000);
}
EOF2

total=0
passed=0
check() { # <label> <ok 0|1> <detail>
    total=$((total + 1))
    if [ "$2" = 0 ]; then
        passed=$((passed + 1))
        echo "PASS  $1"
    else
        echo "FAIL  $1: $(printf '%s' "$3" | tr '\n' ' ' | cut -c1-300)"
    fi
}

out=$(cd "$project" && "$frog" run cycles.flet 2>&1)
code=$?
check "frog run cycles.flet ends" $([ "$code" = 0 ] && echo 0 || echo 1) "exit $code: $out"
for shape in fields List Map Set Deque PriorityQueue SortedMap; do
    line=$(printf '%s\n' "$out" | grep "^$shape: " | head -1)
    [ "$line" = "$shape: collected" ]
    check "a cycle through $shape is collected" $? "${line:-no line for $shape in: $out}"
done
line=$(printf '%s\n' "$out" | grep "^enum variant 66: " | head -1)
[ "$line" = "enum variant 66: collected" ]
check "values of an enum's variant 66 are freed" $? "${line:-no enum line in: $out}"
echo "$passed of $total checks pass"
[ "$passed" = "$total" ]
