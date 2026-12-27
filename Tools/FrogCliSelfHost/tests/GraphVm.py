"""Compare graph results across native policies and all three FletVm interpreters.

The standalone VM executes the bytecode before LLVM graph elimination. This
checks behavior, including repeated execution in a single VM. It cannot certify
the interpreter's allocation behavior or separate its cells from guest cells.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import statistics
import struct
import subprocess
import tempfile
import time

from GraphLanguages import ROOT, project
from GraphPrograms import CELL, READER, cases, program, projected
from GraphWarnings import KEEP, DROP, CAPTURE


def fixtures(root, count):
    examples = ROOT / "Docs/benchmarks/graphs"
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


def check(frog, vm, root, env, count, repeats=2):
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
            run(frog, "build", "--native", "--release", "--clang", "--gc", mode, source, "-o", exe)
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
            timed = subprocess.run([vm], env=dict(settings, FLETVM_REPEAT=str(repeats)), cwd=guest,
                                   capture_output=True, timeout=300, check=True)
            times = re.findall(rb"^#fletvm-time ([^\r\n]+)\r?\n", timed.stdout, flags=re.M)
            outputs = re.split(rb"^#fletvm-time [^\r\n]+\r?\n", timed.stdout, flags=re.M)
            assert outputs == [expected] * repeats + [b""] and not timed.stderr, (source, typed, timed)
            ms = list(map(float, times))
            assert len(ms) == repeats and all(0 <= v < float("inf") for v in ms)
            row["typed"][typed] = dict(process_ns=wall, first_ms=ms[0], warm_ms=ms[1:],
                                        warm_median_ms=statistics.median(ms[1:]))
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
    parser.add_argument("--metrics", type=Path)
    args = parser.parse_args()
    if args.repeat < 2:
        parser.error("at least two executions required")
    frog = args.frog.resolve()
    with tempfile.TemporaryDirectory(dir=args.scratch, prefix="graph-vm.") as folder:
        root = Path(folder).resolve()
        env = {k: v for k, v in os.environ.items() if not k.startswith(("FLETVM_", "FROGLET_", "FROG_", "GRAPH_"))}
        env.update(HOME=str(root), USERPROFILE=str(root), FROG_REPO_ROOT=str(ROOT), NO_COLOR="1",
                   FLETVM_TIER="off", FLETVM_JIT="off", FROG_JOBS="4", FROG_FLETOBJ="0")
        test = ROOT / "Tools/FletVm/tests/StandaloneMemory.sh"
        subprocess.run(["bash", test, frog, root], check=True, env=env, cwd=root, timeout=300)
        work, = root.glob("standalone-memory.*")
        vm = work / ("vm.exe" if os.name == "nt" else "vm")
        cases = check(frog, vm, root, env, args.count, args.repeat)
        if args.metrics:
            result = dict(frog_sha256=hashlib.sha256(frog.read_bytes()).hexdigest(),
                          vm_bytes=vm.stat().st_size, vm_sha256=hashlib.sha256(vm.read_bytes()).hexdigest(),
                          files=args.count, repeat=args.repeat, cases=cases)
            args.metrics.write_text(json.dumps(result, indent=2) + "\n")


if __name__ == "__main__":
    main()
