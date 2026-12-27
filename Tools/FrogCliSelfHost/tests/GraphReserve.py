"""Verify the actual linked runtime object, cache choices and limited execution."""
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

from GraphLanguages import ROOT, project
from GraphProbe import linked_runtime, deferred


START = r"""
#include "froglet-rt.h"
#include "froglet-rt-mem.h"
#include <stdio.h>
int main(void) {
    FrogletMemoryStats s = {.size = sizeof s};
    FrogletWorld *world = froglet_world_current();
    if (!world || !froglet_world_stats(world, &s)) return 84;
    printf("%llu\n", (unsigned long long)s.collector_bytes);
    return 0;
}
"""


def check(frog, d):
    native = ROOT / "Froglet/Native"
    # Re-audit the private fields, world setup and trimming before updating this stamp.
    layouts = {
        "froglet-rt.c": "85d80b35feb6c709cddb4879b4ca593e4afeb6f1b0a85cb313217d7d584b809c",
        "froglet-rt.h": "515bc27b0dce318395ff6e1f516da766c62120e6582dbe8febaaf30272f111a8",
        "froglet-rt-mem.h": "837cb7305f9e8003aadf39ac29ab7adc77f7a964cd7a8ac4f4dbd9d53849cca6",
    }
    for name, expected in layouts.items():
        digest = hashlib.sha256((native / name).read_bytes().replace(b"\r\n", b"\n")).hexdigest()
        assert digest == expected, (name, digest)
    env = {k: v for k, v in os.environ.items() if not k.startswith(("FROGLET_", "FROG_", "GRAPH_"))}
    env.update(HOME=str(d), USERPROFILE=str(d), FROG_REPO_ROOT=str(ROOT), FROG_JOBS="4",
               FROG_FLETOBJ="0", NO_COLOR="1")
    count = project(d, 7)
    source = d / "main.flet"
    pad = d / "project.pad"
    initial = pad.read_text()
    wanted = f"42 83 {19 * count}\n".encode()
    (d / "start.c").write_text(START)
    verified = {}

    def result(exe, **options):
        run = subprocess.run([exe], capture_output=True, cwd=d, env=dict(env, **options), timeout=15)
        assert run.returncode >= 0, (options, run)
        return run.returncode, run.stdout, run.stderr

    def build(label, lazy, *extra, chunks=1, command="build", expected=wanted):
        exe = d / (label + (".exe" if os.name == "nt" else ""))
        output = ["--native", "-o", exe] if command == "build" else ["--native-out", exe]
        run = subprocess.run([frog, command, "--clang", "--release", "--verbose", "--chunks", str(chunks),
                              *output, *extra, source], cwd=d, env=env, capture_output=True, timeout=180)
        assert not run.returncode, (label, run.stdout[-800:], run.stderr[-1200:])
        assert result(exe) == (0, expected, b""), label
        pattern = "run_main-*" if command == "run" else "work_demo.graphs-*"
        rsp, = (d / ".frog/cache/selfhost-rt").glob(pattern + "/link.rsp")
        obj = linked_runtime(rsp)
        lazy = lazy and os.name != "nt"
        assert deferred(rsp) == lazy, (label, obj, run.stdout[-800:])
        if obj in verified:
            assert verified[obj] == lazy, (label, "runtime cache collision")
            return exe
        verified[obj] = lazy
        # Link the actual uninstrumented froglet-rt.o from this build.
        probe = d / ("start.exe" if os.name == "nt" else "start")
        subprocess.run([os.environ.get("CLANG", "clang"), "-std=c11", "-DFROGLET_STANDALONE=1",
                        "-DFROGLET_SHORT_CELLS=1", "-I", native, d / "start.c", obj, "-lm", "-o", probe],
                       check=True, timeout=60)
        for opts in ({}, {"FROGLET_DEVICE_PROFILE": "phone"}, {"FROGLET_DEVICE_PROFILE": "phone-low"},
                     {"FROGLET_DEVICE_PROFILE": "tablet"}, {"FROGLET_MEMORY_QUOTA": "576"},
                     {"FROGLET_FAIL_ALLOC_AT": "1"}, {"FROGLET_FAIL_ALLOC_ONE_IN": "17"}):
            need = 0 if lazy and not opts else 28672
            got = result(probe, **opts)
            assert got == (0, f"{need}\n".encode(), b""), (label, opts, got, need)
        print(f"ok   {label}: linked object reserves {0 if lazy else 28672} bytes; "
              "28672 under quotas, profiles and fault injection", flush=True)
        return exe

    ref = build("reference", False, "--gc", "reference")
    auto = build("default", True)
    forced = build("forced", False, "--gc-preallocate", "on")
    assert forced.read_bytes() != auto.read_bytes() or os.name == "nt"
    strict = build("strict", True, "--gc", "static")
    build("strict-reserved", False, "--gc", "static", "--gc-preallocate", "on")
    for cmd in ("build", "run"):
        for chunks in (1, 128):
            pad.write_text(initial.replace("include std", "include std\n    gc-preallocate = on"))
            build("project", False, chunks=chunks, command=cmd)
            build("override", True, "--gc-preallocate", "auto", chunks=chunks, command=cmd)
            pad.write_text(initial.replace("include std", "include std\n    gc-preallocate = auto"))
            build("manifest", True, chunks=chunks, command=cmd)
            build("explicit", False, "--gc-preallocate=on", chunks=chunks, command=cmd)
    pad.write_text(initial)
    text = source.read_text()
    source.write_text('include "maker.flet" as lib;\n' + text + 'var held = lib.make(8); print(held.weight);\n')
    build("retained", False, "--gc-warning", "off", expected=wanted + b"19\n")
    source.write_text(text)
    build("restored", True)
    options = [{"FROGLET_MEMORY_QUOTA": str(n)} for n in (287, 288, 575, 576, 65536)]
    options.extend({"FROGLET_FAIL_ALLOC_AT": str(n)} for n in range(1, 33))
    options.extend({"FROGLET_DEVICE_PROFILE": name} for name in ("phone", "phone-low", "tablet"))
    failures = 0
    for opts in options:
        want = result(ref, **opts)
        failures += int(want[0] != 0)
        for exe in (auto, forced, strict):
            got = result(exe, **opts)
            assert got == want, (exe, opts, got, want)
    assert 0 < failures < len(options), failures
    print(f"ok   {len(options)} limited executions per mode; {failures} expected errors; cache transitions")
    # A different runtime must not depend on private fields of this checkout.
    other = d / "other"
    for sub in ("Froglet/Native", "Tools/FletLlvm/runtime"):
        (other / sub).mkdir(parents=True)
        for path in (ROOT / sub).glob("*.[ch]"):
            shutil.copyfile(path, other / sub / path.name)
    for name in layouts:
        changed = other / "Froglet/Native" / name
        initial = changed.read_bytes()
        changed.write_bytes(initial + b"\n")
        build("unknown-" + name, False, "--runtime", other)
        changed.write_bytes(initial)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(dir=sys.argv[2], prefix="graph-reserve.") as folder:
        check(Path(sys.argv[1]).resolve(), Path(folder).resolve())
