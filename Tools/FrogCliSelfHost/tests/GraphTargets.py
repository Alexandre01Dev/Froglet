"""Run native graph cases on the host and verify six target object formats."""
import argparse
import os
from pathlib import Path
import struct
import subprocess
import tempfile


ROOT = Path(__file__).resolve().parents[3]
CASES = (
    ("local", "static", b"1074203578281370", "label %unlimited"),
    ("shared", "auto", b"35314902551300", "%region.field."),
    ("temporary", "auto", b"40957", "@fl_tree_make("),
    ("rotate", "auto", b"102030 3010 11000 1010089698", "shape.test:"),
)
SYSTEMS = ("pc-windows-msvc", "unknown-linux-gnu", "apple-macosx14.0")


def object_matches(header, arch, system):
    """Check file type, bitness and CPU without host-specific inspection tools."""
    arm = arch == "aarch64"
    if len(header) < 32:
        return False
    if system == SYSTEMS[0]:
        cpu, sections = struct.unpack_from("<HH", header)
        return cpu == (0xAA64 if arm else 0x8664) and sections > 0
    if system == SYSTEMS[1]:
        return (header[:6] == b"\x7fELF\x02\x01" and
                struct.unpack_from("<HH", header, 16) == (1, 183 if arm else 62))
    return (struct.unpack_from("<II", header) == (0xFEEDFACF, 0x100000C if arm else 0x1000007)
            and struct.unpack_from("<I", header, 12)[0] == 1)


def check_targets(clang, ir, folder):
    for arch in ("aarch64", "x86_64"):
        for system in SYSTEMS:
            target = arch + "-" + system
            obj = folder / (target + ".o")
            subprocess.run([clang, "-target", target, "-O2", "-Wno-override-module",
                            "-c", ir, "-o", obj], check=True, timeout=90)
            with obj.open("rb") as stream:
                header = stream.read(64)
            if not object_matches(header, arch, system):
                raise ValueError(f"{target}: unexpected object header {header.hex()}")
            other = "x86_64" if arch == "aarch64" else "aarch64"
            if object_matches(header, other, system) or any(
                    object_matches(header, arch, alt) for alt in SYSTEMS if alt != system):
                raise ValueError(f"{target}: ambiguous object header")
            print("ok   object", target)


def check_case(frog, clang, folder, name, policy, want, marker):
    src = ROOT / "Docs" / "benchmarks" / "graphs" / (name + ".flet")
    env = dict(os.environ, HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT),
               FROG_FLETOBJ="0", FROG_CHECK_KINDS="0", FROG_CHECK_NATIVE_MODULE="1")
    for key in ("FROGLET_MEMORY_QUOTA", "FROGLET_FAIL_ALLOC_AT", "FROGLET_FAIL_ALLOC_ONE_IN"):
        env.pop(key, None)
    for mode in ("reference", policy):
        exe = folder / (name + "-" + mode + (".exe" if os.name == "nt" else ""))
        subprocess.run([frog, "build", "--release", "--native", "--clang", "--gc", mode, "--keep-ir",
                        "--chunks", "128", src, "-o", exe], env=env, check=True, timeout=180)
        ir, = folder.glob(f".frog/cache/selfhost-rt/work_{name}-*/module.ll")
        code = ir.read_text(encoding="utf-8")
        if (marker in code) != (mode == policy):
            raise ValueError(f"{name} {mode}: unexpected graph optimization")
        p = subprocess.run([exe], capture_output=True, env=env, check=True, timeout=30)
        if p.stdout.replace(b"\r\n", b"\n") != want + b"\n" or p.stderr:
            raise ValueError(f"{name} {mode}: {p.stdout!r} {p.stderr!r}")
        print("ok   host execution", name, mode)
        if mode == policy and clang:
            check_targets(clang, ir, folder)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frog", type=Path)
    parser.add_argument("--clang", default="clang")
    parser.add_argument("--host-only", action="store_true", help="Skip cross-compilation")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="graph-targets-") as work:
        for case in CASES:
            check_case(args.frog.resolve(), None if args.host_only else args.clang, Path(work), *case)
