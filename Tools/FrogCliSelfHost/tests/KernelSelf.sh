#!/usr/bin/env bash
# bash KernelSelf.sh <native frog> <work folder>
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
example="$here/../../../Examples/modular/kernel-self"
PYTHONPATH="$here" python3 -B - "$1" "$2" "$example" <<'PY'
from pathlib import Path
import subprocess
import sys
from lsp_client import Program

frog, work, example = sys.argv[1:]
files = {p.name: p.read_text() for p in Path(example).iterdir() if p.suffix in {".calc", ".pad", ".json", ".fgram"}}
project = Program(frog, work, "self", files)
grammar, kernel, source = "calc.fgram", "extend.calc", "totals.calc"

def lower(output, refused=False):
    p = subprocess.run([frog, "lower", project.path(source)], text=True, capture_output=True, timeout=15)
    if refused:
        assert p.returncode and output in p.stderr + p.stdout, p
    else:
        assert p.returncode == 0 and p.stdout.strip() == output, p

def binding(name):
    hits = project.places("definition", grammar, "calc.combine", delta=7)
    assert [hit[2] for hit in hits] == ([name] if name else []), hits
    hover = project.hover(source, "combine", delta=2)
    assert (f"calc.{name}(" in hover if name else not hover), hover

try:
    project.write(grammar, files[grammar].replace('kernelApi = "1"', 'kernelApi = "2"'))
    lower("unsupported kernel API '2' for 'calc'", True)
    project.write(grammar, files[grammar].replace('kernelApi = "1"', 'kernelApi = "1" kernelApi = "1"'))
    lower("only one kernel API version", True)
    project.write(grammar, files[grammar].replace('kernel = "extend.calc"', ''))
    lower("kernelApi requires a kernel", True)
    project.write(grammar, files[grammar])
    lower("print((6 * 7));")
    for name in (grammar, source):
        assert not project.client.diagnostics(project.uri(name), project.open(name), 10)
    binding("product")
    assert "interface version" in project.hover(grammar, "kernelApi", delta=3)
    # The editor's declaration and its private policy reader must see one grammar.
    # Disk compilation must still use the saved declaration.
    unsafe = files[grammar].replace(" return ", " now(); return ")
    mark = project.edit(grammar, unsafe)
    notes = project.client.diagnostics(project.uri(grammar), mark, 10)
    assert any("CallNative" in item["message"] for item in notes), notes
    lower("print((6 * 7));")
    mark = project.edit(grammar, files[grammar])
    assert not project.client.diagnostics(project.uri(grammar), mark, 10)
    binding("product")
    project.write(kernel, "choose sum")
    lower("print((6 + 7));")
    binding("sum")
    project.write(kernel, "combine 1 2")
    lower("kernel cycle: calc.fgram -> extend.calc -> calc.fgram -> Calculation", True)
    binding(None)
    project.write(kernel, "choose missing")
    lower("unknown local operation", True)
    project.write(kernel, "choose sum" + " " * 4096)
    lower("FLET5002", True)
    project.write(kernel, "choose sum")
    project.write(grammar, files[grammar].replace(" return ", " now(); return "))
    lower("CallNative", True)
    project.write(grammar, files[grammar])
    binding("sum")
    project.write("project.pad", files["project.pad"].replace("lowering-code", "declarative"))
    lower("FLET1750", True)
    binding(None)
    print("ok   self-hosted kernel: declaration, edits, cycle, name, size, native call and revocation")
finally:
    project.client.stop()
PY
