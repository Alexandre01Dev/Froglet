"""Builds the froglet-runtime wheel: the Python runtime (Tools/FrogPython/runtime/froglet) and, under
froglet/native/, FletVm's embedding library of this machine with the libraries it loads (what
Tools/FrogJava/scripts/build-native.sh writes). Standard library only: no pip, setuptools or build needed.

    py -I build_runtime_wheel.py <output folder> <native folder> [--version 0.1.0]

The wheel is tagged for this platform (py3-none-win_amd64, py3-none-linux_x86_64, py3-none-macosx_11_0_arm64…):
it holds native code but no CPython extension, so one wheel serves every Python 3.9+.
"""

from __future__ import annotations

import argparse
import base64
import hashlib
import os
import platform
import sys
import sysconfig
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
RUNTIME = os.path.join(HERE, "..", "runtime", "froglet")
MAIN = {"win32": "fletvm_embed.dll", "darwin": "libfletvm_embed.dylib"}.get(sys.platform, "libfletvm_embed.so")


def platform_tag() -> str:
    if sys.platform == "darwin":
        machine = platform.machine().lower()
        return "macosx_11_0_arm64" if machine in ("arm64", "aarch64") else "macosx_10_15_x86_64"
    return sysconfig.get_platform().replace("-", "_").replace(".", "_")


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("output")
    parser.add_argument("native")
    parser.add_argument("--version", default="0.1.0")
    options = parser.parse_args()

    files: dict[str, bytes] = {}
    for entry in sorted(os.listdir(RUNTIME)):
        if entry.endswith(".py"):
            with open(os.path.join(RUNTIME, entry), "rb") as source:
                files[f"froglet/{entry}"] = source.read()
    files["froglet/py.typed"] = b""
    native = []
    for entry in sorted(os.listdir(options.native)):
        if entry.endswith((".dll", ".so", ".dylib")) and entry != MAIN:
            native.append(entry)
    if not os.path.isfile(os.path.join(options.native, MAIN)):
        print(f"no {MAIN} in {options.native}", file=sys.stderr)
        return 1
    native.append(MAIN)  # the libraries it imports first: the runtime loads them before it
    for entry in native:
        with open(os.path.join(options.native, entry), "rb") as library:
            files[f"froglet/native/{entry}"] = library.read()
    files["froglet/native/files.txt"] = ("\n".join(native) + "\n").encode()

    tag = f"py3-none-{platform_tag()}"
    info = f"froglet_runtime-{options.version}.dist-info"
    files[f"{info}/METADATA"] = (
        "Metadata-Version: 2.1\nName: froglet-runtime\nVersion: " + options.version + "\n"
        "Summary: Runs Froglet libraries from Python: the embedded FletVm and the froglet module.\n"
        "Requires-Python: >=3.9\n").encode()
    files[f"{info}/WHEEL"] = ("Wheel-Version: 1.0\nGenerator: build_runtime_wheel.py\nRoot-Is-Purelib: false\n"
                              f"Tag: {tag}\n").encode()
    record = []
    for path, data in sorted(files.items()):
        digest = base64.urlsafe_b64encode(hashlib.sha256(data).digest()).rstrip(b"=").decode()
        record.append(f"{path},sha256={digest},{len(data)}")
    record.append(f"{info}/RECORD,,")
    files[f"{info}/RECORD"] = ("\n".join(record) + "\n").encode()

    os.makedirs(options.output, exist_ok=True)
    wheel = os.path.join(options.output, f"froglet_runtime-{options.version}-{tag}.whl")
    with zipfile.ZipFile(wheel, "w", zipfile.ZIP_DEFLATED) as archive:
        for path in sorted(files, key=lambda name: name.endswith("/RECORD")):
            info_entry = zipfile.ZipInfo(path, date_time=(1980, 1, 1, 0, 0, 0))
            info_entry.compress_type = zipfile.ZIP_DEFLATED
            info_entry.external_attr = 0o644 << 16
            archive.writestr(info_entry, files[path])
    print(wheel)
    return 0


if __name__ == "__main__":
    sys.exit(main())
