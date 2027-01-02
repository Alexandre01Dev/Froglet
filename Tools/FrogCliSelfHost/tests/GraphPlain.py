"""python3 -B GraphPlain.py <native frog> <scratch folder>

Check programs that allocate but whose reference counts suffice. No object
is removed here, unlike the projected graphs of the other suites: objects,
lists and strings are built, shared and released while the collector's
counters must stay at zero.

Examples/Froglet/dialogue and Examples/canon/path use their original sources.
The small programs in PLAIN
isolate one producer each. Each is linked again with GraphProbe's counters
and run with two collection thresholds, with and without the cell pool.

CYCLES holds programs with a real cycle outside the current projection
proof. Require a strict refusal and a witnessed reference candidate until
the projection proof covers that case. LIMITS holds refusals without any
cycle. They describe the current proof, not the language: when the proof
covers one, move it to PLAIN.
"""
import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

from GraphProbe import DEFER, ROOT, GraphProbe, deferred, exit_rows, linked_units


WARNING = "note: some objects of this program may point at each other in a loop"
LAZY = os.name != "nt"

# Name: (source, standard output).
PLAIN = {
    # The 17th and 18th elements arrive through different names of one list.
    "aliases": ("""\
class Leaf {
    Int value;
    init(n: Int) { this.value = n; }
}
class Bag { var items: List<Leaf> = []; }
class Pair {
    Bag first;
    Bag second;
    init(a: Bag, b: Bag) { this.first = a; this.second = b; }
}
fun build(): Pair {
    var bag = Bag();
    var pair = Pair(bag, bag);
    var alias = pair.second.items;
    for (i in 0..17) { alias.add(Leaf(i)); }
    bag.items.add(alias[3]);
    return pair;
}
var held = build();
var total = 0;
for (leaf in held.first.items) { total = total + leaf.value; }
print(held.second.items.length, total, held.first.items[17].value);
held = build();
print(held.first.items.length);
""", "18 139 3\n18\n"),
    "nested": ("""\
class Row { var cells: List<Int> = []; }
List<Row> rows = [Row(), Row()];
var alias = rows;
alias[1].cells.add(8);
alias.add(rows[1]);
print(rows.length, rows[2].cells[0]);
""", "3 8\n"),
    "scalars": ("""\
class Data {
    var ints: List<Int> = [];
    var reals: List<Float> = [];
    var flags: List<Bool> = [];
    var texts: List<String> = [];
}
var data = Data();
var alias = data.ints;
for (i in 0..17) {
    alias.add(i * 1000);
    data.reals.add(1.5);
    data.flags.add(i == 3);
    data.texts.add(str(i) + "!");
}
print(data.ints.length, data.ints[16], data.reals[2], data.flags[3], data.texts[16]);
""", "17 16000 1.5 true 16!\n"),
    "enums": ("""\
enum Color { red, green, blue }
class Paint {
    Color color;
    init(c: Color) { this.color = c; }
}
List<Color> colors = [Color.red, Color.blue];
var alias = colors;
for (i in 0..15) { alias.add(Color.green); }
var paint = Paint(Color.blue);
paint.color = colors[0];
print(colors.length, str(colors[1]), paint.color == Color.red);
""", "17 blue true\n"),
    # Each write drops the last or the second to last owner of a leaf.
    "replaced": ("""\
class Leaf { var n: Int = 1; }
class Slot { var leaf: Leaf? = null; }
var first = Leaf();
var slot = Slot();
slot.leaf = first;
for (i in 0..40) {
    var next = Leaf();
    next.n = i;
    slot.leaf = next;
}
var last = slot.leaf;
slot.leaf = null;
print(first.n, slot.leaf == null, (last as Leaf).n);
""", "1 true 39\n"),
    # Any is a static type. The proof uses what the place really holds.
    "casts": ("""\
class Leaf {
    var n: Int = 4;
    fun toString(): String { return "leaf " + str(this.n); }
}
class Box {
    Any item;
    init(x: Any) { this.item = x; }
}
fun hide(x: Any): Any { return x; }
var leaf = Leaf();
var seen = hide(leaf);
var box = Box(5);
box.item = "text";
List<Int> ints = [1, 2];
Any opaque = ints;
var reals = opaque as List<Float>;
print((seen as Leaf).n, seen is Leaf, box.item, reals.length, leaf, str(leaf));
""", "4 true text 2 leaf 4 leaf 4\n"),
}

# Name: (source, standard output, operation refused, its line).
CYCLES = {
    # Only the last of 17 elements, added through an alias, closes the cycle.
    "listAlias": ("""\
class Node { var items: List<Node> = []; }
fun build(): Int {
    var owner = Node();
    var alias = owner.items;
    for (i in 0..16) { alias.add(Node()); }
    alias.add(owner);
    return owner.items.length;
}
print(build());
""", "17\n", "CreateObject Node", 3),
    "anyList": ("""\
fun build(): Int {
    List<Any> items = [];
    items.add(items);
    return items.length;
}
print(build());
""", "1\n", "CreateList", 2),
    "anyField": ("""\
class Box {
    Any item;
    init(x: Any) { this.item = x; }
}
fun build(): Int {
    var box = Box(5);
    box.item = box;
    return 3;
}
print(build());
""", "3\n", "CreateObject Box", 6),
    "castAlias": ("""\
class Node { var items: List<Node> = []; }
fun hide(x: Any): Any { return x; }
fun build(): Int {
    var node = Node();
    (hide(node) as Node).items.add(node);
    return node.items.length;
}
print(build());
""", "1\n", "CreateObject Node", 4),
    "enumPayload": ("""\
class Cell { var trees: List<Tree> = []; }
enum Tree { empty, node(Cell) }
fun build(): Int {
    var cell = Cell();
    cell.trees.add(Tree.node(cell));
    return cell.trees.length;
}
print(build());
""", "1\n", "CreateObject Cell", 4),
    # The list stores the addresses of records that can lead back to it.
    "recordList": ("""\
class Leaf { var links: List<Link> = []; }
record Link { leaf: Leaf }
fun build(): Int {
    var leaf = Leaf();
    leaf.links.add(Link(leaf: leaf));
    return leaf.links.length;
}
print(build());
""", "1\n", "CreateObject Leaf", 4),
    "capture": ("""\
class Box { var actions: List<fun(): Int> = []; }
fun build(): Int {
    var box = Box();
    box.actions.add(fun(): Int => box.actions.length);
    return box.actions[0]();
}
print(build());
""", "1\n", "CreateObject Box", 3),
}

LIMITS = {
    "anyMixed": ('List<Any> items = [1, "two"];\nprint(items.length);\n', "2\n", "CreateList", 1),
    "nullable": ("List<Int?> items = [null, 3];\nprint(items.length);\n", "2\n", "CreateList", 1),
    "listOfLists": ("List<List<Int>> rows = [[1], [2, 3]];\nprint(rows[1][1]);\n", "3\n", "CreateList", 1),
    "map": ('Map<String, Int> ages = {"x": 1};\nprint(ages["x"]);\n', "1\n", "CreateMap", 1),
    "mapField": ("class Box { var items: Map<String, Int> = {}; }\nvar box = Box();\nprint(box.items.length);\n",
                 "0\n", "CreateObject Box", 2),
    "payload": ("enum Shape { none, square(Int) }\nvar shape = Shape.square(3);\nprint(shape == Shape.none);\n",
                "false\n", "MakeEnum Shape.square", 2),
    "record": ("record Point { x: Int, y: Int }\nvar point = Point(x: 1, y: 2);\nprint(point.x);\n",
               "1\n", "MakeRecord", 2),
    "lambda": ("fun apply(f: fun(Int): Int): Int { return f(3); }\nprint(apply(fun(n: Int): Int => n + 1));\n",
               "4\n", "MakeClosure", 2),
    # A capture anywhere rules out this proof, even for an unrelated list.
    "captureElsewhere": ("""\
List<Int> items = [1];
fun maker(n: Int): fun(): Int { return fun(): Int => n; }
var read = maker(4);
print(read(), items[0]);
""", "4 1\n", "CreateList", 1),
    "castMixed": ("""\
class Leaf { var n: Int = 4; }
class Bag { var items: List<Leaf> = []; }
fun hide(x: Any): Any { return x; }
var leaf = Leaf();
var bag = Bag();
(hide(bag) as Bag).items.add(hide(leaf) as Leaf);
print(bag.items.length, hide(3) as Int);
""", "1 3\n", "CreateObject Bag", 5),
    "derived": ("class Base { var n: Int = 1; }\nclass Child extends Base { var m: Int = 2; }\n"
                "var child = Child();\nprint(child.n, child.m);\n", "1 2\n", "CreateObject Child", 3),
    "nativeRange": ("var items = range(0, 4);\nprint(items.length);\n", "4\n", "CallNative std.range", 1),
    "caught": ('List<Int> items = [1];\ntry { print(items[0]); } catch (e: Error) { print("no"); }\n', "1\n",
               "EnterTry", 2),
    # The proof covers functions that never run.
    "unused": ("fun spare(): List<Int> { return [1]; }\nprint(4);\n", "4\n", "CreateList", 1),
}


def check(condition, *detail):
    if not condition:
        raise AssertionError(detail)


class Suite:
    def __init__(self, frog, folder):
        self.frog = frog
        self.folder = folder
        self.env = {k: v for k, v in os.environ.items() if not k.startswith(("FROGLET_", "FROG_", "GRAPH_"))}
        self.env.update(HOME=str(folder), USERPROFILE=str(folder), TMPDIR=str(folder), TEMP=str(folder),
                        TMP=str(folder), FROG_REPO_ROOT=str(ROOT), FROG_JOBS="4", FROG_FLETOBJ="0",
                        FROG_CHECK_KINDS="0", NO_COLOR="1")
        self.probe = GraphProbe(folder)
        self.exe = folder / ("program" + (".exe" if os.name == "nt" else ""))

    def build(self, source, mode, chunks=128, extra=()):
        """Compile without any earlier build. The cached runtime objects stay."""
        cache = self.folder / ".frog/cache/selfhost-rt"
        for old in [*cache.glob("work_*"), *cache.glob("builds")]:
            shutil.rmtree(old)
        self.exe.unlink(missing_ok=True)
        return subprocess.run([self.frog, "build", "--native", "--release", "--clang", "--keep-ir", "--chunks",
                               str(chunks), "--gc", mode, *extra, source, "-o", self.exe], cwd=self.folder, env=self.env,
                              capture_output=True, text=True, timeout=180)

    def accept(self, source, mode, want, lazy, cyclic=False, chunks=128, extra=()):
        """Build and run the ordinary executable, then return its native units."""
        label = source.stem, mode, chunks
        p = self.build(source, mode, chunks, extra)
        check(p.returncode == 0, label, p.stdout[-500:], p.stderr[-1500:])
        check((WARNING in p.stderr) == cyclic, label, "cycle warning", p.stderr)
        run = subprocess.run([self.exe], cwd=self.folder, env=self.env, capture_output=True, timeout=30)
        check((run.returncode, run.stdout, run.stderr) == (0, want, b""), label, run, want)
        response, = self.folder.glob(".frog/cache/selfhost-rt/work_*/link.rsp")
        check(deferred(response) == lazy, label, "unexpected GC buffer policy")
        if chunks == 1:
            units = linked_units(response)
            check(len(units) > 2, label, "expected several units", units)
            return units
        return [response.with_name("module.ll")]

    def refuse(self, source, operation, line):
        p = self.build(source, "static")
        reason = re.escape(operation) if operation != "MakeClosure" else r"MakeClosure [^)]+"
        check(p.returncode > 0 and not self.exe.exists(), source.stem, "accepted by --gc static", p.stdout[-500:])
        check(re.search(rf"--gc static cannot prove this program: [a-z -]+ at instruction \d+ \({reason}\)", p.stderr),
              source.stem, "expected", operation, p.stderr[-1500:])
        check(re.search(rf"(?m)^  at .+{source.stem}\.flet:{line}:[1-9]\d*\r?$", p.stderr),
              source.stem, "expected line", line, p.stderr[-1500:])

    def meter(self, units, lazy):
        if lazy not in self.probe.capacity:
            obj = self.probe.path / "deferred.o"
            subprocess.run([*self.probe.runtime_flags, DEFER, "-o", obj], check=True, timeout=120)
            self.probe.capacity[lazy] = obj
        self.probe.objects[0] = self.probe.capacity[lazy]
        return self.probe.link([p.with_suffix(".o") for p in units])

    def balance(self, label, units, want, lazy):
        """No candidate at any point, and nothing left once the roots are gone."""
        exe = self.meter(units, lazy)
        reports = {}
        for threshold in (1, 4096):
            for pool in (0, 256):
                run = subprocess.run([exe], cwd=self.folder, capture_output=True, timeout=60,
                                     env=dict(self.env, GRAPH_EXIT_REPORT="1", FROGLET_GC_IDLE_ONLY="0",
                                              FROGLET_GC_THRESHOLD=str(threshold), FROGLET_POOL_CAPACITY=str(pool)))
                # Checks every phase: collections, candidates, pending roots,
                # lost candidates, cells freed by a cycle, and the final ledger.
                rows = exit_rows(run, want, False, pool == 0, allow_allocations=True)
                reports[threshold, pool] = run, rows
                check(rows[1][8] > rows[0][8], label, "the program allocated nothing", rows)
                check((rows[4][10] > 0) == (pool > 0), label, "cell pool setting ignored", rows)
                check((rows[0][11] == 0) == lazy, label, "collector storage", rows)
        cells = {rows[1][4] for _, rows in reports.values()}
        check(len(cells) == 1, label, "live cells depend on the settings", cells)
        if not lazy:
            # The threshold must reach the runtime for the runs to differ.
            check(reports[1, 0][1][0][11] < reports[4096, 0][1][0][11], label, "threshold setting ignored")
        rows, pooled = reports[1, 0][1], reports[4096, 256][1]
        print(f"ok   {label}: 4 runs, collections=0 candidates=0 pending=0 lost=0"
              f" allocations={rows[1][8] - rows[0][8]} peak={rows[4][7]} live at return={rows[1][4]}"
              f" after release={rows[3][4]} final blocks={rows[4][5]} bytes={rows[4][6]}"
              f" pooled={pooled[4][10]} collector bytes={rows[0][11]}", flush=True)
        return reports[1, 0][0]


def faults(run, want):
    """The checks applied to a real report must notice a change to any row."""
    rows = run.stderr.splitlines()
    count = 0
    for i in range(len(rows)):
        # Collections, candidates, pending, lost, freed by a cycle, collector
        # bytes and interventions. After release, also cells, blocks and bytes.
        for field in (1, 2, 3, 4, 10, 12, 13) + ((5, 6, 7) if i >= 3 else ()):
            bits = rows[i].split()
            bits[field] = str(int(bits[field]) + 1).encode()
            text = b"\n".join(rows[:i] + [b" ".join(bits)] + rows[i + 1:]) + b"\n"
            try:
                exit_rows(subprocess.CompletedProcess([], 0, want, text), want, False, True, allow_allocations=True)
            except AssertionError:
                count += 1
                continue
            raise AssertionError(("undetected fault", rows[i], field))
    print(f"ok   {count} altered reports rejected", flush=True)


def dialogue(suite):
    original = ROOT / "Examples/Froglet/dialogue"
    copy = suite.folder / "dialogue"
    shutil.copytree(original, copy)
    want = (original / "expected-output.txt").read_bytes().replace(b"\r\n", b"\n")
    for mode, chunks in (("static", 128), ("static", 1), ("auto", 128), ("auto", 1), ("reference", 128)):
        lazy = LAZY and mode != "reference"
        units = suite.accept(copy / "main.flet", mode, want, lazy, chunks=chunks)
        report = suite.balance(f"dialogue {mode} {len(units)} unit{'s' if len(units) > 1 else ''}", units, want, lazy)
        if (mode, chunks) == ("static", 128):
            faults(report, want)
    for path in original.iterdir():
        if path.is_file():
            check(path.read_bytes() == (copy / path.name).read_bytes(), "the example changed", path.name)


def paths(suite):
    """Resolve the same package locally; run both native unit layouts."""
    project = suite.folder / "Examples/canon/path"
    package = suite.folder / "Packages/canon/path"
    shutil.copytree(ROOT / "Examples/canon/path", project)
    shutil.copytree(ROOT / "Packages/canon/path", package)
    pad = project / "project.pad"
    local, changes = re.subn(r'canon\.path\s*=\s*"\^0\.1\.0"',
                             'canon.path { path = "../../../Packages/canon/path" }', pad.read_text())
    check(changes == 1, "unexpected canon.path dependency")
    pad.write_text(local)
    subprocess.run([suite.frog, "install"], cwd=project, env=suite.env, check=True, timeout=90)
    want = (project / "expected.txt").read_bytes().replace(b"\r\n", b"\n")
    for chunks in (1, 128):
        for mode in ("reference", "auto", "static"):
            lazy = LAZY and mode != "reference"
            units = suite.accept(project / "main.flet", mode, want, lazy, chunks=chunks, extra=("--entry", "main"))
            suite.balance(f"canon.path {mode} {len(units)} units", units, want, lazy)


def limited_encoding(suite, mode, chunks, want, reference):
    """Compare every injected allocation up to a successful run after startup."""
    outputs = {}
    for pool, threshold in ((0, 1), (256, 4096)):
        env = dict(suite.env, FROGLET_POOL_CAPACITY=str(pool), FROGLET_GC_THRESHOLD=str(threshold),
                   FROGLET_GC_IDLE_ONLY="0", FROGLET_LEAK_REPORT="1")
        for key, limits in (("FROGLET_MEMORY_QUOTA", (1, 128, 512, 1024, 2048, 65536)),
                            ("FROGLET_FAIL_ALLOC_AT", range(1, 33))):
            errors = 0
            for value in limits:
                run = subprocess.run([suite.exe], env={**env, key: str(value)}, cwd=suite.folder,
                                     capture_output=True, timeout=30)
                index = pool, threshold, key, value
                result = run.returncode, run.stdout, run.stderr
                if reference is not None:
                    check(result == reference[index], mode, chunks, index, result, reference[index])
                check(b"still alive" not in run.stderr, "leak", mode, chunks, index, result)
                if run.returncode:
                    check(run.returncode > 0 and b"FLET9030" in run.stderr, mode, chunks, index, result)
                    errors += 1
                else:
                    check(result == (0, want, b""), mode, chunks, index, result)
                outputs[index] = result
            check(errors and not run.returncode, mode, chunks, key, pool, errors, result)
    print(f"ok   encoding {mode}, chunks={chunks}: {len(outputs)} quotas and injected failures", flush=True)
    return outputs


def native_lists(suite):
    # A tagged list with more than 16 elements can become a candidate even
    # if every item is an integer. Reassign an alias before the list dies.
    cases = {
        "nativeBytes": ('print(toUtf8("abc").length);\n', b"3\n"),
        "nativeText": ('String text = "abcdef";\nprint(text.substring(1, 2));\n', b"bc\n"),
        "nativeMethods": ("""\
String text = "  abca  ";
var t = text.trim().toUpper();
print(t.substring(1), t.contains("BC"), t.startsWith("A"), t.indexOf("B"));
""", b"BCA true true 1\n"),
        "nativePop": ("List<Int> items = [1, 2];\nitems.pop();\nprint(items.length);\n", b"1\n"),
        "nativeSlice": ("List<Int> items = [1, 2, 3];\nvar part = items[0:2];\nprint(part.length);\n", b"2\n"),
    }
    for name, (text, want) in cases.items():
        source = suite.folder / (name + ".flet")
        source.write_text(text)
        for mode in ("auto", "static"):
            suite.accept(source, mode, want, LAZY)
    source = suite.folder / "encoding.flet"
    source.write_text("""\
fun encode(text: String): List<UInt8> { return toUtf8(text); }
fun read(text: String): String {
    var bytes = encode(text);
    var alias = bytes;
    var part = alias[1:alias.length];
    alias = encode("short");
    return fromUtf8(part) + fromUtf8(bytes[0:1]) + fromUtf8(alias);
}
print(read("abcdefghijklmnopqrstuvwxyz"));
""")
    want = b"bcdefghijklmnopqrstuvwxyzashort\n"
    for chunks in (1, 128):
        baseline = None
        for mode in ("reference", "auto", "static"):
            lazy = LAZY and mode != "reference"
            units = suite.accept(source, mode, want, lazy, chunks=chunks)
            suite.balance(f"encoding {mode} {len(units)} units", units, want, lazy)
            results = limited_encoding(suite, mode, chunks, want, baseline)
            if baseline is None:
                baseline = results

    # These are actual collections on acyclic data. Neither a source-level
    # byte type nor the existence of a compact path proves the emitted layout.
    (suite.folder / "letters.txt").write_bytes(b"abcdefghijklmnopqrstuvwxyz")
    for name, text, failure, want in (
        ("anyBytes", """\
fun build(): Int {
    Any opaque = toUtf8("abcdefghijklmnopqrstuvwxyz");
    var items = opaque as List<Any>;
    var alias = items;
    alias.add("tail");
    alias = [];
    return items.length;
}
fun size(): Int { return build(); }
print(size());
""", "std.toUtf8", b"27\n"),
        ("fileBytes", """\
import std.fs as fs;
fun more(n: Int): Int { return n + 1; }
fun build(): Int {
    var items = fs.readBytes("letters.txt");
    var alias = items;
    alias = [];
    return more(items.length);
}
print(build());
""", "std.fs.readBytes", b"27\n"),
    ):
        source = suite.folder / (name + ".flet")
        source.write_text(text)
        for chunks in (1, 128):
            p = suite.build(source, "static", chunks)
            check(p.returncode > 0 and not suite.exe.exists() and f"(CallNative {failure})" in p.stderr,
                  name, chunks, p.stderr)
            p = suite.build(source, "auto", chunks)
            check(p.returncode == 0 and p.stderr.count(WARNING) == 1, name, chunks, p.stderr)
            response, = suite.folder.glob(".frog/cache/selfhost-rt/work_*/link.rsp")
            check(not deferred(response), name, chunks, "unproved list layout")
            units = linked_units(response) if chunks == 1 else [response.with_name("module.ll")]
            exe = suite.meter(units, False)
            run = subprocess.run([exe], cwd=suite.folder, capture_output=True, timeout=30,
                                 env=dict(suite.env, GRAPH_EXIT_REPORT="1", FROGLET_GC_THRESHOLD="1",
                                          FROGLET_GC_IDLE_ONLY="0", FROGLET_POOL_CAPACITY="0"))
            if name == "anyBytes" or chunks == 1:
                check(run.returncode == 83 and b"legacy collection during program" in run.stderr, name, chunks, run)
            run = subprocess.run([exe], cwd=suite.folder, capture_output=True, timeout=30,
                                 env=dict(suite.env, GRAPH_EXIT_REPORT="1", GRAPH_REFERENCE="1",
                                          FROGLET_GC_THRESHOLD="1", FROGLET_GC_IDLE_ONLY="0",
                                          FROGLET_POOL_CAPACITY="0"))
            check(run.returncode == 0 and run.stdout == want, name, chunks, run)
            exit_rows(run, want, b"finished 0 " not in run.stderr, True, allow_allocations=True)
        print(f"ok   {name}: both strict refusals; first collection intercepted with separate units", flush=True)


def failed_join(suite):
    """A toString method does not make an object a valid String for join."""
    source = suite.folder / "joinObjects.flet"
    source.write_text("""\
class Leaf { fun toString(): String { return "leaf"; } }
List<Leaf> items = [Leaf(), Leaf()];
print(items.join(","));
""", encoding="utf-8")
    suite.refuse(source, "CallNativeMethod join", 3)
    for mode in ("reference", "auto"):
        p = suite.build(source, mode)
        check(p.returncode == 0 and p.stderr.count(WARNING) == int(mode == "auto"), mode, p)
        response, = suite.folder.glob(".frog/cache/selfhost-rt/work_*/link.rsp")
        check(not deferred(response), mode, "unproved receiver of join")
        run = subprocess.run([suite.exe], cwd=suite.folder, env=suite.env, capture_output=True,
                             text=True, timeout=30)
        check((run.returncode, run.stdout, run.stderr) ==
              (2, "", "FLET3002: join expects a List of Strings.\n"), mode, run)
    print("ok   joinObjects: strict refusal and identical FLET3002 in reference and auto", flush=True)


def failed_cast(suite):
    """An uncaught cast error leaves the proved path but needs no collection."""
    source = suite.folder / "badCast.flet"
    source.write_text("""\
class Leaf { var n: Int = 1; }
class Other { var n: Int = 2; }
fun hide(x: Any): Any { return x; }
var seen = hide(Leaf());
print("start");
print((seen as Other).n);
""", encoding="utf-8")
    p = suite.build(source, "static")
    check(p.returncode == 0, "badCast", p.stderr[-1500:])
    units = [path.with_name("module.ll") for path in suite.folder.glob(".frog/cache/selfhost-rt/work_*/link.rsp")]
    exe = suite.meter(units, LAZY)
    for threshold in ("1", "4096"):
        for pool in ("0", "256"):
            run = subprocess.run([exe], cwd=suite.folder, capture_output=True, timeout=30,
                                 env=dict(suite.env, GRAPH_EXIT_REPORT="1", FROGLET_GC_IDLE_ONLY="0",
                                          FROGLET_GC_THRESHOLD=threshold, FROGLET_POOL_CAPACITY=pool))
            rows = re.findall(rb"^(?:before|returned|unrooted|finished) (.+)$", run.stderr, re.M)
            rows = [[int(x) for x in row.split()] for row in rows]
            check(run.returncode == 2 and run.stdout == b"start\n" and b"FLET2012: " in run.stderr, "badCast", run)
            check(len(rows) == 4 and not any(any(row[:4]) or row[9] or row[12] for row in rows), "badCast", rows)
            check(not rows[-1][4], "badCast", "retained cells", rows)
    print("ok   badCast: 4 runs, FLET2012 reported without a candidate, no live cell at exit", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("frog", type=Path)
    parser.add_argument("scratch", type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="graph-plain.", dir=args.scratch.resolve()) as work:
        folder = Path(work).resolve()
        suite = Suite(args.frog.resolve(), folder)
        dialogue(suite)
        paths(suite)
        native_lists(suite)

        def write(name, text):
            path = folder / (name + ".flet")
            path.write_text(text, encoding="utf-8")
            return path

        for name, (text, want) in PLAIN.items():
            source = write(name, text)
            suite.accept(source, "static", want.encode(), LAZY)
            units = suite.accept(source, "auto", want.encode(), LAZY)
            suite.balance(name, units, want.encode(), LAZY)
        failed_cast(suite)
        failed_join(suite)
        for name, (text, want, operation, line) in CYCLES.items():
            source = write(name, text)
            suite.refuse(source, operation, line)
            suite.accept(source, "auto", want.encode(), False, cyclic=True)
            units = suite.accept(source, "reference", want.encode(), False)
            suite.probe.inspect(name, units, want.encode(), suite.env, control=1)
        for name, (text, want, operation, line) in LIMITS.items():
            source = write(name, text)
            suite.refuse(source, operation, line)
            p = suite.build(source, "auto")
            check(p.returncode == 0 and p.stderr.count(WARNING) == 1, name, p.stderr[-1500:])
            run = subprocess.run([suite.exe], cwd=folder, env=suite.env, capture_output=True, timeout=30)
            check((run.returncode, run.stdout, run.stderr) == (0, want.encode(), b""), name, run)
            response, = folder.glob(".frog/cache/selfhost-rt/work_*/link.rsp")
            check(not deferred(response), name, "collector buffers deferred without a proof")
        print(f"ok   {len(CYCLES)} cycles refused and measured; {len(LIMITS)} other refusals name their operation"
              " and line; auto runs all of them with the usual buffers")


if __name__ == "__main__":
    main()
