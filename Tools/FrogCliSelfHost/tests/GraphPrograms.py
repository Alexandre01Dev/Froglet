"""GraphPrograms.py <native frog> <scratch folder> [--probe | --replay DIGITS SLOT VALUE ...]

Use GraphStates' two roots and ordered strong links. For a batch, save all
receivers first and check the final state after sequential Froglet writes.
This tests neither atomicity nor the intermediate states of a batch.
The nullable reader observes every reachable slot, including clears. For
non-null writes in small linked graphs also check straight-line reads of all
non-null slots under --gc static. The two versions have the same oracle.

The fixture's node variables and saved aliases can keep displaced nodes
alive. These are value and alias checks; they cannot establish reclamation
at the write. --probe measures the separate, fully projected batch only.

Each output row has a matching entry in <batch>.cases and a standalone
source in <batch>/. Replay up to four initial nodes and one fresh node:
python3 -B GraphPrograms.py ./frog ./scratch --replay 10203020 2 3
"""
import argparse
import os
from pathlib import Path
from random import Random
import shlex
import subprocess
import sys
import tempfile

from GraphProbe import GraphProbe, linked_units, verify_guards
from GraphStates import LIMIT, SEED, WITNESSES, oracle


ROOT = Path(__file__).resolve().parents[3]
MAX_INITIAL = 4
FIELDS = ("left", "right")
CELL = """class Cell {
    var mark: Int = 0;
    var left: Cell? = null;
    var right: Cell? = null;
}
"""
READER = """fun digit(item: Cell?): Int {
    if (item == null) { return 0; }
    return (item as Cell).mark;
}
"""


def cases():
    for digits, edits, *_ in WITNESSES:
        if 2 < len(digits) <= 2 + 2 * MAX_INITIAL:
            yield tuple(map(int, digits)), edits
    yield (1, 1, 2, 2, 0, 1), ((3, 2),)  # Same value through a shared owner.
    rng = Random(SEED)
    for n in range(1, LIMIT + 1):
        # Cover every owner and both sides, including writes through a
        # multi-hop path. Install an existing identity over null as well.
        for slot in range(2 + 2 * n):
            for empty in ((False, True) if n == LIMIT else (False,)):
                while True:
                    before = tuple(rng.randrange(n + 1) for _ in range(2 + 2 * n))
                    if ((before[slot] == 0) == empty and any(before[2:])
                            and not oracle(before)[2]):
                        break
                targets = [v for v in range(1, n + 1) if v != before[slot]]
                yield before, ((slot, rng.choice(targets) if targets else n + 1),)
                if n == LIMIT and not empty:
                    yield before, ((slot, 0),)


def key(case):
    before, edits = case
    return "".join(map(str, before)) + "".join(f" {slot} {value}" for slot, value in edits)


def projected(case):
    before, edits = case
    return (2 < len(before) <= 2 + 2 * LIMIT and len(edits) <= 2
            and all(value for _, value in edits)
            and (any(slot >= 2 for slot, _ in edits) or any(before[2:])))


def paths(slots):
    """Find one shortest root path to each owner; still read duplicate edges."""
    nodes = {}
    reads = {0: "root0", 1: "root1"}
    queue = [0, 1]
    for slot in queue:
        node = slots[slot]
        if node and node not in nodes:
            nodes[node] = f"({reads[slot]} as Cell)"
            for side, field in enumerate(FIELDS):
                index = 2 * node + side
                reads[index] = f"{nodes[node]}.{field}"
                queue.append(index)
    return nodes, reads


def observation(slots, base, straight):
    _, reads = paths(slots)
    terms = []
    for slot, path in sorted(reads.items()):
        if straight and slots[slot] == 0:
            continue
        digit = f"({path} as Cell).mark" if straight else f"digit({path})"
        terms.append(f"{digit} * {base ** (len(slots) - slot - 1)}")
    return " +\n        ".join(terms)


def program(case, straight):
    before, edits = case
    n = len(before) // 2 - 1
    written = list(before)
    for slot, value in edits:
        written[slot] = value
    fresh = n + 1 in written
    if fresh:
        written.extend((0, 0))
    after, _, _ = oracle(written)
    # Give a surviving alias a new, distinct digit after the link write.
    targets = [value for _, value in edits] + [before[slot] for slot, _ in edits]
    saved = next((node for node in targets if node and node in after), max(after))
    changed = len(after) // 2
    base = changed + 1
    # One digit per *slot*, including null and unreachable slots. The
    # reference calculation uses only labelled states, never emitted paths.
    # Even 4 -> 5 nodes fit: 7**22 < 2**63.
    want = 0
    for node in before:
        want = want * base + node
    for node in after:
        want = want * base + (changed if saved and node == saved else node)

    def name(node):
        return f"n{node}" if node else "null"

    ident = "write" + key(case).replace(" ", "_")
    lines = [f"// --replay {key(case)}", f"// Expected: {want}", f"fun {ident}(changed: Int): Int {{"]
    for node in range(1, n + 1):
        lines.append(f"    var n{node} = Cell(); n{node}.mark = {node};")
    for i, target in enumerate(before[2:], 2):
        if target:
            lines.append(f"    n{i // 2}.{FIELDS[i % 2]} = {name(target)};")
    for i in range(2):
        lines.append(f"    var root{i} = {name(before[i])};")
    lines.append(f"    Int prior = {observation(before, base, straight)};")
    nodes, _ = paths(before)
    if fresh:
        lines.append(f"    var n{n + 1} = Cell(); n{n + 1}.mark = {n + 1};")
    if saved:
        lines.append(f"    var saved = {name(saved) if saved > n else nodes[saved]};")
    for slot, _ in edits:
        if slot >= 2:
            lines.append(f"    var writer{slot} = {nodes[slot // 2]};")
    for slot, value in edits:
        dest = f"root{slot}" if slot < 2 else f"writer{slot}.{FIELDS[slot % 2]}"
        lines.append(f"    {dest} = {name(value)};")
    if saved:
        lines.append("    saved.mark = changed;")
    lines.append(f"    return prior * {base ** len(after)} +\n        {observation(after, base, straight)};")
    lines.append("}")
    return "\n".join(lines) + "\n", f"print({ident}({changed}));\n", str(want)


def batch(frog, folder, env, selected, straight, meter=None):
    tag = "projected" if straight else "nullable"
    head = CELL if straight else CELL + READER
    parts, calls, answers = [], [], []
    singles = folder / tag
    singles.mkdir()
    for case in selected:
        body, call, answer = program(case, straight)
        parts.append(body)
        calls.append(call)
        answers.append(answer)
        (singles / (key(case).replace(" ", "-") + ".flet")).write_text(head + body + call)
    source = folder / (tag + ".flet")
    source.write_text(head + "".join(parts + calls))
    source.with_suffix(".cases").write_text("".join(f"--replay {key(case)}\n" for case in selected))
    want = "".join(row + "\n" for row in answers).encode()
    (folder / (tag + ".expected")).write_bytes(want)
    modes = ("reference", "auto", "static") if straight else ("reference", "auto")
    chunks = 6 if straight else 128
    for mode in modes:
        label = tag + "-" + mode
        exe = folder / (label + (".exe" if os.name == "nt" else ""))
        build = subprocess.run([frog, "build", "--native", "--release", "--clang", "--keep-ir",
                                "--chunks", str(chunks), "--gc", mode, source, "-o", exe],
                               cwd=folder, env=env, capture_output=True, timeout=300)
        (folder / (label + ".log")).write_bytes(build.stdout + build.stderr)
        if build.returncode:
            raise AssertionError((label, source, build.returncode, build.stderr[-1200:]))
        run = subprocess.run([exe], cwd=folder, env=env, capture_output=True, timeout=30)
        if (run.returncode, run.stdout, run.stderr) != (0, want, b""):
            (folder / (label + ".actual")).write_bytes(run.stdout)
            rows = run.stdout.splitlines(keepends=True)
            for i, row in enumerate(want.splitlines(keepends=True)):
                if rows[i:i + 1] != [row]:
                    cmd = ["python3", "-B", str(Path(__file__).resolve()), str(frog),
                           str(folder.parent), "--replay", *key(selected[i]).split()]
                    print("Replay:", shlex.join(cmd), file=sys.stderr)
                    raise AssertionError((label, i + 1, row, rows[i:i + 1], run.returncode, run.stderr[:500]))
            raise AssertionError((label, run.returncode, rows[len(selected):], run.stderr[:500]))
        if straight:
            response, = folder.glob(".frog/cache/selfhost-rt/work_projected-*/link.rsp")
            units = linked_units(response) if len(selected) > chunks else [response.with_name("module.ll")]
            guards = 0 if mode == "reference" else len(selected)
            verify_guards(units, guards)
            if meter:
                if len(units) <= 2:
                    raise AssertionError(("expected more than two units", units))
                meter.inspect(label, units, want, env, control=int(mode == "reference"), visits=guards)
        print(f"ok   {label}: programs={len(selected)}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("frog", type=Path)
    parser.add_argument("scratch", type=Path)
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--probe", action="store_true")
    group.add_argument("--replay", nargs="+", metavar="ARG", help="DIGITS SLOT VALUE [SLOT VALUE ...]")
    args = parser.parse_args()
    if args.replay:
        digits, *updates = args.replay
        if (len(digits) not in range(2, 2 * MAX_INITIAL + 3, 2) or not digits.isdecimal()
                or not updates or len(updates) % 2):
            parser.error("expected up to four nodes followed by SLOT VALUE pairs")
        before = tuple(map(int, digits))
        if max(before) >= len(before) // 2 or oracle(before)[2]:
            parser.error("invalid target or unreachable initial node")
        edits = {}
        for index, target in zip(updates[::2], updates[1::2]):
            if (not 1 <= len(index) <= 2 or len(target) != 1 or not (index + target).isdecimal()
                    or int(index) >= len(before) or int(target) > len(before) // 2
                    or int(index) in edits):
                parser.error("invalid or duplicate slot, or invalid target")
            edits[int(index)] = int(target)
        selected = [(before, tuple(edits.items()))]
    else:
        selected = list(dict.fromkeys(cases()))
        print(f"seed={SEED}", flush=True)
    args.scratch.mkdir(parents=True, exist_ok=True)
    folder = Path(tempfile.mkdtemp(dir=args.scratch, prefix="programs.")).resolve()
    print(folder, flush=True)
    env = dict(os.environ, HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT),
               FROG_CHECK_KINDS="0", FROG_FLETOBJ="0", FROG_JOBS="4", NO_COLOR="1")
    for name in list(env):
        if name.startswith(("FROGLET_", "GRAPH_")) or name in ("FROG_NO_CACHE", "FROG_RUNTIME_GC_THRESHOLD"):
            del env[name]
    frog = args.frog.resolve()
    batch(frog, folder, env, selected, False)
    closed = list(filter(projected, selected))
    if closed:
        batch(frog, folder, env, closed, True, GraphProbe(folder) if args.probe else None)


if __name__ == "__main__":
    main()
