"""python3 -B GraphRings.py <native frog> <scratch folder>

Compare native executables under a quota or injected allocation failures
with --gc reference, over cell pools and collection thresholds.

A limited call can keep the cells of a private ring without its links
(graph.cells) or run the original body (graph.original). The choice belongs
to fletllvm_graph_immediate. Each program is run in three forms:

* the executables as built, compared on exit code, output and errors;
* their unmodified objects, linked again with a runtime that logs every
  choice and the allocator's own counters. Requests, failures and the state
  of the injected sequence must match the reference in every run;
* once per kind, a copy of the IR with a mark in each block, to check that
  the logged choice is the path really taken.

Forcing the wrong choice must be noticed: the last check of each kind runs
the same comparison with that fault and requires a difference.

The programs never change the settings of their own memory domain. A foreign
function that does so is outside this suite.
"""
import argparse
from concurrent.futures import ThreadPoolExecutor
import os
from pathlib import Path
import re
import subprocess
import tempfile

from GraphProbe import ROOT, GraphProbe, linked_runtime


MAX = 2**63 - 1
OFF = 2**40
CLASSES = """\
class Node { var value: Int = 0; var next: Node? = null; }
class Wide { var left: Wide? = null; var value: Int = 0; var right: Wide? = null; var spare: Int = 4; }
"""
# Neither function closes a cycle. The order of the locals decides whether a
# release inside another release leaves a candidate behind at a threshold of 1.
CHAINS = """\
fun retain(x: Int): Node { var fresh = Node(); fresh.value = x; return fresh; }
fun forward(x: Int): Int {
    var a = Node(); var b = Node(); var c = Node();
    c.value = x;
    a.next = b; b.next = c;
    return ((a.next as Node).next as Node).value;
}
fun backward(x: Int): Int {
    var a = Node(); var b = Node(); var c = Node();
    a.value = x;
    c.next = b; b.next = a;
    return ((c.next as Node).next as Node).value;
}
"""
FOREIGN = 'extern "c" fun abs(n: Int32): Int32;\n'

# Log each choice of the real adapter without touching the program's object.
WITNESS = r"""
#define fletllvm_graph_immediate graph_choice
#include "fletllvm-graph-world.c"
#undef fletllvm_graph_immediate
#include <stdio.h>
#include <stdlib.h>

int32_t fletllvm_graph_immediate(int32_t closed) {
    int32_t chosen = graph_choice(closed);
    const char *forced = getenv("GRAPH_FORCE");
    fprintf(stderr, "choice %d %d %llu\n", (int)closed, (int)chosen,
            (unsigned long long)froglet_world_now->roots.count);
    return forced != NULL ? atoi(forced) : chosen;
}

__attribute__((destructor)) static void graph_account(void) {
    const FrogletWorld *world = froglet_world_now;
    if (world != NULL)
        fprintf(stderr, "account %llu %llu %llu\n", (unsigned long long)world->requests,
                (unsigned long long)world->failed, (unsigned long long)world->random);
}
"""
# The columns of GraphProbe's report.
COLLECTIONS, CANDIDATES, PENDING, LOST, CELLS, BLOCKS, BYTES, PEAK, TAKEN, CYCLES, POOLED, BUFFERS, HOOKS = range(13)
LEDGER = (LOST, PENDING, CELLS, BLOCKS, BYTES, PEAK, TAKEN, POOLED)


def ring(size, fault=None, wide=False, name=None):
    """A ring of `size` nodes. `fault` places a checked sum: before the first
    link, between the first and the last one, or only after the last one."""
    kind = "Wide" if wide else "Node"
    fields = ["left", "right"] if wide else ["next"]
    edge = lambda i: fields[i % len(fields)]
    lines = [f"fun {name or f'ring{size}'}(x: Int): Int {{",
             "    " + " ".join(f"var n{i} = {kind}();" for i in range(size))]
    late = size - 1 if fault == "midway" else None
    for i in range(size):
        if i != late:
            lines.append(f"    n{i}.value = x{'' if fault else f' + {i + 1}'};")
    if fault == "before":
        lines.append("    n0.value = x + 1;")
    for i in range(size):
        if i == late:
            lines.append(f"    n{i}.value = x + 1;")
        lines.append(f"    n{i}.{edge(i)} = n{(i + 1) % size};")
    # The receiver is on the operand stack during this product.
    lines.append("    n0.value = n0.value * 3;")
    lines.append("    var at = n0;\n    Int total = 0;")
    for hop in range(1, size + 1):
        lines.append(f"    at = at.{edge(hop - 1)} as {kind};")
        lines.append(f"    total = total + at.value * {hop};")
    return "\n".join(lines + ["    return total;", "}"]) + "\n"


def ring_value(size, x):
    values = [x + i + 1 for i in range(size)]
    values[0] *= 3
    return sum(values[hop % size] * hop for hop in range(1, size + 1))


def mixed(foreign):
    """Every accepted size, one ring too large, and other users of the pool."""
    rows, answers = [], []

    def show(call, want):
        rows.append(f"print({call}{', abs(-6)' if foreign else ''});")
        answers.append(f"{want}{' 6' if foreign else ''}\n")

    show("ring1(10)", ring_value(1, 10))
    rows.append("var first = retain(1);")
    show("ring2(20)", ring_value(2, 20))
    rows.append("var second = retain(2);")
    show("ring3(-30)", ring_value(3, -30))
    show("wide4(5)", ring_value(4, 5))
    for i, chain in enumerate(("forward", "backward")):
        show(f"{chain}({i + 7})", i + 7)
        show(f"ring2({i + 40})", ring_value(2, i + 40))
        show(f"ring3({i + 50})", ring_value(3, i + 50))
    rows.append("first = retain(3);")
    show("ring8(60)", ring_value(8, 60))
    show("ring9(70)", ring_value(9, 70))
    rows.append("var third = retain(4);")
    show("ring2(80)", ring_value(2, 80))
    show("first.value * 100 + second.value * 10 + third.value", 324)
    source = (FOREIGN if foreign else "") + CLASSES + CHAINS
    source += "".join(ring(n) for n in (1, 2, 3, 8, 9)) + ring(4, wide=True, name="wide4")
    # Sizes with private cells, then the size of the ring of each call.
    return source + "\n".join(rows) + "\n", "".join(answers), [1, 2, 3, 4, 8], 10


def overflow(place, foreign):
    """One good call, then a sum that overflows. No handler: the program ends."""
    size = 3
    bad = MAX // 2 if place == "after" else MAX
    tail = ", abs(-6)" if foreign else ""
    source = (FOREIGN if foreign else "") + CLASSES + ring(size, place, name="fault")
    source += f"print(fault(5){tail});\nprint(fault({bad}){tail});\n"
    values = [5, 5, 5]
    if place == "before":
        values[0] = 6
    if place == "midway":
        values[-1] = 6
    values[0] *= 3
    want = sum(values[hop % size] * hop for hop in range(1, size + 1))
    # An overflow inside a partly closed chain leaves a candidate behind.
    return source, f"{want}{' 6' if foreign else ''}\n", [] if place == "midway" else [size], 0 if place == "midway" else 2


def limited_blocks(ir):
    """The allocations of each graph.cells block, and the wiring of its test."""
    sizes = []
    for body in re.findall(r"^define [^\n]*@flcall_\.limited\.[^\n]*\n(.*?)^}", ir, re.S | re.M):
        if "graph.cells:" not in body:
            continue
        test = re.search(r"(%\w+) = call i32 @fletllvm_graph_immediate\(i32 [01]\)\n"
                         r"  (%\w+) = icmp ne i32 \1, 0\n"
                         r"  br i1 \2, label %graph\.cells, label %graph\.original\ngraph\.cells:\n", body)
        assert test and body.count("\ngraph.original:\n") == 1, body[:1200]
        cells = body[test.end():body.index("\ngraph.original:\n")]
        taken = cells.count("call i64 @fletllvm_new_object(")
        assert cells.count("  ret i64 ") == 1 and "@fletllvm_keep" not in cells and "@fl_keep" not in cells, cells
        sizes.append(taken)
    return sorted(sizes)


class Program:
    def __init__(self, suite, label, source, want, sizes, choices, foreign):
        self.suite, self.label, self.want = suite, label, want.encode()
        self.sizes, self.choices, self.foreign = sizes, choices, foreign
        self.path = suite.folder / (label + ".flet")
        self.path.write_text(source, encoding="utf-8")
        self.plain, self.logged, self.code = {}, {}, {}

    def build(self, mode, chunks=128, tag=None):
        suite, tag = self.suite, tag or mode
        exe = suite.folder / f"{self.label}-{tag}"
        suite.command(suite.frog, "build", "--native", "--release", "--clang", "--keep-ir", "--gc-warning", "off",
                      "--chunks", str(chunks), "--gc", mode, self.path, "-o", exe)
        response, = suite.folder.glob(f".frog/cache/selfhost-rt/work_{self.label}-*/link.rsp")
        objects = [Path(row.strip('"')) for row in response.read_text().splitlines()]
        code = [p for p in objects if not p.name.startswith(("froglet-rt-", "fletllvm-full-rt-"))]
        modules = [p.with_suffix(".ll") for p in code if p.with_suffix(".ll").is_file()]
        assert modules and (len(modules) == 1) == (chunks >= 128), modules
        ir = "\n".join(p.read_text(encoding="utf-8") for p in modules)
        sizes = limited_blocks(ir)
        assert sizes == (self.sizes if mode != "reference" else []), (self.label, tag, "private rings", sizes)
        flags = set(re.findall(r"@fletllvm_graph_immediate\(i32 ([01])\)", ir))
        assert flags == ({str(int(not self.foreign))} if sizes else set()), (self.label, tag, flags)
        # The adapter must come from this build, not from a cached runtime.
        key = Path(str(linked_runtime(response)) + ".key").read_text()
        command, = (s for s in key.splitlines() if " -c " in s and
                    ("fletllvm-froglet-rt.c" in s or "fletllvm-graph-world.c" in s))
        adapter = "fletllvm-graph-world.c" in command
        assert adapter == bool(sizes), (self.label, tag, "linked adapter", adapter)
        self.plain[tag] = exe
        self.logged[tag] = suite.link(self.label + "-" + tag + "-log", code)
        self.code[tag] = code, modules

    def marked(self, mode):
        """The same program with a visit in each block instead of trusting the log."""
        code, (module,) = self.code[mode]
        ir = module.read_text(encoding="utf-8")
        marked = ir
        for block, site in (("graph.cells", 1), ("graph.original", 2)):
            marked = marked.replace(f"\n{block}:\n", f"\n{block}:\n  call void @graph_visit(i32 {site})\n")
        assert marked.count("@graph_visit(") == 2 * len(self.sizes)
        copy = self.suite.folder / (self.label + "-marked.ll")
        copy.write_text(marked + "\ndeclare void @graph_visit(i32)\n", encoding="utf-8")
        exe = self.suite.link(copy.stem, [copy if p == module.with_suffix(".o") else p for p in code])
        copy.unlink()
        return exe

    def drop(self):
        for p in [*self.plain.values(), *self.logged.values()]:
            p.unlink()


class Log:
    """One run of a program linked with the witness."""

    def __init__(self, run):
        self.code, self.out = run.returncode, run.stdout
        self.rows, self.choices, self.visits, self.account, said = {}, [], [], None, []
        for line in run.stderr.splitlines():
            word, *rest = line.split() or [b""]
            if word in (b"before", b"returned", b"settled", b"unrooted", b"finished") and len(rest) == 13:
                self.rows[word.decode()] = [int(x) for x in rest]
            elif word == b"choice":
                self.choices.append(tuple(int(x) for x in rest))
            elif word == b"visit":
                self.visits.append(int(rest[0]))
            elif word == b"account":
                self.account = tuple(int(x) for x in rest)
            else:
                said.append(line)
        self.said = b"\n".join(said)
        # A constant can fail before the program is entered: no row and no call.
        entered = {"before", "returned", "unrooted", "finished"} <= set(self.rows)
        assert self.account and (entered or (self.code and not self.rows and not self.choices)), run

    def answer(self):
        return self.code, self.out, self.said


def settings(pool, threshold, limit):
    env = {"FROGLET_POOL_CAPACITY": str(pool)}
    if threshold is not None:
        env["FROGLET_GC_THRESHOLD"] = str(threshold)
    return dict(env, **{k: str(v) for k, v in limit.items()})


class Suite:
    def __init__(self, frog, folder):
        self.frog, self.folder = frog, folder
        self.env = {k: v for k, v in os.environ.items() if not k.startswith(("FROG", "GRAPH_"))}
        self.env.update(HOME=str(folder), USERPROFILE=str(folder), TMPDIR=str(folder), TEMP=str(folder),
                        TMP=str(folder), FROG_REPO_ROOT=str(ROOT), FROG_FLETOBJ="0", FROG_JOBS="4", NO_COLOR="1")
        self.runs = self.failed = self.peak = self.waited = 0
        self.stranded = False
        self.seen = set()
        self.probe = GraphProbe(folder)
        witness = self.probe.path / "witness.c"
        witness.write_text(WITNESS)
        self.probe.objects[0] = self.probe.path / "witness.o"
        self.command(*self.probe.runtime_flags[:-1], witness, "-o", self.probe.objects[0])
        self.workers = ThreadPoolExecutor(4)

    def command(self, *cmd):
        p = subprocess.run(cmd, cwd=self.folder, env=self.env, capture_output=True, timeout=300)
        if p.returncode:
            raise AssertionError((cmd, p.returncode, p.stdout[-600:], p.stderr[-1500:]))
        self.peak = max(self.peak, sum(p.lstat().st_size for p in self.folder.rglob("*") if p.is_file()))

    def link(self, name, code):
        exe = self.folder / name
        self.probe.link(code).rename(exe)
        return exe

    def run(self, exe, options, **more):
        env = dict(self.env, GRAPH_EXIT_REPORT="1", GRAPH_REFERENCE="1", **options, **more)
        run = subprocess.run([exe], cwd=self.folder, env=env, capture_output=True, timeout=60)
        assert run.returncode >= 0, (exe.name, options, run)
        return run

    def pairs(self, program, points, tags, logged=True, **more):
        """Run the reference and each tag at each point, in order."""
        files = program.logged if logged else program.plain

        def one(point):
            options = settings(*point)
            return point, self.run(files["reference"], options), [self.run(files[t], options, **more) for t in tags]

        for point, ref, others in self.workers.map(one, points):
            self.runs += 1 + len(others)
            yield point, ref, others

    def same(self, program, point, tag, ref, got):
        """Raise on the first observable difference between two logged runs."""
        pool, threshold, limit = point
        where = program.label, tag, settings(*point)
        assert got.answer() == ref.answer(), (*where, "answer", ref.answer(), got.answer())
        assert got.account == ref.account, (*where, "requests, failures, sequence", ref.account, got.account)
        assert set(got.rows) == set(ref.rows), (*where, "phases", set(ref.rows), set(got.rows))
        if not ref.rows:
            return
        end = [row["finished"][i] for row in (ref.rows, got.rows) for i in (CELLS, BYTES, POOLED, TAKEN)]
        assert end[:4] == end[4:], (*where, "final cells, bytes, pool, allocations", end)
        assert not got.rows["finished"][CELLS] and not got.rows["finished"][LOST], (*where, got.rows)
        # In a closed program without quota or pool the private cells are used
        # whatever is pending. An ordinary candidate then waits longer than in
        # the reference, where the ring's own release collects it. Only the
        # storage in between can differ: no admission depends on it.
        waits = any(chosen and roots for _, chosen, roots in got.choices)
        assert not waits or (not program.foreign and pool == 0 and "FROGLET_MEMORY_QUOTA" not in limit), where
        self.waited += waits
        if threshold == 1 and not waits:
            # Immediate collection: the same storage at every point, not only at the end.
            for phase in ref.rows:
                a, b = ([rows[phase][i] for i in LEDGER] for rows in (ref.rows, got.rows))
                assert a == b, (*where, phase, "storage", a, b)
        if not any(choice[1] for choice in got.choices):
            assert got.rows == ref.rows, (*where, "the original path differs", ref.rows, got.rows)

    def expected(self, program, point, got):
        """The documented condition, computed from the settings of the run."""
        pool, threshold, limit = point
        closed = not program.foreign
        for flag, chosen, roots in got.choices:
            direct = closed and pool == 0 and "FROGLET_MEMORY_QUOTA" not in limit
            assert flag == closed and chosen == (direct or (threshold == 1 and roots == 0)), (
                program.label, settings(*point), got.choices)
            self.seen.add((closed, direct, threshold == 1, roots != 0, pool != 0, chosen))

    def points(self, program, combos):
        """Each request in turn, a random sequence, and each step of a quota."""
        for pool, threshold in combos:
            free = Log(self.run(program.logged["reference"], settings(pool, threshold, {"FROGLET_MEMORY_QUOTA": OFF})))
            total, peak = free.account[0], free.rows["finished"][PEAK]
            for i in range(1, total + 2):
                yield pool, threshold, {"FROGLET_FAIL_ALLOC_AT": i}
            for rate in (2, 5, 17, 61):
                for seed in (1, 7, 90001):
                    yield pool, threshold, {"FROGLET_FAIL_ALLOC_ONE_IN": rate, "FROGLET_FAIL_ALLOC_SEED": seed}
            for quota in [*range(8, peak + 17, 8), OFF]:
                yield pool, threshold, {"FROGLET_MEMORY_QUOTA": quota}

    def matrix(self, program, combos, tags):
        points = list(self.points(program, combos))
        failures = cells = original = 0
        for point, ref, others in self.pairs(program, points, tags):
            ref = Log(ref)
            assert not ref.choices, (program.label, "the reference has a choice", point)
            failures += ref.account[1] > 0
            self.stranded |= point[1] == 1 and bool(ref.rows) and ref.rows["returned"][PENDING] > 0
            for tag, got in zip(tags, map(Log, others)):
                self.same(program, point, tag, ref, got)
                self.expected(program, point, got)
                assert len(got.choices) <= program.choices, (program.label, got.choices)
                if not got.account[1]:
                    assert got.out == program.want and len(got.choices) == program.choices, (program.label, tag, point, got.out)
                cells += sum(c[1] for c in got.choices)
                original += sum(not c[1] for c in got.choices)
        assert 0 < failures < len(points), (program.label, failures, len(points))
        assert not program.sizes or (cells and original), (program.label, "one path never ran", cells, original)
        self.failed += failures
        return len(points), failures, cells, original

    def shipped(self, program, combos, tags):
        """The executables as built, with nothing linked in."""
        points = [p for p in self.points(program, combos)]
        for point, ref, others in self.pairs(program, points, tags, logged=False):
            for tag, got in zip(tags, others):
                a, b = ((r.returncode, r.stdout, r.stderr) for r in (ref, got))
                assert a == b, (program.label, tag, settings(*point), a, b)
        return len(points)

    def sensitivity(self, program):
        """A wrong choice in either direction. Only the unsafe one may differ."""
        combos = [(256, 4096), (2, 4096)]
        points = list(self.points(program, combos))
        noticed = 0
        for point, ref, (got,) in self.pairs(program, points, ["auto"], GRAPH_FORCE="1"):
            try:
                self.same(program, point, "auto", Log(ref), Log(got))
            except AssertionError:
                noticed += 1
        assert noticed, (program.label, "a wrong choice was not noticed")
        # The original path at a threshold of one is always valid.
        for point, ref, (got,) in self.pairs(program, list(self.points(program, [(2, 1)])), ["auto"], GRAPH_FORCE="0"):
            self.same(program, point, "auto", Log(ref), Log(got))
        return noticed, len(points)

    def taken(self, program):
        """The logged choice is the block that ran."""
        exe = program.marked("auto")
        for point in ((3, 1, {"FROGLET_MEMORY_QUOTA": OFF}), (256, 4096, {"FROGLET_MEMORY_QUOTA": OFF}),
                      (0, None, {"FROGLET_FAIL_ALLOC_AT": OFF})):
            got = Log(self.run(exe, settings(*point)))
            assert got.out == program.want and len(got.choices) == program.choices, (program.label, point, got.out)
            assert got.visits == [1 if c[1] else 2 for c in got.choices], (program.label, point, got.choices, got.visits)
        # Without a limit neither block runs.
        got = Log(self.run(exe, settings(256, 1, {})))
        assert got.out == program.want and not got.choices and not got.visits, (program.label, got.choices)
        exe.unlink()


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("frog", type=Path)
    parser.add_argument("scratch", type=Path)
    args = parser.parse_args()
    if os.name == "nt":
        print("skip private rings: Windows builds do not link the adapter")
        return
    immediate = [(pool, 1) for pool in (0, 1, 2, 3, 7, 8, 9, 256)]
    deferred = [(pool, t) for t in (2, 4096, None) for pool in (0, 2, 256)]
    few = [(0, 1), (2, 1), (256, 1), (0, None), (256, None)]
    with tempfile.TemporaryDirectory(dir=args.scratch.resolve(), prefix="graph-rings.") as work:
        suite = Suite(args.frog.resolve(), Path(work).resolve())
        for foreign in (False, True):
            kind = "foreign" if foreign else "closed"
            program = Program(suite, "mixed" + kind.title(), *mixed(foreign), foreign)
            program.build("reference")
            program.build("auto")
            suite.taken(program)
            tags = ["auto"]
            if not foreign:
                program.build("auto", chunks=1, tag="split")
                tags.append("split")
            points, failures, cells, original = suite.matrix(program, immediate + deferred, tags)
            print(f"ok   {kind} rings of 1, 2, 3, 4 and 8, one of 9: {points} settings, {failures} failures,"
                  f" private cells {cells} times, original body {original} times", flush=True)
            print(f"ok   {kind} executables as built: {suite.shipped(program, few, tags)} settings", flush=True)
            noticed, points = suite.sensitivity(program)
            print(f"ok   {kind} wrong choice noticed at {noticed} of {points} settings", flush=True)
            program.drop()
            for place in ("before", "midway", "after"):
                program = Program(suite, place + kind.title(), *overflow(place, foreign), foreign)
                program.build("reference")
                program.build("auto")
                check_overflow(suite, program, place)
                points, failures, cells, original = fault_matrix(suite, program, immediate + deferred)
                suite.shipped(program, few, ["auto"])
                print(f"ok   {kind} overflow {place} the links: {points} settings, {failures} failed allocations,"
                      f" private cells {cells} times, original body {original} times", flush=True)
                program.drop()
        strict(suite)
        # If the runtime can strand a candidate at a threshold of one, a ring
        # must have met it: on the original body, or privately without a pool.
        for closed in (True, False):
            assert ((closed, False, True, True, True, False) in suite.seen) == suite.stranded, suite.seen
        assert suite.waited, "no candidate waited behind a private ring"
        suite.workers.shutdown()
        print(f"ok   {suite.runs} runs, {suite.failed} failure points, at most {suite.peak / 2**20:.1f} MiB on disk")


def check_overflow(suite, program, place):
    """The unlimited program stops at the overflow, after its first answer."""
    for tag, exe in program.plain.items():
        p = suite.run(exe, {})
        assert p.returncode > 0 and p.stdout == program.want and b"FLET2003" in p.stderr, (program.label, tag, p)


def fault_matrix(suite, program, combos):
    points = list(suite.points(program, combos))
    failures = cells = original = 0
    for point, ref, (got,) in suite.pairs(program, points, ["auto"]):
        ref, got = Log(ref), Log(got)
        suite.same(program, point, "auto", ref, got)
        suite.expected(program, point, got)
        code = b"FLET9030" if got.account[1] else b"FLET2003"
        assert got.code > 0 and code in got.said, (program.label, settings(*point), got.answer())
        failures += got.account[1] > 0
        cells += sum(c[1] for c in got.choices)
        original += sum(not c[1] for c in got.choices)
        assert len(got.choices) <= program.choices, (program.label, got.choices)
    assert 0 < failures < len(points), (program.label, failures)
    assert not program.sizes or (cells and original), (program.label, cells, original)
    suite.failed += failures
    return len(points), failures, cells, original


def strict(suite):
    """--gc static accepts only the rings; its limited bodies are the same."""
    calls = [(n, x) for n in (1, 2, 3, 8, 2) for x in (4, 9)]
    source = CLASSES.splitlines()[0] + "\n" + "".join(ring(n) for n in (1, 2, 3, 8))
    source += "".join(f"print(ring{n}({x}));\n" for n, x in calls)
    want = "".join(f"{ring_value(n, x)}\n" for n, x in calls)
    program = Program(suite, "strict", source, want, [1, 2, 3, 8], len(calls), False)
    program.build("reference")
    program.build("static")
    combos = [(0, 1), (1, 1), (8, 1), (256, 1), (0, None), (256, None)]
    points, failures, cells, original = suite.matrix(program, combos, ["static"])
    suite.shipped(program, combos, ["static"])
    print(f"ok   strict rings: {points} settings, {failures} failures, private cells {cells} times,"
          f" original body {original} times", flush=True)
    program.drop()


if __name__ == "__main__":
    main()
