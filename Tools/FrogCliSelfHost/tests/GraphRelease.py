"""Observe two cell lifetimes in the real nested release fixture.

The fixture supplies the initial roots and two known references. A private
copy of the headers reports each child drop and cell return, even with a
pool. Stop before returning a parent that the release loop still needs.
The control removes the adapter's protection in the test copy only.
"""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from GraphTrace import Violation, replay


HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
RUNTIME = ROOT / "Tools/FletLlvm/runtime"
NATIVE = ROOT / "Froglet/Native"
OBSERVER = r'''
#include <stdio.h>
#include <stdlib.h>
#include <stdint.h>
static uintptr_t watched, held;
static unsigned seq, pins, taken, returned;
static void event(const char *text) {
    printf("%u %s\n", ++seq, text);
}
static void watch(void *parent, void *child) {
    watched = (uintptr_t)parent;
    held = (uintptr_t)child;
    if (!watched || !held || watched == held) abort();
    event("main open");
    event("main alloc parent:1");
    event("main alloc child:1");
    event("main root slot - parent:1");
    event("main root local - child:1");
    event("main edge parent:1 first - child:1");
    event("main edge parent:1 second - child:1");
    event("main checkpoint");
}
static void begin_drop(void *p) {
    if ((uintptr_t)p != watched) return;
    event("main root slot parent:1 -");
    event("main pin release parent:1");
    ++pins;
}
static void drop_child(void *p) {
    if (!pins || (uintptr_t)p != held) return;
    event(taken++ ? "main edge parent:1 second child:1 -" :
                    "main edge parent:1 first child:1 -");
}
static void end_drop(void *p) {
    if ((uintptr_t)p != watched) return;
    event("main unpin release parent:1");
    if (pins != 1 || taken != 2) abort();
    --pins;
}
static void returned_cell(void *p) {
    if (!watched) return;
    if ((uintptr_t)p == watched) {
        event("main free parent:1");
        if (pins) { fflush(stdout); _Exit(87); }
        ++returned;
    } else if ((uintptr_t)p == held) {
        event("main free child:1");
        ++returned;
    }
}
'''


def once(text, key, value):
    if text.count(key) != 1:
        raise ValueError(f"review lifetime instrumentation: {key}")
    return text.replace(key, value)


def instrument(folder, native):
    header = (native / "froglet-rt.h").read_text()
    text = (native / "froglet-rt-text.h").read_text()
    headers = "\n".join(p.read_text() for p in native.glob("froglet-rt*.h"))
    assert headers.count("froglet_field_count_of(record)") == 1
    for kind in ("list", "map"):
        call = f"froglet_release_{kind}(froglet_as_{kind}(value))"
        assert headers.count(call) == 2, call
    header = once(header, "#define FROGLET_ON_DIED(CELL) ((void)0)",
                  "#define FROGLET_ON_DIED(CELL) returned_cell(CELL)")
    child = "FROGLET_FREES void froglet_release_child(FrogletValue child) {"
    header = once(header, child, child + "\n    if (froglet_is_reference(child)) drop_child(child.payload.reference);")
    for var, start, end in (
        ("list", "FROGLET_FREES void froglet_release_list(FrogletList *list) {", "if (list->collector & FROGLET_BUFFERED) {"),
        ("record", "int32_t field_count = froglet_field_count_of(record);", "if (record->header.collector & FROGLET_BUFFERED) {"),
        ("map", "FROGLET_FREES void froglet_release_map(FrogletMap *map) {", "if (map->collector & FROGLET_BUFFERED) {"),
    ):
        part = text if var == "map" else header
        part = once(part, start, start + f"\n    begin_drop({var});")
        part = once(part, end, f"end_drop({var});\n    " + end)
        if var == "map":
            text = part
        else:
            header = part
    (folder / "froglet-rt.h").write_text(header)
    (folder / "froglet-rt-text.h").write_text(text)
    source = (HERE / "GraphRelease.c").read_text()
    check = "CHECK(froglet_as_closure(child)->references == 3);"
    source = once(source, check, check + "\n    watch(waiting, child.payload.reference);")
    source = once(source, "    froglet_release(&child);",
                  '    event("main root local child:1 -");\n    froglet_release(&child);')
    source = once(source, "    return 0;", '''    CHECK(!pins && taken == 2 && returned == 2);
    event("main checkpoint");
    event("main close");
    event("- end 1 2");
    return 0;''')
    (folder / "trace.c").write_text(OBSERVER + source)


def test(folder, runtime, native, mode, workers, sanitize, control, reports):
    flags = ["-std=c11", "-O1" if sanitize else "-O0", "-DFROGLET_STANDALONE=1"]
    if mode != "base":
        flags.append("-DFLETLLVM_" + mode + "=1")
    if workers:
        flags.append("-DFROGLET_RT_WORKERS=1")
    if sanitize:
        flags.extend(["-fsanitize=address,undefined", "-fno-sanitize-recover=all", "-DFROGLET_NO_SMALL_BLOCKS=1"])
    if control:
        header = runtime / "fletllvm-release.h"
        override = folder / "control"
        shutil.copytree(runtime, override)
        mutant = once(header.read_text(), "*state = FROGLET_BUFFERED | FROGLET_PURPLE;", "(void)state;")
        (override / header.name).write_text(mutant)
        runtime = override
    exe = folder / "fixture"
    env = {k: v for k, v in os.environ.items() if not k.startswith("FROG")}
    subprocess.run(["clang", *flags, "-I", folder, "-I", runtime, "-I", native, folder / "trace.c",
                    "-o", exe, "-lpthread", "-lm", "-ldl"], check=True, cwd=folder, env=env)
    good = bad = 0
    for kind in ("list", "map", "record", "tail"):
        for pool in ("0", "256"):
            for now in ("0", "1"):
                p = subprocess.run([exe, kind, now], capture_output=True, text=True, timeout=15, cwd=folder,
                                   env=dict(env, FROGLET_POOL_CAPACITY=pool))
                name = f"{mode}-{int(workers)}-{int(control)}-{kind}-{pool}-{now}"
                dot = None
                if reports:
                    reports.mkdir(exist_ok=True, parents=True)
                    (reports / (name + ".trace")).write_text(p.stdout)
                    dot = reports / (name + ".dot")
                if p.stderr or p.returncode != (87 if control and now == "1" else 0):
                    raise AssertionError((name, p.returncode, p.stdout, p.stderr[:800]))
                try:
                    result = replay(p.stdout.splitlines(), dot)
                except Violation as err:
                    if p.returncode != 87 or "storage still in use: release -> parent:1" not in str(err):
                        raise
                    bad += 1
                else:
                    assert not p.returncode and result == (1, 2)
                    good += 1
    assert (good, bad) == ((8, 8) if control else (16, 0))
    print(f"ok   {mode} workers={workers}: {good} clean releases, {bad} early returns caught")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--runtime", type=Path, default=RUNTIME)
    parser.add_argument("--native", type=Path, default=NATIVE)
    parser.add_argument("--mode", choices=("base", "NONEMPTY", "CAPTURES"), default="base")
    parser.add_argument("--workers", action="store_true")
    parser.add_argument("--sanitize", action="store_true")
    parser.add_argument("--control", action="store_true")
    parser.add_argument("--reports", type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as tmp:
        assert __debug__
        instrument(Path(tmp), args.native)
        test(Path(tmp), args.runtime.resolve(), args.native.resolve(), args.mode, args.workers, args.sanitize,
             args.control, args.reports)
