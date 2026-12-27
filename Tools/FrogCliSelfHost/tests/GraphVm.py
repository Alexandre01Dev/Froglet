"""Compare graph results across native policies and all three FletVm interpreters.

The standalone VM executes the bytecode before LLVM graph elimination. This
checks behavior, including repeated execution in a single VM. It cannot certify
the interpreter's allocation behavior or separate its cells from guest cells.
"""
import argparse
from contextlib import contextmanager
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import statistics
import struct
import subprocess
import sys
import tempfile
import time

from GraphLanguages import ROOT, project
from GraphPrograms import CELL, READER, cases, program, projected
from GraphWarnings import KEEP, DROP, CAPTURE


def fixtures(root, count):
    examples = ROOT / "Docs/benchmarks/graphs"
    # The implicit constructor must write to the actual Error subclass
    # even when class zero is unrelated. Exercise the serialized operands.
    error = root / "implicitError.flet"
    error.write_text("""\
class Unit { var name: String = "seed"; }
class Broken extends Error { var index: Int = 0; var part: String = "wheel"; }
fun work(n: Int) {
    try { throw Broken(n, "part " + str(n)); }
    catch (e: Broken) { print(e.index, e.part, e.message, Unit().name); }
}
work(3);
work(4);
""", encoding="utf-8")
    yield error, b"3 part 3 part 3 seed\n4 part 4 part 4 seed\n", False
    source = root / "slices.flet"
    source.write_text("""\
record Pair { x: Int, y: Int }
fun probe(xs: List<Int>, lo: Any, hi: Any, by: Any) {
    try { print(xs[lo:hi:by]); }
    catch (e: Error) { print(e.code); }
}
fun lengthOfPart(xs: List<Int>, lo: Any, hi: Any): Int {
    List<Int> part = xs[lo:hi];
    return part.length;
}
fun view(xs: List<Int>, lo: Any, hi: Any) {
    try { print(lengthOfPart(xs, lo, hi)); }
    catch (e: Error) { print(e.code); }
}
fun oneType(xs: List<Int>, lo: Any): Int {
    List<Int> part = xs[lo:];
    return part.length;
}
fun chosen(xs: List<Int>, reverse: Bool): Int {
    List<Int> part = xs[0:3:if (reverse) -1 else 1];
    return part.length;
}
fun conditional(xs: List<Int>, condition: Bool, value: Any): Int {
    Any start = if (condition) value else 1;
    List<Int> part = xs[start:3];
    return part.length;
}
fun change(xs: List<Int>) {
    List<Int> alias = xs;
    List<Int> part = xs[1:3];
    alias[1] = 27;
    print(part[0], xs[1]);
}
var xs = [1, 2, 3];
var hi = 9223372036854775807;
var lo = -hi - 1;
print(xs[::hi]);
print(xs[::-hi]);
print(xs[::lo]);
probe(xs, lo, hi, 1);
probe(xs, hi, lo, -1);
probe(xs, hi, lo, 1);
probe(xs, 1.5, 3, 0);
probe(xs, 0, "2", 1);
probe(xs, 0, 3, false);
probe(xs, 0, 3, 0);
view(xs, hi, 3);
view(xs, lo, hi);
view(xs, 1.5, 3);
view(xs, 0, "2");
view(xs, true, 3);
var pairs = [Pair(x: 1, y: 4), Pair(x: 8, y: 9)];
var copy = pairs[::-1];
print(copy[0].x, copy[1].y);
try { print(oneType(xs, false)); }
catch (e: Error) { print(e.code); }
print(chosen(xs, true), chosen(xs, false));
print(conditional(xs, false, "bad"), conditional(xs, true, -1));
try { print(conditional(xs, true, "bad")); }
catch (e: Error) { print(e.code); }
change(xs);
""")
    yield source, (b"[1]\n[3]\n[3]\n[1, 2, 3]\n[3, 2, 1]\n[]\n" +
                   b"FLET2501\n" * 3 + b"FLET2506\n0\n3\n" + b"FLET2501\n" * 3 +
                   b"8 4\nFLET2501\n0 3\n2 1\nFLET2501\n2 27\n"), False
    for name, text in (("saved", KEEP), ("private", DROP), ("capture", CAPTURE)):
        file = root / (name + ".flet")
        file.write_text(text)
        yield file, b"7 4\n", name == "private"
    # Read a live argument through the other end of the cycle.
    source = root / "pairs.flet"
    source.write_text((examples / "local.flet").read_text().replace("run(1000000)", "run(4096)"))
    seed, total = 17, 0
    for _ in range(4096):
        seed = (seed * 48271) % 2147483647
        total += seed
    yield source, f"{total}\n".encode(), False
    source = root / "rotate.flet"
    source.write_text((examples / "rotate.flet").read_text())

    def rotate(n):
        a, b, c = 10, 20, 30
        for i in range(n):
            a, b, c = i, c, a
        return a * 10000 + b * 100 + c

    yield source, (" ".join(str(rotate(n)) for n in (0, 1, 2, 100000)) + "\n").encode(), True
    for straight in (False, True):
        selected = [c for c in dict.fromkeys(cases()) if not straight or projected(c)]
        bodies, calls, answers = zip(*(program(c, straight) for c in selected))
        source = root / ("direct.flet" if straight else "nullable.flet")
        source.write_text(CELL + ("" if straight else READER) + "".join(bodies + calls))
        yield source, ("\n".join(answers) + "\n").encode(), straight
    dialects = root / "dialects"
    dialects.mkdir()
    leaves = project(dialects, count)
    pad = dialects / "project.pad"
    pad.write_text(pad.read_text().replace("include std", "include std\n    gc-warning = off\n    gc-preallocate = on"))
    yield dialects / "main.flet", f"42 83 {19 * leaves}\n".encode(), True


def bytecode_sizes(data):
    """Account for every byte, including the header, tags and LEB128 lengths."""
    magic, major, minor, flags = struct.unpack_from("<4sHHI", data)
    if magic != b"FLBC" or major != 1 or flags > 3:
        raise ValueError("unsupported bytecode header")
    sizes = {}
    offset = 12
    framing = offset
    while offset < len(data):
        start = offset
        tag = data[offset]
        offset += 1
        size = 0
        for shift in range(0, 35, 7):
            if offset >= len(data):
                raise ValueError("truncated section length")
            byte = data[offset]
            offset += 1
            size += (byte & 127) << shift
            if byte < 128:
                break
        else:
            raise ValueError("oversized section length")
        if tag in sizes or offset + size > len(data):
            raise ValueError("duplicate or truncated section")
        framing += offset - start
        sizes[tag] = size
        offset += size
    if 5 not in sizes or framing + sum(sizes.values()) != len(data):
        raise ValueError("incomplete section accounting")
    return dict(format=f"{major}.{minor}", flags=flags, framing=framing, sections=sizes,
                bytes=len(data), sha256=hashlib.sha256(data).hexdigest())


@contextmanager
def workspace(scratch, fixed):
    # Both the VM and FLBC include source paths. Keep them reproducible for
    # comparisons using the same scratch folder. Never reuse an existing tree.
    if not fixed:
        with tempfile.TemporaryDirectory(dir=scratch, prefix="graph-vm.") as folder:
            yield Path(folder).resolve()
        return
    root = scratch.resolve() / "graph-vm.fixed"
    root.mkdir(mode=0o700)
    try:
        yield root
    finally:
        shutil.rmtree(root)


def check(frog, vm, root, env, count, repeats=2, counter=None):
    report = {}
    for source, expected, strict in fixtures(root, count):
        def run(*cmd, settings=env):
            p = subprocess.run(cmd, cwd=source.parent, env=settings, capture_output=True, timeout=300)
            if p.returncode:
                raise AssertionError((source, cmd, p.returncode, p.stdout[-500:], p.stderr[-1300:]))
            return p

        modes = ["reference", "auto"] + (["static"] if strict else [])
        row = dict(native={}, typed={})
        for mode in modes:
            exe = root / ("app.exe" if os.name == "nt" else "app")
            inspect = source.name == "slices.flet"
            options = ["--keep-ir", "--chunks", "128"] if inspect else []
            run(frog, "build", "--native", "--release", "--clang", "--gc", mode, *options, source, "-o", exe)
            if inspect:
                ir_file, = root.glob(".frog/cache/selfhost-rt/work_slices-*/module.ll")
                ir = ir_file.read_text()
                # Declarations alone do not prove that the optimized code ran.
                bodies = re.findall(r"^define [^\n]+\{.*?^}", ir, flags=re.M | re.S)
                guarded = [body for body in bodies if "call void @fletllvm_slice_view(" in body
                           and "call void @fletllvm_fail_slice_bound(" in body]
                assert len(guarded) >= 3, (mode, [body.splitlines()[0] for body in guarded])
            row["native"][mode] = exe.stat().st_size
            p = run(exe)
            assert (p.stdout, p.stderr) == (expected, b""), (source, mode, p)
        bc = root / (source.stem + ".fletbc")
        run(frog, "build", "--bytecode", source, "-o", bc)
        row["bytecode"] = bytecode_sizes(bc.read_bytes())
        # Run the identical file from a different directory without a grammar
        # or project manifest. Leave native execution and the compiler alone.
        guest = root / "guest"
        guest.mkdir(exist_ok=True)
        portable = guest / bc.name
        bc.rename(portable)
        for typed in ("0", "1", "2"):
            settings = dict(env, FLETVM_TYPED=typed, FLETVM_FILE=str(portable))
            start = time.perf_counter_ns()
            p = subprocess.run([vm], env=settings, cwd=guest, capture_output=True, timeout=300, check=True)
            wall = time.perf_counter_ns() - start
            assert (p.stdout, p.stderr) == (expected, b""), (source, typed, p)
            timed = subprocess.run([counter, vm] if counter else [vm],
                                   env=dict(settings, FLETVM_REPEAT=str(repeats)), cwd=guest,
                                   capture_output=True, timeout=300, check=True)
            times = re.findall(rb"^#fletvm-time ([^\r\n]+)\r?\n", timed.stdout, flags=re.M)
            outputs = re.split(rb"^#fletvm-time [^\r\n]+\r?\n", timed.stdout, flags=re.M)
            assert outputs == [expected] * repeats + [b""], (source, typed, timed)
            ms = list(map(float, times))
            assert len(ms) == repeats and all(0 <= v < float("inf") for v in ms)
            row["typed"][typed] = dict(process_ns=wall, first_ms=ms[0], warm_ms=ms[1:],
                                        warm_median_ms=statistics.median(ms[1:]))
            if counter:
                counters = re.fullmatch(rb"vm-counts (\d+) (\d+) (\d+) (\d+)\n", timed.stderr)
                assert counters, (source, typed, timed.stderr)
                keys = ("instructions", "cycles", "cpu_ns", "peak_bytes")
                row["typed"][typed]["repeated_process"] = dict(zip(keys, map(int, counters.groups())))
            else:
                assert not timed.stderr, (source, typed, timed.stderr)
        assert bytecode_sizes(portable.read_bytes()) == row["bytecode"]
        report[source.name] = row
        print(f"ok   {source.name}: {len(expected.splitlines())} outputs, native {','.join(modes)}, "
              f"{row['bytecode']['bytes']} bytes of bytecode, FletVm 0/1/2 once and {repeats} times", flush=True)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frog", type=Path)
    parser.add_argument("scratch", type=Path)
    parser.add_argument("count", type=int, nargs="?", default=7)
    parser.add_argument("--repeat", type=int, default=2)
    parser.add_argument("--metrics", type=Path, help="write JSON; use the same scratch path across versions")
    args = parser.parse_args()
    if args.repeat < 2:
        parser.error("at least two executions required")
    frog = args.frog.resolve()
    with workspace(args.scratch, args.metrics is not None) as root:
        env = {k: v for k, v in os.environ.items() if not k.startswith(("FLETVM_", "FROGLET_", "FROG_", "GRAPH_"))}
        env.update(HOME=str(root), USERPROFILE=str(root), FROG_REPO_ROOT=str(ROOT), NO_COLOR="1",
                   FLETVM_TIER="off", FLETVM_JIT="off", FROG_JOBS="4", FROG_FLETOBJ="0")
        test = ROOT / "Tools/FletVm/tests/StandaloneMemory.sh"
        options = ["--fixed-work"] if args.metrics else []
        subprocess.run(["bash", test, frog, root, *options], check=True, env=env, cwd=root, timeout=300)
        work, = root.glob("standalone-memory.*")
        vm = work / ("vm.exe" if os.name == "nt" else "vm")
        counter = None
        if args.metrics and sys.platform == "darwin":
            counter = root / "vm-counts"
            subprocess.run([env.get("CLANG", "clang"), "-std=c11", "-O2",
                            Path(__file__).with_name("GraphVmCounts.c").resolve(), "-o", counter],
                           check=True, cwd=root, env=env, timeout=60)
        cases = check(frog, vm, root, env, args.count, args.repeat, counter)
        if args.metrics:
            result = dict(frog_sha256=hashlib.sha256(frog.read_bytes()).hexdigest(),
                          vm_bytes=vm.stat().st_size, vm_sha256=hashlib.sha256(vm.read_bytes()).hexdigest(),
                          files=args.count, repeat=args.repeat, cases=cases)
            args.metrics.write_text(json.dumps(result, indent=2) + "\n")


if __name__ == "__main__":
    main()
