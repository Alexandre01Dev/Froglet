using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The collections beside List and Map — Set, Deque, PriorityQueue, SortedSet, SortedMap, PersistentList,
/// PersistentMap and SlotMap — compiled natively as whole programs and held to the virtual machine's answer: the
/// same printed output, the same failure code, and no cell left alive once the program's globals are released
/// and the cycle collector has run. Every binary is built with AddressSanitizer and UndefinedBehaviorSanitizer.
/// </summary>
public sealed partial class CBackendTests
{
    [Theory]
    // Both ends, indexing from the front and from the back, an indexed write, iteration, front and back.
    [InlineData("""
        fun kernel(n: Int): Int {
            var d = Deque<Int>();
            for (i in 0..n) { d.pushBack(i); }
            d.pushFront(-1);
            d[1] = 40;
            d[-1] += 2;
            var total = d[1] + d[-1];
            for (x in d) { total = total + x; }
            while (d.length > 1) { total = total + d.popFront() * 2 - d.popBack(); }
            return total + d.front + d.back;
        }
        print(kernel(10), kernel(30));
        """)]
    // Strings and records: counted elements and value structs, displayed, popped, cleared.
    [InlineData("""
        record Point { x: Int, y: Int }
        Deque<String> names = Deque<String>();
        names.pushBack("a");
        names.pushFront("z");
        names.pushBack("b");
        print(names, names.back, names.front, names.length, names[1]);
        var popped = names.popFront();
        names[0] = popped + "!";
        print(popped, names);
        names.clear();
        print(names, names.length);
        var points = Deque<Point>();
        for (i in 0..20) { points.pushBack(Point(x: i, y: i * i)); }
        points.pushFront(Point(x: 3, y: 4));
        var p = points.popBack();
        var sum = 0;
        for (q in points) { sum = sum + q.x + q.y; }
        print(p.x, p.y, points.front.x, sum, points.length);
        """)]
    // The ring buffer wrapping and growing while values leave from the front.
    [InlineData("""
        var ring = Deque<Int>();
        var checksum = 0;
        for (i in 0..1000) {
            ring.pushBack(i);
            if (i % 3 == 0) { ring.pushFront(i * 2); }
            if (ring.length > 17) { checksum = checksum + ring.popFront() - ring.popBack() % 7; }
        }
        print(checksum, ring.length, ring);
        """)]
    // The failures: FLET2507 on an empty deque, FLET2501 out of bounds, FLET2504 when changed while iterated.
    [InlineData("""
        var d = Deque<Int>();
        d.pushBack(1);
        d.popFront();
        print(d.popBack());
        """)]
    [InlineData("""
        var d = Deque<String>();
        d.pushBack("x");
        print(d[1]);
        """)]
    [InlineData("""
        var d = Deque<Int>();
        d.pushBack(1);
        d.pushBack(2);
        for (x in d) { d.pushBack(x); }
        """)]
    [InlineData("""
        var d = Deque<Int>();
        print(d.front);
        """)]
    // The bare gradual form holds any value, as the virtual machine's does.
    [InlineData("""
        var d = Deque();
        d.pushBack(1); d.pushBack("x"); d.pushFront(2.5); d.pushBack(true);
        print(d, d.length, d.front, d.popFront(), d.popBack(), d[0]);
        for (v in d) { print(v); }
        """)]
    public void DequesGiveTheVirtualMachinesAnswerNatively(string source) => AssertProgramMatches(source);

    [Theory]
    // Ties pop first in first out; the display is in pop order with each priority; Int and Float priorities.
    [InlineData("""
        PriorityQueue<String> ties = PriorityQueue<String>();
        for (name in ["c", "a", "b"]) { ties.push(name, 1); }
        ties.push("first", 0);
        ties.push("late", 2.5);
        ties.push("negative", -0.5);
        print(ties, ties.length, ties.peek());
        var drained = "";
        while (ties.length > 0) { drained = drained + ties.pop() + " "; }
        print(drained, ties);
        """)]
    // A heap of a thousand Int items with many tied priorities, and records as items.
    [InlineData("""
        record Job { name: String, cost: Int }
        var q = PriorityQueue<Int>();
        var seed = 7;
        for (i in 0..1000) {
            seed = (seed * 1103515245 + 12345) % 2147483648;
            q.push(i, seed % 50);
            if (q.length > 40) { q.pop(); }
        }
        var order = 0;
        while (q.length > 0) { order = order * 31 % 1000003 + q.pop(); }
        print(order);
        PriorityQueue<Job> jobs = PriorityQueue<Job>();
        jobs.push(Job(name: "render", cost: 8), 2);
        jobs.push(Job(name: "load", cost: 3), 1);
        jobs.push(Job(name: "save", cost: 1), 2);
        print(jobs, jobs.peek().name);
        jobs.clear();
        jobs.push(Job(name: "again", cost: 0), 5);
        print(jobs.pop().name, jobs.length);
        """)]
    // A priority read from a dynamic value, and the failures: NaN, a priority that is not a number, an empty queue.
    [InlineData("""
        var q = PriorityQueue<Int>();
        Any priority = 3.5;
        q.push(1, priority);
        print(q);
        q.push(2, 0.0 / 1.0 * (1.0 / 0.0));
        """)]
    [InlineData("""
        var q = PriorityQueue<Int>();
        Any priority = "high";
        q.push(1, priority);
        """)]
    [InlineData("""
        var q = PriorityQueue<String>();
        print(q.pop());
        """)]
    public void PriorityQueuesGiveTheVirtualMachinesAnswerNatively(string source) => AssertProgramMatches(source);

    [Theory]
    // Insertion order, add's answer, remove, contains; String and Int elements; iteration.
    [InlineData("""
        Set<String> seen = Set<String>();
        for (w in ["x", "y", "x", "z", "y"]) { if (seen.add(w)) { print("new", w); } }
        seen.remove("y");
        print(seen, seen.contains("x"), seen.contains("y"), seen.length, seen.remove("y"));
        var ints = Set<Int>();
        for (i in 0..500) { ints.add(i * 7919 % 97); if (i % 5 == 0) { ints.remove(i % 13); } }
        var sum = 0;
        for (v in ints) { sum = sum + v; }
        print(sum, ints.length);
        ints.clear();
        print(ints, ints.length);
        """)]
    // Changing a set while iterating it is FLET2504.
    [InlineData("""
        var s = Set<Int>();
        s.add(1);
        for (v in s) { s.add(v + 1); }
        """)]
    public void SetsGiveTheVirtualMachinesAnswerNatively(string source) => AssertProgramMatches(source);

    [Theory]
    // Objects that reach each other through a Deque, a PriorityQueue and a Set: cycles the collector reclaims.
    [InlineData("""
        class Node {
            var value: Int = 0;
            var queue: Deque<Node>;
            init() { this.queue = Deque<Node>(); }
        }
        class Task {
            var name: String = "";
            var waiting: PriorityQueue<Task>;
            var seen: Set<Task>;
            init() { this.waiting = PriorityQueue<Task>(); this.seen = Set<Task>(); }
        }
        fun churn(n: Int): Int {
            var total = 0;
            for (i in 0..n) {
                var a = Node();
                var b = Node();
                a.value = i;
                a.queue.pushBack(b);
                b.queue.pushFront(a);
                total = total + a.queue.length + b.queue.front.value;
                var t = Task();
                t.name = "t" + str(i);
                t.waiting.push(t, i % 3);
                t.seen.add(t);
                total = total + t.waiting.length + t.seen.length;
            }
            return total;
        }
        print(churn(5000));
        var keep = Node();
        keep.queue.pushBack(keep);
        print(keep.queue.length);
        """)]
    // A class field typed with a collection starts as an empty one of its own, object by object.
    [InlineData("""
        class Inbox {
            var pending: Deque<String>;
            var tags: Set<String>;
            var urgent: PriorityQueue<Int>;
            var log: List<Int>;
        }
        var a = Inbox();
        var b = Inbox();
        a.pending.pushBack("hello");
        a.tags.add("work");
        a.urgent.push(7, 1);
        a.log.add(1);
        print(a.pending, b.pending, a.tags, b.tags.length, a.urgent, b.urgent.length, a.log, b.log);
        """)]
    // Collections of Any hold dynamic values, as the gradual List does, and can hold themselves.
    [InlineData("""
        var d = Deque<Any>();
        d.pushBack(1);
        d.pushBack("x");
        d.pushFront(d);
        print(d.length, d.popBack(), d.back);
        var q = PriorityQueue<Any>();
        q.push(q, 1);
        q.push("y", 0);
        print(q.pop(), q.length);
        List<Any> keep = [d, q];
        print(keep.length);
        """)]
    public void CollectionsOfObjectsAreReclaimedNatively(string source) => AssertProgramMatches(source);

    [Theory]
    // Key order, floor and ceiling, get with and without a fallback, set's answer, first and last, and a tree of
    // thousands of Int keys and of String keys split and merged by insertions and removals.
    [InlineData("""
        SortedMap<Int, String> timeline = SortedMap<Int, String>();
        timeline[120] = "boss";
        timeline[0] = "start";
        timeline[45] = "chest";
        timeline[90] = "trap";
        timeline[60] = "door";
        var now = 70;
        print("last event", timeline.floor(now) ?? -1, "next event", timeline.ceiling(now) ?? -1);
        for (time in timeline) { print(time, timeline[time]); }
        print(timeline, timeline.first, timeline.last, timeline.length, timeline.get(45) ?? "-", timeline.get(46) ?? "-", timeline.get(46, "none"));
        print(timeline.remove(45), timeline.remove(45), timeline.containsKey(90), timeline.set(90, "spikes"));
        timeline[0] = timeline[0] + "!";
        print(timeline);
        SortedSet<String> visitors = SortedSet<String>();
        for (name in ["toad", "frog", "newt", "frog", "eft"]) { visitors.add(name); }
        print(visitors, visitors.first, visitors.last, visitors.length, visitors.floor("g") ?? "-", visitors.ceiling("o") ?? "-", visitors.ceiling("u") ?? "-");
        var big = SortedMap<Int, Int>();
        for (i in 0..5000) { big[(i * 7919) % 10007] = i; }
        var removed = 0;
        for (i in 0..3000) { if (big.remove((i * 31) % 10007)) { removed = removed + 1; } }
        var total = 0;
        for (k in big) { total = (total * 31 + k + big[k]) % 1000003; }
        print(big.length, removed, total, big.first, big.last, big.floor(5000) ?? -1, big.ceiling(5000) ?? -1);
        var words = SortedSet<String>();
        for (i in 0..3000) { words.add("w" + str((i * 37) % 1500)); }
        for (i in 0..1000) { words.remove("w" + str(i)); }
        var sumLen = 0;
        for (w in words) { sumLen = sumLen + w.length; }
        print(words.length, sumLen, words.first, words.last);
        words.clear();
        print(words, words.length);
        """)]
    // Random String keys stored and removed, the order checked at each snapshot, a set drained, and objects that
    // reach each other through SortedMap values: cycles the collector reclaims.
    [InlineData("""
        class Holder {
            var id: Int = 0;
            var others: SortedMap<Int, Holder>;
        }
        var seed = 99;
        var words = SortedMap<String, String>();
        var check = 0;
        for (i in 0..20000) {
            seed = (seed * 1103515245 + 12345) % 2147483648;
            var k = "k" + str(seed % 3000);
            if (seed % 3 == 0) {
                if (words.remove("k" + str((seed / 7) % 3000))) { check = check + 1; }
            } else {
                words[k] = "v" + str(i);
            }
            if (i % 2500 == 0) {
                var walked = 0;
                var previous = "";
                for (w in words) {
                    if (previous == w) { print("repeated", w); }
                    previous = w;
                    walked = walked + 1;
                }
                print(i, words.length, walked, check, words.first, words.last, words.floor("k15") ?? "-", words.ceiling("k15") ?? "-");
            }
        }
        var ints = SortedSet<Int>();
        for (i in 0..30000) { ints.add((i * 7919) % 20011); }
        for (i in 0..15000) { ints.remove((i * 104729) % 20011); }
        var acc = 0;
        for (v in ints) { acc = (acc * 7 + v) % 1000000007; }
        print(ints.length, acc, ints.first, ints.last);
        fun ring(n: Int): Int {
            var total = 0;
            for (i in 0..n) {
                var a = Holder();
                var b = Holder();
                a.id = i;
                a.others[1] = b;
                b.others[2] = a;
                b.others[3] = b;
                total = total + a.others.length + b.others.length;
            }
            return total;
        }
        print(ring(2000));
        """)]
    // FLET2507 on first of an empty tree, FLET2502 on a missing key, FLET2504 when changed while iterated.
    [InlineData("""
        var s = SortedSet<Int>();
        print(s.first);
        """)]
    [InlineData("""
        SortedMap<String, Int> m = SortedMap<String, Int>();
        m["a"] = 1;
        print(m["b"]);
        """)]
    [InlineData("""
        var m = SortedMap<Int, Int>();
        m[1] = 1;
        for (k in m) { m[k + 1] = k; }
        """)]
    public void SortedCollectionsGiveTheVirtualMachinesAnswerNatively(string source) => AssertProgramMatches(source);

    [Theory]
    // A trie of thousands of elements across levels, set and removeLast through them, structural equality, records and
    // Strings as elements; maps of Int and String keys iterated in the virtual machine's hash order, a removal-heavy
    // map whose children fold back into their parents, and persistent lists as the elements of a Set.
    [InlineData("""
        record Point { x: Int, y: Int }
        var list = PersistentList<Int>();
        List<PersistentList<Int>> versions = [];
        for (i in 0..2000) {
            list = list.add(i * 3);
            if (i % 250 == 0) { versions.add(list); }
        }
        print(list.length, list[0], list[1999], list[1024], list[-1], list.last);
        var changed = list.set(1500, -1).set(5, -5).set(1999, -9);
        print(changed[1500], list[1500], changed[5], changed[1999], changed.length, changed == list);
        var shrunk = list;
        for (i in 0..1100) { shrunk = shrunk.removeLast(); }
        print(shrunk.length, shrunk.last, shrunk[899], list.length, list.contains(2997), shrunk.contains(2997));
        var sum = 0;
        for (v in shrunk) { sum = sum + v; }
        print(sum);
        for (v in versions) { print(v.length, v.last); }
        var rebuilt = PersistentList<Int>();
        for (i in 0..900) { rebuilt = rebuilt.add(i * 3); }
        print(rebuilt == shrunk, rebuilt != list);
        var points = PersistentList<Point>([Point(x: 1, y: 2), Point(x: 3, y: 4)]);
        var more = points.add(Point(x: 5, y: 6));
        print(points, more, more[2].x, more.contains(Point(x: 3, y: 4)), points.contains(Point(x: 5, y: 6)));
        var words = PersistentList<String>(["a", "b"]);
        var w2 = words.add("c").set(0, "z");
        print(words, w2, w2.removeLast().removeLast().removeLast(), w2.contains("c"));
        var scores = PersistentMap<Int, Int>();
        for (i in 0..3000) { scores = scores.set((i * 7919) % 5003 - 2500, i); }
        print(scores.length, scores.get(0) ?? -1, scores.get(-2500) ?? -1, scores.containsKey(77), scores[1]);
        var trimmed = scores;
        for (i in 0..2000) { trimmed = trimmed.remove((i * 31) % 5003 - 2500); }
        var order = 0;
        var counted = 0;
        for (k in trimmed) { order = (order * 31 + k + 2500) % 1000000007; counted = counted + 1; }
        print(trimmed.length, counted, order);
        var small = PersistentMap<String, String>();
        for (w in ["frog", "toad", "newt", "eft", "salamander", "axolotl", "caecilian", "olm", "hellbender", "été", "frog"]) {
            small = small.set(w, w + "!");
        }
        print(small, small.length);
        var smaller = small.remove("toad").remove("olm").remove("nothing");
        print(smaller, smaller == small, smaller.remove("frog") == smaller.remove("frog"));
        var ints = PersistentMap<Int, String>();
        for (i in -20..20) { ints = ints.set(i * 1000003, str(i)); }
        print(ints);
        var seen = Set<PersistentList<Int>>();
        seen.add(PersistentList<Int>([1, 2]));
        seen.add(PersistentList<Int>([1, 2]));
        seen.add(PersistentList<Int>([2, 1]));
        print(seen.length, seen);
        """)]
    // `x = x.set(...)` and `x = x.add(...)` in a function, where the runtime writes into the old version when the
    // local held its only count: versions saved along the way, a for loop over the list being replaced, a counted
    // parameter written back, String elements whose old values are released in place, and a map set in place.
    [InlineData("""
        fun grow(n: Int): PersistentList<Int> {
            PersistentList<Int> list = PersistentList<Int>();
            List<PersistentList<Int>> versions = [];
            PersistentList<Int> keep = list;
            Int i = 0;
            while (i < n) {
                list = list.add(i);
                if (i % 37 == 0) { keep = list; versions.add(list); }
                i += 1;
            }
            i = 0;
            while (i < n) {
                list = list.set((i * 7) % n, i * 2);
                if (i % 50 == 0) { versions.add(list); }
                i += 1;
            }
            for (v in versions) { print(v.length, v[0], v[v.length - 1], v[(v.length * 3) / 4]); }
            print(keep.length, keep[keep.length - 1]);
            return list;
        }
        fun words(): PersistentList<String> {
            PersistentList<String> w = PersistentList<String>(["a", "b", "c"]);
            PersistentList<String> old = w;
            w = w.set(1, "z");
            w = w.add("d");
            w = w.set(0, w[2]);
            w = w.set(3, w[3] + "!");
            print(old, w);
            return w;
        }
        fun iterate(): Int {
            PersistentList<Int> list = PersistentList<Int>([1, 2, 3, 4]);
            Int sum = 0;
            for (v in list) {
                list = list.set(0, v * 10);
                list = list.add(v);
                sum = sum * 10 + v;
            }
            print(list);
            return sum;
        }
        fun bump(l: PersistentList<Int>): PersistentList<Int> {
            l = l.set(0, 99);
            l = l.add(100);
            return l;
        }
        fun scores(n: Int): PersistentMap<Int, String> {
            PersistentMap<Int, String> m = PersistentMap<Int, String>();
            PersistentMap<Int, String> saved = m;
            Int i = 0;
            while (i < n) {
                m = m.set((i * 7919) % 101, str(i));
                if (i % 64 == 0) { saved = m; }
                if (i % 5 == 0) { m = m.remove((i * 13) % 101); }
                i += 1;
            }
            Int count = 0;
            for (k in m) { count = count + k; }
            print(saved.length, saved.get(5) ?? "-", m.get(5) ?? "-", count);
            return m;
        }
        fun drain(n: Int): PersistentMap<Int, String> {
            PersistentMap<Int, String> m = PersistentMap<Int, String>();
            Int i = 0;
            while (i < n) {
                m = m.set(i * 33, "v" + str(i));
                m = m.set((i % 4 + 8) * 4294967297, str(i));
                i += 1;
            }
            PersistentMap<Int, String> half = m;
            i = 0;
            while (i < n) {
                m = m.remove(i * 33);
                m = m.remove(i * 33 + 1);
                if (i % 3 == 0 && i < 6) { m = m.remove((i % 4 + 8) * 4294967297); }
                if (i == n / 2) { half = m; }
                i += 1;
            }
            print(m.length, m, half.length);
            m = m.remove(8 * 4294967297);
            m = m.remove(9 * 4294967297);
            m = m.remove(10 * 4294967297);
            m = m.remove(11 * 4294967297);
            print(m.length, m);
            m = m.set(7, "back");
            PersistentMap<String, Int> s = PersistentMap<String, Int>();
            i = 0;
            while (i < 40) { s = s.set("k" + str(i), i); i += 1; }
            i = 0;
            while (i < 40) { s = s.remove("k" + str(i * 2)); i += 1; }
            print(s.length, s.get("k1") ?? -1, s.get("k2") ?? -1);
            return m;
        }
        var big = grow(1500);
        print(big.length, big[0], big[1499], big[700]);
        print(words());
        print(iterate());
        var a = PersistentList<Int>([1, 2]);
        var b = bump(a);
        print(a, b);
        var m = scores(3000);
        print(m.length, m);
        print(drain(200));
        """)]
    // FLET2501 out of bounds, FLET2507 on removeLast of an empty list, FLET2502 on a missing key.
    [InlineData("""
        var l = PersistentList<Int>([1, 2]);
        print(l.set(2, 0));
        """)]
    [InlineData("""
        var l = PersistentList<String>();
        print(l.removeLast());
        """)]
    [InlineData("""
        var m = PersistentMap<Int, String>({1: "a"});
        print(m[2]);
        """)]
    public void PersistentCollectionsGiveTheVirtualMachinesAnswerNatively(string source) => AssertProgramMatches(source);

    [Theory]
    // Twenty thousand random insertions, removals and replacements, the handles themselves compared, handleAt, a
    // compound assignment through a handle, clear making every handle stale, and FLET2509 for a stale one.
    [InlineData("""
        var slots = SlotMap<Int>();
        List<Int> issued = [];
        var seed = 5;
        var digest = 0;
        for (step in 0..20000) {
            seed = (seed * 1103515245 + 12345) % 2147483648;
            if (issued.length == 0 || seed % 100 < 55) {
                var h = slots.insert(step);
                issued.add(h);
                digest = (digest * 31 + h % 1000003) % 1000000007;
            } else if (seed % 100 < 85) {
                var h = issued[(seed / 100) % issued.length];
                if (slots.remove(h)) { digest = (digest + 7) % 1000000007; }
            } else {
                var h = issued[(seed / 100) % issued.length];
                if (slots.set(h, -step)) { digest = (digest + 11) % 1000000007; }
                if (slots.contains(h)) { slots[h] += 1; }
            }
        }
        var sum = 0;
        for (v in slots) { sum = sum + v; }
        var handles = 0;
        for (i in 0..slots.length) { handles = (handles * 17 + slots.handleAt(i) % 999983) % 1000000007; }
        print(slots.length, digest, sum, handles, slots.get(issued[0]) ?? -1);
        var names = SlotMap<String>();
        var a = names.insert("a");
        var b = names.insert("b");
        names.remove(a);
        var c = names.insert("c");
        names[b] = names[b] + "!";
        print(names, a, b, c, names.contains(a), names.get(a) == null, names.get(c) ?? "-");
        names.clear();
        print(names, names.length, names.contains(b));
        var d = names.insert("d");
        print(d, names[d]);
        print(names[a]);
        """)]
    // The bare gradual form holds any value, with the same handles.
    [InlineData("""
        var s = SlotMap();
        var a = s.insert(5); var b = s.insert("y"); s.remove(a); var c = s.insert(2.5);
        print(s, s.length, a, b, c, s.get(a) == null, s[b], s.contains(c));
        """)]
    public void SlotMapsGiveTheVirtualMachinesAnswerNatively(string source) => AssertProgramMatches(source);

    [Theory]
    // A String read from a record — a dynamic value its field's contract types — used as a key; a Map's, a Set's, a
    // SortedMap's and a PersistentMap's.
    [InlineData("""
        record Road { to: String, minutes: Int }
        Map<String, Int> best = {};
        Set<String> seen = Set<String>();
        SortedMap<String, Int> ordered = SortedMap<String, Int>();
        var persisted = PersistentMap<String, Int>();
        for (road in [Road(to: "pond", minutes: 3), Road(to: "park", minutes: 1), Road(to: "pond", minutes: 2)]) {
            best[road.to] = road.minutes;
            seen.add(road.to);
            ordered[road.to] = 1;
            persisted = persisted.set(road.to, 2);
        }
        print(best, seen, ordered, persisted, best.containsKey(Road(to: "park", minutes: 0).to));
        """)]
    // get with a fallback of the value type: a count kept as an Int, on a Map, a SortedMap and a PersistentMap.
    [InlineData("""
        Map<String, Int> counts = {};
        SortedMap<String, Int> sorted = SortedMap<String, Int>();
        var persisted = PersistentMap<String, Int>();
        for (word in ["the", "frog", "the", "log", "the"]) {
            counts[word] = counts.get(word, 0) + 1;
            sorted[word] = sorted.get(word, 0) + 1;
            persisted = persisted.set(word, persisted.get(word, 0) + 1);
        }
        print(counts, sorted, persisted, counts.get("newt", 0), sorted.get("newt", -1), persisted.get("newt", -2));
        """)]
    public void KeysAndLookupsTheTypedTiersKnowBetterGiveTheVirtualMachinesAnswer(string source) =>
        AssertProgramMatches(source);

    [Fact]
    public void APersistentCollectionThatCouldBeOnACycleIsEmittedOutsideTheCycleCollector()
    {
        // A persistent list's nodes are shared between versions, so the cycle collector could not count their edges:
        // one whose elements can lead back to it is emitted unmarked, and a cycle through it is never collected.
        FletCompilationResult compilation = FletCompilation.Create("""
            class Node { var history: PersistentList<Node>; init() { this.history = PersistentList<Node>(); } }
            var node = Node();
            node.history = node.history.add(node);
            """, "program.flet").Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!, Host).CompileProgram();
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
    }

    [Theory]
    [InlineData("collections-stack-set-deque")]
    [InlineData("collections-priority-queue")]
    [InlineData("collections-sorted")]
    [InlineData("collections-persistent")]
    [InlineData("collections-slot-map")]
    public void TheCorpusProgramsOfTheseCollectionsRunNatively(string program) =>
        AssertProgramMatches(File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Tests", "Froglet.Corpus",
            "programs", program + ".flet")));

    /// <summary>
    /// Runs a whole program on the virtual machine and natively, and compares what each printed and how each
    /// ended; natively, the program's globals are then released and the collector run, and no cell may be left.
    /// </summary>
    /// <remarks><paramref name="nativeExpected"/>, when given, is what the native program prints instead, where the
    /// backend means it to differ.</remarks>
    private static void AssertProgramMatches(string source, string? nativeExpected = null)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;
        FletVirtualMachine machine = new(module, host);
        // The stress programs run past the default instruction budget, which the native binary does not have.
        FletExecutionResult execution = machine.Execute(new FletExecutionOptions { InstructionBudget = long.MaxValue });
        string expected = output.ToString().ReplaceLineEndings("\n") +
            (execution.IsSuccess ? "status ok" : $"status {execution.Error?.Code}");

        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        if (FindCCompiler() is not { } compiler)
            return;

        string work = Directory.CreateTempSubdirectory("froglet-c-collections").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "program.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                void {{emitted.EntryPointName}}(FrogletStatus *);
                void flet_program_release(void);
                int main(void) {
                    FrogletStatus status = FROGLET_OK;
                    {{emitted.EntryPointName}}(&status);
                    fflush(stdout);
                    flet_program_release();
                    froglet_collect_cycles();
                    if (status.code != NULL)
                        printf("status %s", status.code);
                    else
                        printf("status ok");
                    if (froglet_live_cells != 0)
                        printf(" leaked %llu", (unsigned long long)froglet_live_cells);
                    froglet_pool_drain();
                    return 0;
                }
                """);
            string binary = Path.Combine(work, "program");
            (int exitCode, string _, string error) build = Execute(compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", .. CSanitizers.For(compiler, "-fsanitize=address,undefined",
                    "-fno-sanitize-recover=undefined"), "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                    Path.Combine(work, "program.c"), Path.Combine(work, "froglet-rt.c"), Path.Combine(work, "main.c"),
                    "-o", binary, "-lm"], work);
            Assert.True(build.exitCode == 0, $"The emitted C did not compile:{Environment.NewLine}{build.error}");
            (int exitCode, string output, string error) run = Execute(binary, [], work);
            Assert.True(run.exitCode == 0 && run.error.Length == 0,
                $"The native binary failed:{Environment.NewLine}{run.error}");
            Assert.Equal(nativeExpected ?? expected, run.output.ReplaceLineEndings("\n"));
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (IOException) { }
        }
    }
}
