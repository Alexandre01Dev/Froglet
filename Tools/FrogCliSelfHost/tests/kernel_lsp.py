"""Exercise kernel grants, edits and revocation without restarting frog lsp."""
import sys
from pathlib import Path

from lsp_client import Program


frog, work = sys.argv[1:]
example = Path(__file__).resolve().parents[3] / "Examples/modular/kernel-extension"
grammar, source, kernel, pad = "calc.fgram", "totals.calc", "extend.flet", "project.pad"
files = {name: (example / name).read_text() for name in
         (grammar, source, kernel, pad, "froglet-package.json")}
disabled = files[pad].replace("lowering-code", "declarative")
addition = files[kernel].replace("combine=product", "combine=sum")
loop = files[kernel].replace('return "combine=product";', 'while (true) {}')
clock = files[kernel].replace('return "combine=product";', 'now();')
project = Program(frog, work, "authorized", files)


def diagnostics(mark, reason="", names=None):
    for name in names or (grammar, source):
        notes = project.client.diagnostics(project.uri(name), mark, 10)
        if reason:
            assert notes and len(notes) == 1 and reason in notes[0]["message"], (name, reason, notes)
        else:
            assert notes == [], (name, notes)


def binding(target=None, source_target="same"):
    for name, needle in ((grammar, "calc.combine"), (source, "combine")):
        expected = source_target if name == source and source_target != "same" else target
        hover = project.hover(name, needle, delta=len(needle) - 2)
        hits = project.places("definition", name, needle, delta=len(needle) - 2)
        if expected:
            assert "calc.combine(" in hover and f"calc.{expected}(" in hover, (name, expected, hover)
            assert hits == [(grammar, 16 if expected == "sum" else 17, expected)], (name, expected, hits)
        else:
            assert not hover and not hits, (name, hover, hits)
    offered = project.ask("completion", grammar, "calc.combine", delta=5, context={"triggerKind": 1})
    labels = [item["label"] for item in offered["items"]]
    assert ("combine" in labels) == bool(target), (target, labels)


def disk(name, text):
    project.write(name, text)
    return project.tell(name, 2)


try:
    for name in (grammar, source):
        diagnostics(project.open(name), names=(name,))
    binding("product")
    print("ok   authorized grammar and source: hover, definition and completion")

    diagnostics(project.edit(grammar, files[grammar].replace("2.0.0", "1.0.0")), names=(grammar,))
    binding("sum", source_target="product")
    diagnostics(project.save(grammar), names=(source,))
    binding("sum")
    diagnostics(project.edit(grammar, files[grammar]), names=(grammar,))
    diagnostics(project.save(grammar), names=(source,))
    binding("product")
    print("ok   grammar version as typed, then as saved")

    project.open(kernel)
    diagnostics(project.edit(kernel, addition))
    binding("sum")
    diagnostics(project.edit(kernel, clock), "CallNative")
    binding()
    diagnostics(project.edit(kernel, loop), "FLET5001")
    binding()
    diagnostics(project.close(kernel))
    binding("product")
    print("ok   unsaved kernel, rejected native call, exhausted budget and close")

    project.open(pad)
    diagnostics(disk(pad, disabled), "FLET1750")
    binding()
    diagnostics(disk(pad, files[pad]))
    binding("product")
    diagnostics(project.edit(pad, disabled), "FLET1750")
    binding()
    diagnostics(project.close(pad))
    binding("product")
    diagnostics(disk(kernel, addition))
    binding("sum")
    diagnostics(disk(pad, disabled), "FLET1750")
    binding()
    project.write(kernel, loop)
    diagnostics(disk(pad, files[pad]), "FLET5001")
    binding()
    diagnostics(disk(kernel, files[kernel]))
    binding("product")
    Path(project.path(kernel)).unlink()
    diagnostics(project.tell(kernel, 3), "FLET1751")
    binding()
    project.write(kernel, files[kernel])
    diagnostics(project.tell(kernel, 1))
    binding("product")
    print("ok   grant revoked and restored in memory and on disk")

    # Even before a watcher notification, requests cannot reuse a previous answer.
    project.write(kernel, addition)
    binding("sum")
    project.write(pad, disabled)
    binding()
    project.write(pad, files[pad])
    binding("sum")
    print("ok   changed files with no watcher notification")

    # Same language id and sibling module, but no project mapping to this grammar.
    project.write("other.fgram", files[grammar])
    diagnostics(project.open("other.fgram"), "FLET1750", ("other.fgram",))
    assert not project.places("definition", "other.fgram", "calc.combine", delta=8)
    # A matching grant in a separate project outside the client's workspace is insufficient.
    for name, text in files.items():
        project.write("../outside/" + name, text)
    for name in (grammar, source):
        other = "../outside/" + name
        diagnostics(project.open(other), "FLET1750", (other,))
        assert not project.hover(other, "calc.combine" if name == grammar else "combine", delta=2)
    print("ok   unmapped grammar and project outside the workspace")

    def folders(added, removed):
        mark = project.client.mark()
        def entries(uris):
            return [{"uri": uri, "name": "calc"} for uri in uris]
        project.client.notify("workspace/didChangeWorkspaceFolders", {
            "event": {"added": entries(added), "removed": entries(removed)}})
        return mark

    inside = Path(project.folder).resolve().as_uri()
    outside = (Path(project.folder).parent / "outside").resolve().as_uri()
    other_files = ("../outside/" + grammar, "../outside/" + source)
    mark = folders([outside, outside + "/"], [])
    diagnostics(mark, names=other_files)
    binding("sum")
    assert "calc.product(" in project.hover(other_files[0], "calc.combine", delta=8)
    mark = folders(["untitled:other"], [inside + "/"])
    diagnostics(mark, "FLET1750")
    binding()
    assert "calc.product(" in project.hover(other_files[0], "calc.combine", delta=8)
    mark = folders([inside], [outside])
    diagnostics(mark, "FLET1750", other_files)
    diagnostics(mark)
    binding("sum")
    assert not project.hover(other_files[0], "calc.combine", delta=8)
    print("ok   adding, removing and swapping roots rechecks grants in open documents")

    before, body = files[grammar].split("operations calc {")
    operations, after = body.split("lower {")
    project.write("ops.fgram", "operations calc {" + operations)
    split = before + 'include "ops.fgram"\nlower {' + after
    diagnostics(project.edit(grammar, split), names=(grammar,))
    diagnostics(project.save(grammar), names=(source,))
    for name, needle in ((grammar, "calc.combine"), (source, "combine")):
        hits = project.places("definition", name, needle, delta=3)
        assert hits == [("ops.fgram", 2, "sum")], hits
    project.open("ops.fgram")
    project.edit("ops.fgram", "\n" + project.texts["ops.fgram"])
    hits = project.places("definition", grammar, "calc.combine", delta=8)
    assert hits == [("ops.fgram", 3, "sum")], hits
    print("ok   exact target span in an included operation library")

    project.write("extend.policy", (example / "extend.policy").read_text())
    policy = (example / "policy.fgram").read_text()
    project.write("policy.fgram", policy)
    project.write(pad, files[pad].replace("languages {", 'languages { policy = "policy.fgram",'))
    project.edit(grammar, files[grammar].replace("extend.flet", "extend.policy"))
    project.save(grammar)
    binding("product")
    project.write("extend.policy", "combine = sum\n")
    binding("sum")
    project.write("policy.fgram", policy.replace(" return ", " now(); return "))
    binding()
    project.write("policy.fgram", policy)
    binding("sum")
    project.write(pad, disabled)
    binding()
    print("ok   a kernel in another language: edits, instruction checks and revocation")
finally:
    project.client.stop()


def bill_bindings(active):
    offered = project.ask("completion", grammar, "bill.plus", delta=5, context={"triggerKind": 1})
    labels = [item["label"] for item in offered["items"]]
    for alias in ("at", "times", "plus"):
        assert labels.count(alias) == int(active), (active, labels)
    for alias, target, line in (("at", "product", 16), ("plus", "sum", 17)):
        for name, needle in ((grammar, "bill." + alias), (source, alias)):
            hover = project.hover(name, needle, delta=len(needle) - 1)
            hits = project.places("definition", name, needle, delta=len(needle) - 1)
            if active:
                assert f"bill.{alias}(" in hover and f"bill.{target}(" in hover, (name, hover)
                assert hits == [(grammar, line, target)], (name, hits)
            else:
                assert not hover and not hits, (name, hover, hits)


grammar, source = "bill.fgram", "totals.bill"
files = {name: (example.parent / "kernel-many" / name).read_text() for name in
         (grammar, source, kernel, pad, "froglet-package.json")}
project = Program(frog, work, "many", files)
try:
    for name in (grammar, source):
        diagnostics(project.open(name), names=(name,))
    bill_bindings(True)
    project.open(kernel)
    for last, reason in (("times=at", "alias cycle"), ("plus=product", "duplicate alias"),
                         ("times=other.product", "two unqualified names")):
        diagnostics(project.edit(kernel, files[kernel].replace("times=product", last)), reason)
        bill_bindings(False)
    diagnostics(project.close(kernel))
    bill_bindings(True)
    diagnostics(disk(pad, files[pad].replace("lowering-code", "declarative")), "FLET1750")
    bill_bindings(False)
    print("ok   all kernel aliases appear and disappear together in grammar and source")
finally:
    project.client.stop()
