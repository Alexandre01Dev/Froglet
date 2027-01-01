"""GraphLanguages.py <native frog> <scratch folder> [number of .flet files, e.g. 4000] [--probe].

The two dialects share no configuration beyond their project's manifest.
Only the fixture generator edits their definitions. Each build goes through
normal project resolution, native compilation, and the same cache directory.
"""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time

from GraphProbe import GraphProbe, linked_units, verify_guards
from GraphIr import verify_ir, mutations


ROOT = Path(__file__).resolve().parents[3]
EXAMPLE = ROOT / "Examples/modular/links"


def dialect(root, ext, words):
    dest = root / ext
    shutil.copytree(EXAMPLE / "pieces", dest / "pieces")
    grammar = (EXAMPLE / "links.fgram").read_text()
    grammar = grammar.replace("language links", "language " + ext)
    grammar = grammar.replace("graphs:Graph+ examples:Show+ EOF", "graphs:Graph+ EOF")
    grammar = grammar.replace("graphs, examples)", "graphs)")
    grammar = grammar.replace("Graph = core.function(", "Graph = core.export(core.function(")
    grammar = grammar.replace("changes, result)", "changes, result))")
    (dest / "syntax.fgram").write_text(grammar)
    program = (EXAMPLE / "demo.links").read_text().split("graph changed")[0]
    for path in dest.rglob("*.fgram"):
        text = path.read_text()
        for old, new in words.items():
            text = text.replace('"' + old + '"', '"' + new + '"')
        path.write_text(text)
    for old, new in words.items():
        program = program.replace(old + " ", new + " ")
    (root / ("math." + ext)).write_text(program)


def project(d, count):
    if count < 4:
        raise ValueError("the project needs at least four .flet files")
    (d / "project.pad").write_text('''project demo.graphs {
    include std
    languages {
        links = "links/syntax.fgram"
        paths = "paths/syntax.fgram"
    }
}
''')
    dialect(d, "links", {})
    dialect(d, "paths", {"graph": "route", "input": "from", "node": "station",
                         "link": "connect", "to": "towards", "read": "visit"})
    (d / "maker.flet").write_text('''export class Item { var weight: Int = 0; var next: Item? = null; }
export fun make(n: Int): Item {
    var left = Item(); var right = Item();
    left.weight = n; right.weight = 19;
    left.next = right; right.next = left;
    return right;
}
''')
    groups = (count - 2 + 63) // 64
    leaves = count - 2 - groups
    main = ['include "math.links" as a;', 'include "math.paths" as b;']
    terms = []
    for j in range(groups):
        names, values = [], []
        for i in range(j, leaves, groups):
            names.append(f'include "part{i}.flet" as p{i};')
            values.append(f'p{i}.answer(x)')
            (d / f"part{i}.flet").write_text('include "maker.flet" as lib;\n'
                f'export fun answer(x: Int): Int {{ return lib.make(x + {i}).weight; }}\n')
        (d / f"sum{j}.flet").write_text("\n".join(names) +
            '\nexport fun total(x: Int): Int { return ' + ' + '.join(values) + '; }\n')
        main.append(f'include "sum{j}.flet" as s{j};')
        terms.append(f"s{j}.total(11)")
    main.append("print(a.cycle(42), b.cycle(83), " + " + ".join(terms) + ");")
    (d / "main.flet").write_text("\n".join(main) + "\n")
    assert len(list(d.glob("*.flet"))) == count
    return leaves


def test(frog, scratch, count, probe=False):
    d = Path(tempfile.mkdtemp(dir=scratch, prefix="languages.")).resolve()
    print(d, flush=True)
    leaves = project(d, count)
    if count == 7:
        # Retain one checked operation even if all the nonnegative additions
        # are proved safe. Its failure path participates in the IR mutations.
        for i, op in ((1, "-"), (2, "*")):
            leaf = d / f"part{i}.flet"
            leaf.write_text(leaf.read_text().replace(f"x + {i}", f"x {op} {i}"))
    env = dict(os.environ, HOME=str(d), USERPROFILE=str(d), FROG_REPO_ROOT=str(ROOT),
               FROG_CHECK_KINDS="0", FROG_CHECK_NATIVE_MODULE="0", FROG_FLETOBJ="0", NO_COLOR="1")
    for name in list(env):
        if name.startswith(("FROGLET_", "GRAPH_")) or name in ("FROG_NO_CACHE", "FROG_RUNTIME_GC_THRESHOLD"):
            del env[name]
    chunks = ["--chunks", "1"] if count <= 128 else []
    source = d / "main.flet"
    meter = GraphProbe(d) if probe else None

    def build(tag, want, mode="", refusal=None):
        exe = d / (tag + (".exe" if os.name == "nt" else ""))
        start = time.monotonic()
        args = ["--gc", mode] if mode else []
        p = subprocess.run([frog, "build", "--native", "--release", "--clang", "--keep-ir",
                            "--verbose", *chunks, *args, source, "-o", exe],
                           capture_output=True, env=env, cwd=d, timeout=600)
        (d / (tag + ".log")).write_bytes(p.stdout + p.stderr)
        if refusal:
            assert p.returncode > 0 and refusal in p.stderr and not exe.exists(), (tag, p.stderr[-1200:])
            return
        assert p.returncode == 0, (tag, p.stdout[-500:], p.stderr[-1300:])
        if tag in ("hot", "escapeHot"):
            assert b"(reused)" in p.stdout, p.stdout[-500:]
        warning = b"note: some objects of this program may point at each other in a loop"
        if tag in ("escape", "escapeHot"):
            assert p.stderr.count(warning) == 1 and b"Item in make" in p.stderr, (tag, p.stderr)
        else:
            assert warning not in p.stderr, (tag, p.stderr)
        run = subprocess.run([exe], capture_output=True, cwd=d, env=env, timeout=30)
        assert (run.returncode, run.stdout, run.stderr) == (0, want.encode(), b""), (tag, run)
        response, = d.glob(".frog/cache/selfhost-rt/work_*/link.rsp")
        units = linked_units(response)
        assert len(units) > 1, units
        guards = 0 if mode == "reference" else leaves + 2
        verify_guards(units, guards)
        elapsed = time.monotonic() - start
        if meter and tag in ("reference", "cold", "hot", "strict", "edited", "grammar", "restored"):
            if tag in ("cold", "strict", "edited", "grammar", "restored") and os.name != "nt":
                assert verify_ir(units) == guards, tag
                if tag == "cold" and count == 7:
                    fast = [body.split("\n}", 1)[0] for unit in units
                            for body in unit.read_text().split("\nunlimited:\n")[1:]]
                    for op in ("add nuw nsw", "mul nuw nsw", "@llvm.ssub.with.overflow"):
                        assert any(op in body for body in fast), op
                    assert not any("@llvm.sadd.with.overflow" in body or
                                   "@llvm.smul.with.overflow" in body for body in fast)
                    rejected = mutations(units)
                    assert rejected >= 32, rejected
                    print(f"ok   final IR: {guards} reachable guards and {rejected} rejected mutations")
            meter.inspect(tag, units, want.encode(), env, control=leaves + 2 if mode == "reference" else 0,
                          visits=guards if tag in ("cold", "strict") else 0)
        print(tag, count, "files,", len(units), "units,", guards, "guards,",
              round(elapsed, 3), "s:", want.strip(), flush=True)
        return {p.name: hashlib.sha256(p.read_bytes()).digest() for p in units}

    initial = f"42 83 {19 * leaves}\n"
    build("reference", initial, "reference")
    cold = build("cold", initial)
    assert build("hot", initial) == cold
    build("strict", initial, "static")
    # A dependency changes without any change to the caller's source or signature.
    maker = d / "maker.flet"
    maker.write_text(maker.read_text().replace("= 19;", "= 23;"))
    changed = build("edited", f"42 83 {23 * leaves}\n")
    assert any(changed[k] != cold.get(k) for k in changed)
    # The grammar now links a node to itself. Source spellings don't change.
    link = d / "paths/pieces/link.fgram"
    original = link.read_text()
    link.write_text(original.replace('source, "next"), target)', 'source, "next"), source)'))
    assert link.read_text() != original
    build("grammar", f"42 7 {23 * leaves}\n")
    build("grammarRef", f"42 7 {23 * leaves}\n", "reference")
    link.write_text(original)
    assert build("restored", f"42 83 {23 * leaves}\n") == changed
    source.write_text('include "maker.flet" as saved;\n' + source.read_text() +
                      'var keep = saved.make(37); print(keep.weight);\n')
    escaped = build("escape", f"42 83 {23 * leaves}\n23\n")
    assert build("escapeHot", f"42 83 {23 * leaves}\n23\n") == escaped
    build("refused", None, "static", b"--gc static")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frog", type=Path)
    parser.add_argument("scratch", type=Path)
    parser.add_argument("count", nargs="?", type=int, default=7)
    parser.add_argument("--probe", action="store_true")
    args = parser.parse_args()
    test(args.frog.resolve(), args.scratch.resolve(), args.count, args.probe)
