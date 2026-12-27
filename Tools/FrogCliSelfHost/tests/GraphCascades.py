"""Removing a private cycle must not strand the dead cells of a separate chain.

Use the real native objects, with and without a collection sentinel. A second
run at 100x the iterations distinguishes bounded storage from one block per
call. Keep pressure, failure and dispatch tests separate from the fast path.
"""
import os
from pathlib import Path
import subprocess
import sys
import tempfile

from GraphRings import (BUFFERS, CANDIDATES, CELLS, CLASSES, COLLECTIONS, HOOKS,
                        LOST, PENDING, PEAK, TAKEN, Log, Program, Suite, ring, ring_value)


CHAIN = """\
class Step {
    var value: Int = 0;
    var next: Step? = null;
    fun tag(): Int { return this.value + 7; }
    fun toString(): String { print("display"); return "step"; }
    fun equals(other: Step): Bool { print("equal"); return true; }
    fun hashCode(): Int { print("hash"); return 1; }
    fun dispose() { print("disposed"); }
}
fun chain(x: Int): Int {
    var a = Step(); var b = Step(); var c = Step();
    b.value = x;
    LINKS
    return b.value;
}
"""
ORDERS = ("a.next = b; b.next = c;", "c.next = b; b.next = a;")


def fixture(links, mixed, turns):
    source = CHAIN.replace("LINKS", links)
    if mixed:
        source = CLASSES.splitlines()[0] + "\n" + source + ring(2)
    body = "chain(i)" + (" + ring2(i)" if mixed else "")
    source += f"""\
fun run(n: Int): Int {{
    Int total = 0;
    for (i in 0..n) {{ total = total + {body}; }}
    return total;
}}
print(run({turns}));
"""
    total = turns * (turns - 1) // 2
    if mixed:
        total += turns * (ring_value(2, 0) + ring_value(2, turns - 1)) // 2
    return source, f"{total}\n"


def protected(program, mode, options):
    env = dict(program.suite.env, **options, GRAPH_EXIT_REPORT="1")
    p = subprocess.run([program.logged[mode]], env=env, capture_output=True, timeout=60)
    assert (p.returncode, p.stdout) == (0, program.want), (program.label, options, p)
    got = Log(p)
    assert not got.said and not got.choices, (program.label, got.answer(), got.choices[:2])
    assert list(got.rows) == ["before", "returned", "settled", "unrooted", "finished"]
    for phase, row in got.rows.items():
        assert not any(row[i] for i in (COLLECTIONS, CANDIDATES, PENDING, LOST, HOOKS)), (phase, row)
    assert not got.rows["unrooted"][CELLS], got.rows
    start, end = got.rows["before"], got.rows["returned"]
    assert start[TAKEN] == end[TAKEN], got.rows
    return end[PEAK], end[BUFFERS]


def chains(suite):
    for order, links in enumerate(ORDERS):
        for mixed in (False, True):
            small = {}
            for turns in (10_000, 1_000_000):
                label = f"chain{order}{'Ring' if mixed else 'Only'}{turns}"
                program = Program(suite, label, *fixture(links, mixed, turns), [2] if mixed else [], 0, False)
                program.build("reference")
                program.build("auto", chunks=1 if order else 128)
                ref = Log(suite.run(program.logged["reference"], {}))
                assert ref.answer() == (0, program.want, b"") and not ref.rows["finished"][CELLS], ref.rows
                assert ref.rows["returned"][CANDIDATES] >= turns, ref.rows
                for mode in ("reference", "auto"):
                    plain = suite.run(program.plain[mode], {})
                    assert (plain.returncode, plain.stdout, plain.stderr) == ref.answer(), (label, mode, plain)
                for threshold in ("1", "4096"):
                    for pool in ("0", "256"):
                        opts = dict(FROGLET_GC_THRESHOLD=threshold, FROGLET_POOL_CAPACITY=pool)
                        peak = protected(program, "auto", opts)
                        assert small.setdefault((threshold, pool), peak) == peak, (label, opts, small, peak)
                if turns == 10_000:
                    for opts in ({"FROGLET_MEMORY_QUOTA": "4096"}, {"FROGLET_FAIL_ALLOC_AT": "9"},
                                 {"FROGLET_FAIL_ALLOC_ONE_IN": "17", "FROGLET_FAIL_ALLOC_SEED": "7"}):
                        before, after = [suite.run(program.plain[mode], opts) for mode in ("reference", "auto")]
                        assert (before.returncode, before.stdout, before.stderr) == (
                            after.returncode, after.stdout, after.stderr), (label, opts, before, after)
                print(f"ok   {label}: reference peak {ref.rows['returned'][PEAK]}, auto {peak[0]} bytes,"
                      " no takes, candidates or collections in the loop", flush=True)
                program.drop()


def effects(suite):
    for label, body, want in (
            ("method", "return b.tag();", "12\n"),
            ("display", 'print("${b}"); return b.value;', "display\nstep\n5\n"),
            ("equal", "print(a == b); return b.value;", "equal\ntrue\n5\n")):
        source = CHAIN.replace("LINKS", ORDERS[0]).replace("return b.value;", body) + "print(chain(5));\n"
        program = Program(suite, label, source, want, [], 0, False)
        for mode in ("reference", "auto"):
            program.build(mode)
            p = suite.run(program.plain[mode], {})
            assert (p.returncode, p.stdout, p.stderr) == (0, program.want, b""), (label, mode, p)
            ir = "".join(path.read_text() for path in program.code[mode][1])
            assert "label %unlimited" not in ir and "@flcall_.limited." not in ir, (label, mode)
        program.drop()
    print("ok   calls, display and equality still dispatch to the receiver")


if __name__ == "__main__":
    if os.name == "nt":
        print("skip cascades: Windows has no standalone graph adapter")
    else:
        with tempfile.TemporaryDirectory(dir=sys.argv[2], prefix="graph-cascades.") as work:
            suite = Suite(Path(sys.argv[1]).resolve(), Path(work).resolve())
            try:
                chains(suite)
                effects(suite)
            finally:
                suite.workers.shutdown()
