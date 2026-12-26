#!/usr/bin/env bash
# Descriptions reach both api.json and a live editor, without executing examples.
set -euo pipefail
tests=$(cd "$(dirname "$0")" && pwd)
python3 -B - "$1" "$tests" "${2:-${TMPDIR:-/tmp}}" <<'PY'
import json, pathlib, subprocess, sys, tempfile
frog, tests, parent = map(lambda x: pathlib.Path(x).resolve(), sys.argv[1:])
sys.path.insert(0,str(tests))
from lsp_client import Program
work = pathlib.Path(tempfile.mkdtemp(dir=parent, prefix="doc-tags."))
source = '''/// Computes a subtotal.
/// @param count Number of items.
/// @param cents Price per item.
///   Use 150 for a price of 1.50.
/// @returns Total in cents.
///   Returns zero when count is zero.
///
/// @example
/// ```text
/// @param cents Literal example
/// @returns A literal line
/// ```
export fun subtotal(cents: Int, count: Int): Int { return cents * count; }

/// @param oldName Keep an unmatched tag visible.
/// @param a First
/// @param a Keep duplicates visible.
/// @unknown Preserve this.
export fun other(a: Int): Int { return a; }
'''
(work / "project.pad").write_text('project demo.prices {\n version = "1.0.0"\n include std\n}\n')
(work / "prices.flet").write_bytes(source.replace("\n", "\r\n").encode())
api = json.loads(subprocess.check_output([frog, "doc", work, "--json"],cwd=work))
item, other = api["items"]
assert item["summary"] == "Computes a subtotal.", item
assert item["params"] == [{"name":"cents","type":"Int","doc":"Price per item.\nUse 150 for a price of 1.50."},
                           {"name":"count","type":"Int","doc":"Number of items."}], item
assert item["returns"]["doc"] == "Total in cents.\nReturns zero when count is zero."
assert "**Example**" in item["doc"] and "@param cents Literal example\n@returns A literal line" in item["doc"]
assert other["params"][0]["doc"] == "First" and all(t in other["summary"] for t in ["@param oldName", "@param a", "@unknown"])
file = "main.flet"
text = source.replace("export fun","fun") + "print(subtotal(14, 3));\n"
program = Program(str(frog),str(work),"tags",{file:text})
try:
    program.open(file)
    hover = program.hover(file,"subtotal(14",delta=1)
    assert "`cents`: Price per item." in hover and "Use 150" in hover and "**Returns**" in hover, hover
    result = program.ask("signatureHelp",file,"subtotal(14",delta=10)
    parameters = result["signatures"][0]["parameters"]
    first = parameters[0]["documentation"]["value"]
    assert "Use 150" in first and "Price per item" in first and "Number of items" not in first, result
    assert parameters[1]["documentation"]["value"] == "Number of items.", result
finally:
    program.client.stop()
print("ok   multiline doc tags, literal fences, unknown names, hover and signature help")
PY
