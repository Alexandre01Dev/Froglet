"""The variants of a library's enums, whose descriptors all its threads share.

    LibVariants.py <frog> <scratch> [--sanitize] [--thread-sanitize] [--library <folder>] [--runtime <folder>]

The number of parts of each variant is known when the module's tables are read, and no construction writes it later:
with workers, two first values of a variant would write one descriptor at the same time. Checked without any timing:
the descriptors just after the load, then again after workers have built every kind of value. A construction with a wrong
number of parts is refused. With --thread-sanitize, ThreadSanitizer watches the same workers.
--library: one already built, in place of <frog>'s. --runtime: its sources, in place of the library's own.
"""
import argparse
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
KINDS = ["cells the code fills", "cells the runtime makes", "Results", "values read by std.fory"]


def check_units(frog, folder, env, run):
    """Resolve cross-unit IDs from the actual link, then corrupt one operand at a time."""
    project = folder / "units"
    project.mkdir()
    main = project / "main.flet"
    main.write_text((HERE / "arity.flet").read_text() + "\nprint(step(6), wide(6), results(6));\n")
    exe = project / "app"
    settings = dict(env, HOME=str(project), USERPROFILE=str(project), FROG_FLETOBJ="0", FROG_JOBS="2")
    subprocess.run([frog.resolve(), "build", "--native", "--release", "--clang", "--keep-ir", "--chunks",
                    "1", main, "-o", exe], cwd=project, env=settings, check=True, capture_output=True, timeout=300)
    if run(exe) != "27 12 7\n":
        raise AssertionError("incorrect variant payload in the multi-unit program")
    response, = project.glob(".frog/cache/selfhost-rt/work_*/link.rsp")
    units = [p.with_suffix(".ll") for row in response.read_text().splitlines()
             if (p := Path(row.strip('"'))).name.startswith("unit_")]
    command = [sys.executable, "-I", HERE / "Tables.py"]
    report = run(*command, *units)
    if len(units) < 3 or not re.search(r"\b[1-9]\d* constructions by a unit", report):
        raise AssertionError(f"no cross-unit constructions verified: {report[-500:]}")
    call = re.compile(r"@fletllvm_(?:new_variant|make_enum)\(ptr %mod, i32 (%t\d+), i32 (\d+), "
                      r"(?:ptr [^,]+, )?i32 (\d+)")
    for path in units:
        text = path.read_text()
        match = call.search(text)
        if match:
            break
    else:
        raise AssertionError("no variant builder using an indirect enum ID")
    altered = folder / "mutant.ll"

    def reject(unit, changed, expected):
        altered.write_text(changed)
        p = subprocess.run([*command, *(altered if u == unit else u for u in units)], cwd=folder, env=env,
                           capture_output=True, text=True, timeout=30)
        if p.returncode != 1 or expected not in p.stderr + p.stdout:
            raise AssertionError(f"missed mutation {expected}: {p.stderr[-500:]} {p.stdout[-500:]}")

    for field, value, expected in ((1, "%unknown", "unknown enum construction"),
                                   (1, "%t99999999", "unresolved enum operand"),
                                   (1, "99999999", "unknown enum or variant"),
                                   (2, "99999999", "unknown enum or variant"),
                                   (3, "99999999", "DISAGREES")):
        reject(path, text[:match.start(field)] + value + text[match.end(field):], expected)
    start = text.rindex("\ndefine ", 0, match.start())
    load = re.compile(rf"  {match[1]} = load i32, ptr (%t\d+), !invariant.load !2").search(text, start, match.start())
    slot = re.compile(rf"  {load[1]} = getelementptr inbounds i32, ptr (@flet_refs_[\w.$-]+), i64 (\d+)").search(
        text, start, load.start())
    reject(path, text[:slot.start(2)] + "99999999" + text[slot.end(2):], "unknown slot")
    reject(path, text[:load.start()] + text[load.end():], "unresolved enum operand")
    reject(path, text[:load.start()] + load[0] + "\n" + text[load.start():], "duplicate temporary")
    init, = [u for u in units if u.name == "unit_init.ll"]
    definition = init.read_text()
    row, = [s for s in definition.splitlines() if s.startswith(slot[1] + " = constant ")]
    reject(init, definition.replace(row, ""), "missing unit tables")
    reject(init, definition.replace(row, row + "\n" + row), "invalid or duplicate unit table")
    reject(path, text.replace(slot[1] + " = external constant [", slot[1] + " = external constant [99"),
           "conflicting lengths")
    print(f"ok   {len(units)} linked units, eleven invalid operands and tables rejected", flush=True)


def test(given, folder):
    env = {k: v for k, v in os.environ.items() if not k.startswith(("FROG", "ASAN_", "TSAN_"))}
    env.update(HOME=str(folder), USERPROFILE=str(folder), TMPDIR=str(folder), NO_COLOR="1")
    if "FROG_REPO_ROOT" in os.environ:
        env["FROG_REPO_ROOT"] = os.environ["FROG_REPO_ROOT"]

    def run(*cmd, timeout=300, **more):
        p = subprocess.run([str(c) for c in cmd], cwd=folder, env=dict(env, **more), capture_output=True, text=True, timeout=timeout)
        if p.returncode or p.stderr:
            raise AssertionError(f"{' '.join(map(str, cmd[:4]))}: exit {p.returncode}\n{p.stdout[-500:]}{p.stderr[:2500]}")
        return p.stdout

    lib = given.library
    if lib is None:
        lib = folder / "lib"
        subprocess.run([given.frog.resolve(), "build", "--lib", "--static", "--name", "arity", HERE / "arity.flet", "-o", lib],
                       cwd=folder, env=env, check=True, capture_output=True, timeout=600)
    src = lib.resolve() / "src"
    runtime = (given.runtime or src).resolve()
    run(sys.executable, "-I", HERE / "Tables.py", src / "arity.ll")
    print("ok   the code builds each variant with the number of parts of the tables", flush=True)

    clang = env.get("CLANG", "clang")
    module = folder / "arity.o"
    run(clang, "-O1", "-Wno-override-module", "-c", src / "arity.ll", "-o", module)

    def host(name, *flags):
        exe = folder / name
        run(clang, "-std=c11", "-O1", "-g", "-D_GNU_SOURCE", "-DFROGLET_STANDALONE=1", "-Wno-unused-function", *flags, "-I", HERE,
            "-I", runtime, HERE / "probe.c", HERE / "host.c", src / "arity_lib.c", module, "-lm", "-lpthread", "-ldl", "-o", exe)
        return exe

    ways = {"workers": []}
    if given.thread_sanitize:
        ways["workers, ThreadSanitizer"] = ["-fsanitize=thread"]
    for label, flags in ways.items():
        exe = host("host", "-DFROGLET_RT_WORKERS=1", *flags)
        run(exe, "load", timeout=40)
        for kind, what in enumerate(KINDS):
            for _ in range(5 if flags else 1):
                run(exe, "race", kind, 6, timeout=40, TSAN_OPTIONS="exitcode=66:halt_on_error=1")
        print(f"ok   {label}: {', '.join(KINDS)}", flush=True)
    checks = ["-fsanitize=address,undefined", "-fno-sanitize-recover=all", "-DFROGLET_NO_SMALL_BLOCKS=1", "-DFROGLET_POOL_CAPACITY=0"]
    exe = host("alone", "-DREFUSE", *(checks if given.sanitize else []))
    run(exe, "load", timeout=40)
    run(exe, "refuse", timeout=40)
    print("ok   FLET2005 on wrong arity, enum and record metadata returned on each restart", flush=True)
    if given.library is None and given.runtime is None:
        check_units(given.frog, folder, env, run)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frog", type=Path)
    parser.add_argument("scratch", type=Path)
    parser.add_argument("--sanitize", action="store_true")
    parser.add_argument("--thread-sanitize", action="store_true")
    parser.add_argument("--library", type=Path)
    parser.add_argument("--runtime", type=Path)
    given = parser.parse_args()
    with tempfile.TemporaryDirectory(dir=given.scratch, prefix="lib-variants.") as work:
        try:
            test(given, Path(work).resolve())
        except AssertionError as failure:
            sys.exit(f"FAIL {failure}")
