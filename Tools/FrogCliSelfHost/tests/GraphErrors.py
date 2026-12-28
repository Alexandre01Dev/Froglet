"""python3 -B GraphErrors.py <native frog> <scratch folder>

Check Error ancestry independently of class visibility, including the native
module read back from bytecode and the eligibility of a cyclic local graph.
"""
import argparse
import os
from pathlib import Path
import re
import subprocess
import tempfile


ROOT = Path(__file__).resolve().parents[3]
PARITY = re.compile(r"native module check: the whole module and its [1-9]\d* units give the same IR as the bytecode")

DATA = """\
class Twin { fun toString(): String { return "private data"; } }
export fun hidden(): Any { return Twin(); }
export class Packet {
    var code: String = "DECOY";
    var message: String = "not thrown";
    fun toString(): String { return "packet"; }
}
export class Error { fun toString(): String { return "data Error"; } }
"""

FAULTS = """\
class Twin extends Error {
    init() { this.code = "HIDDEN"; this.message = "private fault"; }
}
export fun hidden(): Any { return Twin(); }
export class Problem extends Error {
    var detail: Int = 0;
    init(tag: String, text: String, n: Int) { this.code = tag; this.message = text; this.detail = n; }
}
"""

TYPES = """\
import data as d;
import faults as f;
class ChildPacket extends d.Packet {}
class ChildProblem extends f.Problem {
    init(n: Int) { super("CHILD", "bad row", n); }
}
fun inspect(label: String, value: Any) {
    print(label, value is Error, value is d.Error, value is d.Packet, value is f.Problem);
    try { throw value; }
    catch (e: f.Problem) { print("problem", e.code, e.message, e.detail); }
    catch (e: Error) { print("error", e.code, e.message); }
}
inspect("private", d.hidden());
inspect("export", d.Packet());
inspect("derived", ChildPacket());
inspect("qualified", d.Error());
inspect("private", f.hidden());
inspect("export", f.Problem("BASE", "bad input", 17));
inspect("derived", ChildProblem(29));
inspect("builtin", Error("BUILTIN", "other"));
"""

EXPECTED = """\
private false false false false
error FLET4000 private data
export false false true false
error FLET4000 packet
derived false false true false
error FLET4000 packet
qualified false true false false
error FLET4000 data Error
private true false false false
error HIDDEN private fault
export true false false true
problem BASE bad input 17
derived true false false true
problem CHILD bad row 29
builtin true false false false
error BUILTIN other
"""

GRAPH = """\
class Cell { var mark: Int = 0; var link: Cell? = null; }
fun score(n: Int): Int {
    var a = Cell(); var b = Cell();
    a.link = b; b.link = a;
    a.mark = n; b.mark = n + 3;
    return a.mark + (a.link as Cell).mark;
}
print(score(5), score(-4));
"""


def build(frog, folder, env, name, mode, expected):
    source = folder / (name + ".flet")
    exe = folder / (name + "-" + mode + (".exe" if os.name == "nt" else ""))
    p = subprocess.run([frog, "build", "--native", "--release", "--clang", "--keep-ir",
                        "--chunks", "128", "--gc", mode, source, "-o", exe],
                       env=env, cwd=folder, capture_output=True, text=True, timeout=180)
    log = p.stdout + p.stderr
    if expected is not None and p.returncode:
        raise AssertionError((name, mode, p.returncode, log[-2000:]))
    if not PARITY.search(log):
        raise AssertionError((name, mode, "missing bytecode comparison", log[-2000:]))
    if expected is None:
        if p.returncode <= 0 or "--gc static cannot prove this program: unproved object lifetime" not in log:
            raise AssertionError((name, mode, "expected refusal", log[-2000:]))
        if not re.search(r"at instruction \d+ \(CreateObject Cell\)", log) or not re.search(
                rf"(?m)^  at .+{name}\.flet:3:\d+$", log):
            raise AssertionError((name, "missing source location", log[-2000:]))
        return
    run = subprocess.run([exe], env=env, cwd=folder, capture_output=True, text=True, timeout=30)
    if (run.returncode, run.stdout, run.stderr) != (0, expected, ""):
        raise AssertionError((name, mode, "expected", expected, "got", run.returncode, run.stdout, run.stderr))
    path, = folder.glob(f".frog/cache/selfhost-rt/work_{name}-*/module.ll")
    return path.read_text(encoding="utf-8")


def check_types(frog, folder, env):
    for name, source in [("data", DATA), ("faults", FAULTS), ("types", TYPES)]:
        (folder / (name + ".flet")).write_text(source, encoding="utf-8")
    for name, program, reason in [
        ("hiddenData", "import data.{Twin};", "FLET1306: Module 'data' does not export 'Twin'."),
        ("hiddenFault", "import faults.{Twin};", "FLET1306: Module 'faults' does not export 'Twin'."),
        ("badCatch", "import data as d;\ntry { throw d.Error(); } catch (e: d.Error) {}", "FLET1238:"),
    ]:
        source = folder / (name + ".flet")
        source.write_text(program + "\n", encoding="utf-8")
        p = subprocess.run([frog, "check", "--no-fix", source], env=env, cwd=folder,
                           capture_output=True, text=True, timeout=30)
        if p.returncode <= 0 or reason not in p.stdout + p.stderr:
            raise AssertionError((name, reason, p))
    ir = build(frog, folder, env, "types", "auto", EXPECTED)
    # The runtime can recover missing Error flags by scanning the ancestry.
    # Check the emitted flags too. These names first occur in their class rows
    # (all type tests use qualified names), followed by the base ID and flags.
    table, = re.findall(r'^@fl_tables = .* c"(.*)"$', ir, re.M)
    for name, flags in [("Packet", "00"), ("ChildPacket", "00"), ("Problem", "02"), ("ChildProblem", "02")]:
        marker = rf"\01\{len(name):02X}{name}\00"
        found = re.findall(re.escape(marker) + r"\\[0-9A-Fa-f]{2}\\([0-9A-Fa-f]{2})", table)
        if found != [flags]:
            raise AssertionError((name, "native class flags", found, flags, table))
    print("ok   private and exported classes, qualified names, homonyms, is Error and typed catches")


def check_implicit(frog, folder, env):
    # A default class operand of zero only works by accident for the
    # first class. Exercise both initialization and the implicit copy
    # from the first String field to the inherited message.
    decoy = 'class Unit { var name: String = "seed"; }\n'
    fault = ('class Broken extends Error { var index: Int = 0; var part: String = "wheel"; '
             'var other: String = "other"; }\n')
    caller = """\
fun work(n: Int) {
    try { throw Broken(n, "part " + str(n), "last"); }
    catch (e: Broken) { print(e.index, e.part, e.message, e.other, Unit().name); }
}
work(3);
work(4);
"""
    expected = "3 part 3 part 3 last seed\n4 part 4 part 4 last seed\n"
    (folder / "imported.flet").write_text(decoy + "export " + fault, encoding="utf-8")
    for name, declarations in (("first", fault + decoy), ("later", decoy + fault),
                               ("remote", "import imported.{Broken};\n" + decoy)):
        source = folder / (name + ".flet")
        source.write_text(declarations + caller, encoding="utf-8")
        p = subprocess.run([frog, "run", "--quiet", "--gc-warning", "off", source], cwd=folder, env=env,
                           capture_output=True, text=True, timeout=60)
        if (p.returncode, p.stdout, p.stderr) != (0, expected, ""):
            raise AssertionError((name, "implicit Error", p))
        build(frog, folder, env, name, "auto", expected)
    print("ok   implicit Error fields and inherited messages in both declaration orders and across modules")


def check_graphs(frog, folder, env):
    for exported in (False, True):
        for error in (False, True):
            name = ("public" if exported else "private") + ("Fault" if error else "Cell")
            source = GRAPH
            if error:
                # The implicit Error constructor takes the two declared fields.
                source = source.replace("class Cell", "class Cell extends Error").replace("Cell()", "Cell(0, null)")
            (folder / (name + ".flet")).write_text(("export " if exported else "") + source, encoding="utf-8")
            ir = build(frog, folder, env, name, "auto", "13 -5\n")
            body, = re.findall(r"^define [^\n]*i64 @flcall_flet_fn_\d+\([^\n]*\n(.*?)^}", ir, re.M | re.S)
            allocations = body.count("call i64 @fletllvm_new_object(") + body.count("call void @fletllvm_create_object(")
            actual = "label %unlimited" in body, "@flcall_.limited." in body, allocations
            expected = (False, False, 2) if error else (True, True, 0)
            if actual != expected:
                raise AssertionError((name, "graph guard, fallback, allocations", actual, expected))
            build(frog, folder, env, name, "static", None if error else "13 -5\n")
    print("ok   only ordinary cycles projected; native module and bytecode IR agree")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frog", type=Path)
    parser.add_argument("scratch", type=Path)
    args = parser.parse_args()
    frog = args.frog.resolve()
    with tempfile.TemporaryDirectory(prefix="graph-errors-", dir=args.scratch.resolve()) as work:
        env = dict(os.environ, HOME=work, USERPROFILE=work, TMPDIR=work, TEMP=work, TMP=work,
                   FROG_REPO_ROOT=str(ROOT), FROG_JOBS="4", FROG_CHECK_NATIVE_MODULE="1",
                   FROG_FLETOBJ="0", FROG_CHECK_KINDS="0", NO_COLOR="1")
        for key in ("FROG_NO_CACHE", "FROGLET_GC_THRESHOLD", "FROG_RUNTIME_GC_THRESHOLD",
                    "FROGLET_MEMORY_QUOTA", "FROGLET_FAIL_ALLOC_AT", "FROGLET_FAIL_ALLOC_ONE_IN",
                    "FROGLET_FAIL_ALLOC_SEED"):
            env.pop(key, None)
        check_types(frog, Path(work), env)
        check_implicit(frog, Path(work), env)
        check_graphs(frog, Path(work), env)


if __name__ == "__main__":
    main()
