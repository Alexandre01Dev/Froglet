#!/usr/bin/env bash
# Values the runtime of native programs (Tools/FletLlvm/runtime/fletllvm-full-rt.c) handles as the virtual machine does,
# each program printing what the C# frog's virtual machine prints:
#   values    a Deque read by index and iterated, U+0000 in a text's UTF-8, a channel of records in a parameter's type,
#             and the fields of a class that start as an empty Deque, PersistentList, PersistentMap or SlotMap
#   keys      a PersistentMap whose keys have a hashCode or an equals of their own, one that fails among them, and one
#             that crosses to a worker and back (the machine itself then ends with FLET3001: what comes before counts)
#   names     an Int of the top-level code that a Float takes, and names of types and cases that are not ASCII
#   memory    persistent maps, slot maps and sorted maps made and dropped again and again: the program holds no more
#   knots     cycles of three cells and more made and dropped: the program holds no more for a longer run
#   every program of Tools/FletLlvm/probes, among them:
#     field-places, list-places, lists-in-tables, collection-layouts   values of every kind and width in fields and collections
#     persistent-maps, slot-maps, ordered-members, wrong-kinds         the members of each collection
#     naturals, still-loops, tries-in-loops, taken-values              what the emitter leaves out where it can prove it
#     texts-in-place, long-texts, lengths                              Strings
#     caught-again   what a bare throw and the end of a finally throw again: the handler's own error (Ir/Handlers.flet),
#                    where the machine throws the one caught last, whichever handler that was
#     cycles-at-random   a graph of every kind of cell changed and collected at random, against a model made of numbers;
#                    a second time with a collection at each candidate
#   deep      collections nested in one another 300,000 times and dropped
#   left      errors caught in handlers left early, and failures that were awaited: the program holds no more
#   workers   400 workers started and joined one after the other: the whole program takes no more than for 40
#   made-again   constructor-fields again and again: the program holds no more
#
#   Tools/FrogCliSelfHost/tests/NativeValues.sh <frog> <work folder>
#
# One line per program, exit 0 when all are right.
set -u
frog=${1:?usage: NativeValues.sh <frog> <work folder>}
work=${2:?usage: NativeValues.sh <frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work/home"
work=$(cd "$work" && pwd)
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root" FROG_JOBS="${FROG_JOBS:-2}"
failed=0
start() { # <program>
    "$frog" run "$work/$1.flet" > "$work/$1.actual" 2> "$work/$1.errors"
}
judge() { # <program> <what it holds> <expected text>
    local actual
    actual=$(cat "$work/$1.actual")
    if [ "$actual" = "$3" ]; then
        echo "ok   $2"
    else
        echo "FAIL $2"
        diff <(printf '%s\n' "$3") <(printf '%s\n' "$actual")
        grep -v FLET1961 "$work/$1.errors" | head -5
        failed=1
    fi
}
check() { # <program> <what it holds> <expected text>
    start "$1"
    judge "$@"
}

cat > "$work/names.flet" <<'END'
Int count = 3;
Float whole = count;
Float? some = count;
print(whole, whole / 2.0, some ?? 0.0);
enum Niveau { Débutant, Avancé, Expert(Int) }
record Élève { prénom: String, niveau: Niveau }
Élève élève = Élève(prénom: "Zoé", niveau: Niveau.Avancé);
print(élève, "${élève.niveau}", Niveau.Expert(2), [Niveau.Débutant]);
END
check names "an Int that a Float takes, names that are not ASCII" "3 1.5 3
Élève(Zoé, Avancé) Avancé Expert(2) [Débutant]"

cat > "$work/values.flet" <<'END'
record Delivery { source: String, number: Int }

class Holder {
    var bytes: PersistentList<UInt8>
    var waiting: Deque<Int>
    var names: PersistentMap<String, Int>
    var slots: SlotMap<String>

    init() {
        this.bytes = this.bytes.add(1);
        this.waiting.pushBack(5);
        this.names = this.names.set("one", 1);
        this.slots.insert("first");
    }
}

fun deliver(channel: WorkerChannel<Delivery>, count: Int): Int {
    for (i in 0..count) {
        channel.send(Delivery(source: "worker", number: i));
    }
    return count;
}

fun deques() {
    Deque<Int> queue = Deque<Int>();
    queue.pushBack(1);
    queue.pushBack(2);
    queue.pushFront(0);
    print(queue[0], queue[2], queue[-1], queue.length);
    for (item in queue) {
        print("item", item);
    }
    try {
        print(queue[3]);
    } catch (e: Error) {
        print(e.code, e.message);
    }
    try {
        for (item in queue) {
            queue.pushBack(item);
        }
    } catch (e: Error) {
        print(e.code, e.message);
    }
}

fun bytes() {
    List<UInt8> zero = [0];
    String text = "a${fromUtf8(zero)}é";
    print(toUtf8(text), text.utf8Length, "".utf8Length);
}

fun channels() {
    var channel = WorkerChannel<Delivery>(capacity: 4);
    Worker<Int> worker = Worker.spawn(deliver, channel, 2);
    print(channel.receiveBlocking(), channel.receiveBlocking(), worker.joinBlocking());
}

deques();
bytes();
channels();
Holder holder = Holder();
print(holder.waiting[0], holder.bytes.length, holder.bytes);
print(holder.names, holder.names["one"], holder.slots, Holder().names.length);
END
check values "queues, bytes, channels and fields" "0 2 2 3
item 0
item 1
item 2
FLET2501 Deque index must be an Int within bounds.
FLET2504 A collection cannot be modified while it is being iterated.
[97, 0, 195, 169] 4 0
Delivery(worker, 0) Delivery(worker, 1) 2
5 1 PersistentList[1]
PersistentMap{one: 1} 1 SlotMap[first] 1"

cat > "$work/keys.flet" <<'END'
class Name {
    var text: String;
    init(text: String) { this.text = text; }
    fun hashCode(): Int { return this.text.length * 4294967296 + this.text.length; }
    fun equals(other: Name): Bool { return other.text.toLower() == this.text.toLower(); }
    fun toString(): String { return "<${this.text}>"; }
}

class Broken {
    fun hashCode(): Int { throw Error("BROKEN", "no hash"); }
    fun equals(other: Broken): Bool { return true; }
}

class Unequal {
    fun hashCode(): Int { return 7; }
    fun equals(other: Unequal): Bool { throw Error("UNEQUAL", "no answer"); }
}

record Entry { name: String, tags: PersistentMap<String, Int> }

fun fails(label: String, work: fun(): Any?) {
    try {
        print("${label}: ${work()}");
    } catch (e: Error) {
        print("${label}: ${e.code} ${e.message}");
    }
}

fun counted(entry: Entry, sizes: PersistentMap<Int, String>): PersistentMap<String, Any> {
    var all = PersistentMap<String, Any>().set("name", entry.name).set("sizes", sizes);
    for (tag, count in entry.tags) { all = all.set(tag, count + 1); }
    return all;
}

var names = PersistentMap<Name, Int>().set(Name("one"), 1).set(Name("two"), 2).set(Name("three"), 3).set(Name("ONE"), 10);
print(names, names.length, names[Name("One")], names.containsKey(Name("four")), names.remove(Name("TWO")));

Entry entry = Entry(name: "e", tags: PersistentMap<String, Int>().set("a", 1).set("b", 2));
Worker<PersistentMap<String, Any>> worker = Worker.spawn(counted, entry, PersistentMap<Int, String>().set(1, "one").set(2, "two"));
PersistentMap<String, Any> back = worker.joinBlocking();
print(back, back["sizes"] == PersistentMap<Int, String>().set(2, "two").set(1, "one"));

fails("a hash that fails", fun(): Any? => PersistentMap<Any, Int>().set(Broken(), 1));
fails("an equality that fails", fun(): Any? => PersistentMap<Any, Int>().set(Unequal(), 1).set(Unequal(), 2));
fails("an equality that fails, read", fun(): Any? => PersistentMap<Any, Int>().set(Unequal(), 1).get(Unequal()));
fails("an equality that fails, removed", fun(): Any? => PersistentMap<Any, Int>().set(Unequal(), 1).remove(Unequal()));
END
check keys "keys with a hash and an equality of their own, and a map that crosses to a worker" \
"PersistentMap{<one>: 10, <two>: 2, <three>: 3} 3 10 false PersistentMap{<one>: 10, <three>: 3}
PersistentMap{a: 2, sizes: PersistentMap{1: one, 2: two}, b: 3, name: e} true
a hash that fails: BROKEN no hash
an equality that fails: UNEQUAL no answer
an equality that fails, read: UNEQUAL no answer
an equality that fails, removed: UNEQUAL no answer"

cat > "$work/memory.flet" <<'END'
include std.memory as memory;

class Name {
    var text: String;
    init(text: String) { this.text = text; }
    fun hashCode(): Int { return this.text.length; }
    fun equals(other: Name): Bool { return other.text == this.text; }
}
class Holder {
    var names: PersistentMap<String, Int>;
    var slots: SlotMap<Any>;
}

fun churn(): Int {
    var sum = 0;
    var map = PersistentMap<String, Any>();
    for (i in 0..300) { map = map.set("key ${i}", [i, "value ${i}"]); }
    var kept = map;
    for (i in 0..300) { map = map.remove("key ${i}"); }
    for (k, v in kept) { sum += k.length; }
    for (k in kept) { sum += k.length; }
    var objects = PersistentMap<Name, Name>();
    for (i in 0..40) { objects = objects.set(Name("n${i % 20}"), Name("v${i}")); }
    for (i in 0..10) { objects = objects.remove(Name("n${i}")); }
    sum += objects.length;
    Map<String, List<Int>> source = {};
    for (i in 0..100) { source["s${i}"] = [i]; }
    var made = PersistentMap<String, List<Int>>(source);
    if (made == PersistentMap<String, List<Int>>(source)) { sum += 1; }
    Set<Any> seen = Set<Any>();
    seen.add(made);
    seen.add(PersistentMap<String, List<Int>>(source));
    sum += seen.length;
    sum += "${made}".length;
    Holder holder = Holder();
    holder.names = holder.names.set("a", 1).set("b", 2);
    List<Int> handles = [];
    for (i in 0..200) { handles.add(holder.slots.insert(["item ${i}"])); }
    for (i in 0..200) { if (i % 2 == 0) { holder.slots.remove(handles[i]); } }
    for (i in 0..50) { holder.slots.set(handles[2 * i + 1], "other ${i}"); }
    SlotMap<Any> dropped = SlotMap<Any>();
    dropped.insert(holder);
    dropped.insert([1, "two"]);
    dropped.clear();
    try { print(kept["none"]); } catch (e: Error) { sum += e.message.length; }
    Any list = [1];
    try { print(PersistentMap(list)); } catch (e: Error) { sum += e.message.length; }
    var pl = PersistentList<Any>(seen);
    sum += pl.length;
    SortedMap<String, Any> sorted = SortedMap<String, Any>();
    for (i in 0..50) { sorted["k${i}"] = [i]; }
    sum += sorted.range("k1", "k3").length;
    // Two objects that hold each other through a SlotMap: the collector frees them.
    Holder one = Holder();
    Holder two = Holder();
    one.slots.insert(two);
    two.slots.insert(one);
    return sum;
}

// The first turns fill the collector's own buffers, whose size has a bound.
Int first = churn();
var same = true;
fun turns(count: Int): Int {
    for (i in 0..count) { if (churn() != first) { same = false; } }
    memory.collect();
    return memory.bytes();
}
turns(600);
Int before = turns(100);
Int after = turns(600);
print(first, same, after <= before);
if (after > before) { print("grew by", after - before); }
END
check memory "what the program holds after making and dropping collections" "5210 true true"

cat > "$work/knots.flet" <<'END'
include std.memory as memory;

enum Shape { dot, named(String, Shape), many(List<Shape>) }
class Cell {
    var value: Any;
    init() { this.value = 0; }
}

class Held {
    var again: PersistentList<Held>?;
    var named: PersistentMap<String, Held>?;
    init() { }
}
// Fields that only a constructor sets: before other code has the object, once it has, with the object in the value.
class Parent {
    var child: Child?;
    var kids: List<Kid> = [];
    init() { this.child = null; }
    fun keep(kid: Kid) { this.kids.add(kid); }
}
class Child {
    var parent: Parent;
    init(parent: Parent) { this.parent = parent; parent.child = this; }
}
class Kid {
    var home: Parent;
    init(home: Parent) { home.keep(this); this.home = home; }
}
class LastKid extends Kid {
    var last: Parent;
    init(home: Parent) { super(home); this.last = home; }
}
record Wrap { of: Loop, number: Int }
class Loop {
    var wrap: Wrap?;
    var next: Loop?;
    init(next: Loop?) { this.next = next; this.wrap = Wrap(of: this, number: 1); }
}
// No cycle: what a constructor was given was there before.
class Link {
    var value: Int;
    var next: Link?;
    init(value: Int, next: Link?) { this.value = value; this.next = next; }
}

// Cycles of four and three cells, and one through the nodes of persistent collections.
fun knot(): Int {
    Held h = Held();
    PersistentList<Held> none = PersistentList<Held>();
    PersistentMap<String, Held> unnamed = PersistentMap<String, Held>();
    h.again = none.add(h);
    h.named = unnamed.set("itself", h);
    List<Shape> all = [Shape.dot];
    all.add(Shape.named("s", Shape.many(all)));
    Cell c = Cell();
    c.value = [[c]];
    Child child = Child(Parent());
    LastKid kid = LastKid(child.parent);
    Loop loop = Loop(Loop(null));
    Link? links = null;
    for (i in 0..3) { links = Link(i, links); }
    return all.length + (links?.value ?? 0) + (loop.wrap?.number ?? 0) + kid.last.kids.length;
}
fun most(rounds: Int): Int {
    var top = 0;
    for (i in 0..rounds) {
        knot();
        if (i % 500 == 0 && memory.bytes() > top) { top = memory.bytes(); }
    }
    return top;
}
Int few = most(20000);
Int many = most(200000);
print(many < few * 2);
if (many >= few * 2) { print("at most", few, "then", many); }
END
check knots "what the program holds while it makes cycles and never asks for them to be collected" "true"

# Every program of Tools/FletLlvm/probes, four at a time.
running=0
for expected in "$root"/Tools/FletLlvm/probes/*.expected; do
    probe=$(basename "$expected" .expected)
    cp "$root/Tools/FletLlvm/probes/$probe.flet" "$work/$probe.flet"
    start "$probe" &
    running=$((running + 1))
    [ $((running % 4)) = 0 ] && wait
done
wait
for expected in "$root"/Tools/FletLlvm/probes/*.expected; do
    probe=$(basename "$expected" .expected)
    judge "$probe" "Tools/FletLlvm/probes/$probe.flet" "$(cat "$expected")"
done

{
    echo "include std.memory as memory;"
    cat "$root/Tools/FletLlvm/probes/constructor-fields.flet"
    cat <<'END'
fun most(times: Int): Int {
    var top = 0;
    var length = 0;
    for (i in 0..times) {
        length += all(false);
        if (i % 50 == 0 && memory.bytes() > top) { top = memory.bytes(); }
    }
    return if (length > 0) top else 0;
}
Int few = most(2000);
print(most(20000) < few * 2);
END
} > "$work/made-again.flet"
check made-again "what the program holds once those objects are gone" "$(cat "$root/Tools/FletLlvm/probes/constructor-fields.expected")
true"

FROGLET_GC_THRESHOLD=1 check cycles-at-random "Tools/FletLlvm/probes/cycles-at-random.flet, a collection at each candidate" "true"

cat > "$work/deep.flet" <<'END'
include std.memory as memory;
class Link { var next: Any?; init(next: Any?) { this.next = next; } }
fun nested(kind: Int, inside: Any): Any {
    if (kind == 0) { Map<Int, Any> made = {}; made[1] = inside; return made; }
    if (kind == 1) { Set<Any> made = Set<Any>(); made.add(inside); return made; }
    if (kind == 2) { Deque<Any> made = Deque<Any>(); made.pushBack(inside); return made; }
    if (kind == 3) { PriorityQueue<Any> made = PriorityQueue<Any>(); made.push(inside, 1); return made; }
    if (kind == 4) { SortedMap<Int, Any> made = SortedMap<Int, Any>(); made[1] = inside; return made; }
    if (kind == 5) { SlotMap<Any> made = SlotMap<Any>(); Int at = made.insert(inside); return made; }
    if (kind == 6) { return PersistentList<Any>().add(inside); }
    if (kind == 7) { return PersistentMap<Int, Any>().set(1, inside); }
    if (kind == 8) { return Link(inside); }
    return [inside];
}
fun drop(kind: Int, levels: Int) {
    Any at = 0;
    for (i in 0..levels) { at = nested(if (kind < 0) i % 10 else kind, at); }
}
Int before = memory.bytes();
for (kind in -1..10) { drop(kind, 300000); }
Int freed = memory.collect();
print(memory.bytes() - before < 100000);
END
check deep "collections nested in one another 300,000 times are given back without filling the stack" "true"

cat > "$work/left.flet" <<'END'
include std.memory as memory;
fun fail(n: Int): Int { throw Error("E", "failed ${n}"); }
fun again() { try { fail(1); } catch (e: Error) { throw; } }
fun returned(n: Int): Int { try { return fail(n); } catch (e: Error) { return 1; } }
fun broken(n: Int): Int {
    while (true) { try { fail(n); } catch (e: Error) { break; } };
    return 1;
}
fun continued(n: Int): Int {
    var seen = 0;
    for (i in 0..2) { try { fail(n); } catch (e: Error) { seen += 1; continue; } }
    return seen;
}
async fun late(n: Int): Int { await sleep(0ms); throw Error("E", "late ${n}"); }
async fun held(rounds: Int): Int {
    Int before = memory.bytes();
    var sum = 0;
    for (n in 0..rounds) {
        sum += returned(n) + broken(n) + continued(n);
        try { sum += await late(n); } catch (e: Error) { sum += 1; }
    }
    print(sum == rounds * 5);
    return memory.bytes() - before;
}
async fun main() {
    try { again(); } catch (e: Error) { print(e.message); }
    Int few = await held(200);
    Int many = await held(5000);
    print(many < few + 50000);
    if (many >= few + 50000) { print("held", few, "then", many); }
}
main().detach();
END
check left "the errors of handlers left by return, break and continue, and of futures that failed, are given back" "failed 1
true
true
true"

# What each worker leaves behind is outside the memory its starter counts: the peak of the whole program says it.
peak() {
    if [ "$(uname -s)" = Darwin ]; then
        /usr/bin/time -l "$@" 2>&1 >/dev/null | awk '/peak memory/ { print int($1 / 1024) }'
    else
        /usr/bin/time -f %M "$@" 2>&1 >/dev/null | tail -1
    fi
}
if [ -x /usr/bin/time ]; then
    cat > "$work/workers.flet" <<'END'
include std.cli as cli;
fun texts(n: Int): Int {
    List<String> all = [];
    for (i in 0..5000) { all.add("a line of text number ${i}"); }
    return all.length + n % 2;
}
Int rounds = if (cli.args().length > 0) 400 else 40;
var sum = 0;
for (k in 0..rounds) { sum += Worker.spawn(texts, k).joinBlocking(); }
print(sum == rounds * 5000 + rounds / 2);
END
    "$frog" build --native "$work/workers.flet" -o "$work/workers" > "$work/workers.errors" 2>&1 || grep -v FLET1961 "$work/workers.errors" | head -5
    few=$(peak "$work/workers") many=$(peak "$work/workers" more)
    if [ "${few:-0}" -gt 0 ] && [ "${many:-0}" -lt $((few * 2)) ]; then
        echo "ok   what 400 workers leave behind"
    else
        echo "FAIL what 400 workers leave behind: $few KB for 40, $many KB for 400"
        failed=1
    fi
fi

exit "$failed"
