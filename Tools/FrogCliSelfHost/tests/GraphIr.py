"""Ordinary-path oracle for the retained standalone IR in GraphLanguages.

Assume the linked, syntactically valid, one-instruction-per-line units, a
current world, no quota or fault injection and the standalone C runtime.
Only the emitted scalar ABI, stack slots, br/ret and spellings below are
supported. All conditional edges except the verified quota edge are taken.
Start after module initialization. Trust the listed runtime operations on
the fixture's scalar arguments and empty release slots. Grants can allocate
host storage. This checks guest allocation/callback *sites*, not C internals,
LLVM optimizations, value correctness, or the behavior under a quota.
"""
import re
from typing import NamedTuple


MAIN = "fletllvm_program_main"
TOP = "flet_top"
SCALAR = "(ptr %mod, ptr noalias nonnull %status, i64 %p0.0) nounwind"
HEADERS = {
    MAIN: "define i32 @fletllvm_program_main(ptr %mod, ptr %status) {",
    TOP: "define void @flet_top(ptr %mod, ptr %env, ptr %args, i32 %argc, ptr %ret, "
         "ptr noalias nonnull %status) nounwind {",
}
NAME = r"[A-Za-z_][A-Za-z0-9_.]*"
VALUE = r"(?:%t\d+|%p0\.0|-?\d+)"
WORLD = "declare ptr @froglet_world_current()"
OOM = "@froglet_oom_catchable = external global i8"

# Return type, declaration parameters and complete allowed operands. In
# particular, no pointer to a function can be passed as a callback.
LEAVES = {
    "llvm.assume": ("void", "i1", r"i1 %t\d+"),
    "llvm.memset.p0.i64": ("void", "ptr nocapture writeonly, i8, i64, i1 immarg",
                           r"ptr %ret, i8 0, i64 16, i1 false"),
    "llvm.sadd.with.overflow.i64": ("{ i64, i1 }", "i64, i64", rf"i64 {VALUE}, i64 {VALUE}"),
    "llvm.ssub.with.overflow.i64": ("{ i64, i1 }", "i64, i64", rf"i64 {VALUE}, i64 {VALUE}"),
    "fletllvm_program_grants": ("void", "ptr, i64, ptr", r"ptr @fl_grants, i64 \d+, ptr %status"),
    "fletllvm_native_std_print_plain": ("void", "ptr, i32, ptr, i32, ptr, ptr",
                                        r"ptr %mod, i32 %t\d+, ptr %s0, i32 3, ptr %tmp, ptr %status"),
    "fletllvm_val_release": ("void", "ptr", r"ptr %(ret|tmp)"),
    "fletllvm_fail_overflow": ("void", "ptr", r"ptr %status"),
}
DECLARATIONS = {WORLD} | {f"declare {kind} @{name}({params})"
                          for name, (kind, params, _) in LEAVES.items()}
TOP_CALL = "call void @flet_top(ptr %mod, ptr null, ptr null, i32 0, ptr %ret, ptr %status)"
GUARD = re.compile(
    r"(%t\d+) = call ptr @froglet_world_current\(\)\n"
    r"(%t\d+) = icmp eq ptr \1, null\n"
    r"(%t\d+) = load i8, ptr @froglet_oom_catchable\n"
    r"(%t\d+) = icmp ne i8 \3, 0\n"
    r"(%t\d+) = or i1 \2, \4\n"
    r"br i1 \5, label %limited, label %unlimited, !prof !0")
FALLBACK = re.compile(
    rf"(%t\d+) = call i64 @({NAME})\(ptr %mod, ptr %status, i64 %p0\.0\)\n"
    r"ret i64 \1, !either !2")
CALL = re.compile(rf"(?:(%t\d+) = )?call (void|i64|{{ i64, i1 }}) @({NAME})\(([^()]*)\)")
BRANCH = re.compile(rf"br (?:i1 %{NAME}, label %({NAME}), )?label %({NAME})(?:, !prof !0)?")
RETURN = re.compile(rf"ret (?:void|i32 0|i64 {VALUE})(?:, !fails !2)?")
LOCAL = re.compile(
    r"%[lmz]\d+ = alloca i64|%(?:tmp|ret) = alloca %FrogletValue|"
    r"%slots = alloca \[\d+ x %FrogletValue\]|"
    r"%(?:[sk]\d+|tmpk) = getelementptr inbounds i8, ptr %(?:slots|tmp), i64 \d+|"
    r"%t\d+ = getelementptr inbounds i32, ptr @flet_refs_top, i64 \d+|"
    r"%t\d+ = load i32, ptr %t\d+, !invariant.load !2|"
    r"%t\d+ = load i64, ptr %z\d+|"
    rf"store i64 {VALUE}, ptr %[slmz]\d+|store i64 2, ptr %k\d+|store i64 0, ptr %tmpk|"
    r"%t\d+ = extractvalue \{ i64, i1 \} %t\d+, [01]|"
    rf"%t\d+ = (?:add|mul) nuw nsw i64 {VALUE}, {VALUE}|"
    r"%(?:t\d+|g0) = load ptr, ptr %status(?:, !tbaa !20)?|"
    r"%(?:t\d+|refused) = icmp (?:eq|ne) ptr %(?:t\d+|g0), null")


class Unit(NamedTuple):
    declarations: set
    definitions: dict
    globals: dict


def _parse(text):
    unit = Unit(set(), {}, {})
    lines = iter(text.splitlines())
    for row in lines:
        row = row.strip()
        if not row or row.startswith((";", "!")) or row == "%FrogletValue = type { i64, i8, i8, [6 x i8] }":
            continue
        if row.startswith("declare "):
            if "@flcall_" in row or row in DECLARATIONS:
                unit.declarations.add(row)
            continue
        if row.startswith("@"):
            name, _, value = row.partition(" = ")
            if (name in unit.globals or not value or
                    not re.fullmatch(r"@(?:fl_grants|fl_tables|flet_refs_\w+|fl_tc\.[\w.]+|"
                                     r"fletllvm_nothing|fletllvm_no_method|froglet_oom_catchable)", name)
                    or (name == "@froglet_oom_catchable" and row != OOM)
                    or not re.match(r"(?:internal |private |external |unnamed_addr )*(?:global|constant) ", value)):
                raise AssertionError(("unknown global or alias", row[:150]))
            unit.globals[name] = value
            continue
        header = re.fullmatch(rf"define [^@]+@({NAME})\([^()]*\)[ \w]*\{{", row)
        if (not header or header[1] in unit.definitions or header[1] in LEAVES or
                header[1] in ("froglet_world_current", "froglet_oom_catchable")):
            raise AssertionError(("unknown or conflicting definition", row))
        body = []
        for line in lines:
            line = line.strip()
            if line == "}":
                break
            if line and not line.startswith(";"):
                body.append(line)
        else:
            raise AssertionError(("unterminated function", row))
        # Repeated internal runtime helpers are never permissible call targets.
        if not row.startswith("define internal ") or header[1].startswith("flcall_") or header[1] in HEADERS:
            unit.definitions[header[1]] = row, body
    return unit


def _blocks(name, body):
    blocks = {}
    for line in body:
        if re.fullmatch(NAME + ":", line):
            label = line[:-1]
            if label in blocks or (not blocks and label != "entry"):
                raise AssertionError(("bad block", name, label))
            blocks[label] = []
        elif not blocks:
            raise AssertionError(("missing entry", name))
        else:
            blocks[label].append(line)
    return blocks


def _guard(unit, name, blocks):
    if name in HEADERS:
        return False
    target = "flcall_.limited." + name[len("flcall_"):]
    if target not in unit.definitions and not {"limited", "unlimited"}.intersection(blocks):
        return False
    test = GUARD.fullmatch("\n".join(blocks.get("entry", [])))
    call = FALLBACK.fullmatch("\n".join(blocks.get("limited", [])))
    header, body = unit.definitions.get(target, ("", []))
    if (not test or len(set(test.groups())) != 5 or WORLD not in unit.declarations or
            "@froglet_oom_catchable" not in unit.globals or not call or call[2] != target or
            header != f"define internal i64 @{target}{SCALAR} cold noinline {{" or
            len(body) < 2 or body[0] != "entry:"):
        raise AssertionError(("invalid memory guard or delegated status", name))
    # These fixtures contain only scalar argument calculations and calls
    # to factories with literal fields. Eliding a call must preserve every
    # arithmetic operation, including whether it can fail. The two paths
    # use different SSA names, so compare instructions in source order.
    def arithmetic(lines):
        steps = []
        for line in lines:
            op = re.fullmatch(r"%t\d+ = (add|mul) nuw nsw i64 .+", line)
            checked = re.fullmatch(r"%t\d+ = call \{ i64, i1 \} @llvm\.s(add|sub|mul)\.with\.overflow\.i64\(.+\)", line)
            if op or checked:
                steps.append(((op or checked)[1], checked is not None))
        return steps
    fast = arithmetic(line for block in blocks.values() for line in block)
    alternatives = [body]
    if "graph.cells:" in body:
        split = body.index("graph.original:")
        if body.index("graph.cells:") >= split or body.count("graph.original:") != 1:
            raise AssertionError(("malformed limited body", name))
        alternatives = [body[:split], body[split:]]
    for path in alternatives:
        if fast != arithmetic(path):
            raise AssertionError(("arithmetic check differs from fallback", name, fast, arithmetic(path)))
    return True


def _calls(unit, name, blocks, guarded):
    # Only the full guard above justifies removing an edge. In particular
    # cold, overflow and status-failure blocks remain in the traversal.
    pending = ["unlimited" if guarded else "entry"]
    seen = set()
    while pending:
        label = pending.pop()
        if label in seen:
            continue
        seen.add(label)
        lines = blocks.get(label)
        if not lines:
            raise AssertionError(("missing or empty block", name, label))
        branch = BRANCH.fullmatch(lines[-1])
        if branch:
            pending.extend(dest for dest in branch.groups() if dest)
        elif not RETURN.fullmatch(lines[-1]):
            raise AssertionError(("unsupported terminator", name, label, lines[-1]))
        for line in lines[:-1]:
            if LOCAL.fullmatch(line):
                continue
            call = CALL.fullmatch(line)
            if not call or bool(call[1]) != (call[2] != "void"):
                raise AssertionError(("unsupported instruction or call", name, label, line))
            _, result, target, args = call.groups()
            if target in LEAVES:
                kind, params, operands = LEAVES[target]
                if (kind != result or not re.fullmatch(operands, args) or
                        f"declare {kind} @{target}({params})" not in unit.declarations):
                    raise AssertionError(("unexpected runtime call", name, line))
            elif name == MAIN and line == TOP_CALL:
                yield TOP
            elif (re.fullmatch(r"flcall_" + NAME, target) and result == "i64" and
                  re.fullmatch(rf"ptr %mod, ptr %status, i64 {VALUE}", args)):
                yield target
            else:
                raise AssertionError(("unexpected call", name, label, line))


def _walk(modules):
    public = {}
    refs = []
    for path, unit in modules.items():
        for name, (header, _) in unit.definitions.items():
            if header.startswith("define internal "):
                continue
            if name in public:
                raise AssertionError(("duplicate definition", name, path, public[name]))
            public[name] = path
        value = unit.globals.get("@flet_refs_top", "")
        if value.startswith("constant "):
            refs.append(value)
    guarded = []
    pending = [MAIN]
    seen = set()
    while pending:
        name = pending.pop()
        if name in seen:
            continue
        seen.add(name)
        if name not in public:
            raise AssertionError(("unresolved call", name))
        path = public[name]
        unit = modules[path]
        header, body = unit.definitions[name]
        if header != HEADERS.get(name, f"define i64 @{name}{SCALAR} {{"):
            raise AssertionError(("unexpected function ABI", header))
        if name == MAIN and not re.fullmatch(r'private unnamed_addr constant \[\d+ x i8\] c"[^"]*"',
                                             unit.globals.get("@fl_grants", "")):
            raise AssertionError("missing program grants")
        if name == TOP:
            table = re.fullmatch(r"(constant \[\d+ x i32\]) \[i32 -?\d+(?:, i32 -?\d+)*\]",
                                 refs[0] if refs else "")
            if (len(refs) != 1 or not table or
                    unit.globals.get("@flet_refs_top") not in (refs[0], "external " + table[1])):
                raise AssertionError("unresolved top reference table")
        blocks = _blocks(name, body)
        guard = _guard(unit, name, blocks)
        if guard:
            guarded.append((path, name))
        callees = list(_calls(unit, name, blocks, guard))
        if not guard and not callees:
            raise AssertionError(("unguarded scalar leaf or missing entry call", name))
        for callee in callees:
            if callee in unit.definitions:
                if public.get(callee) != path:
                    raise AssertionError(("local function shadows call", name, callee))
            elif callee == TOP or f"declare i64 @{callee}(ptr, ptr, i64)" not in unit.declarations:
                raise AssertionError(("undeclared call", name, callee))
            pending.append(callee)
    if TOP not in seen or not guarded:
        raise AssertionError("no reachable guarded program")
    return guarded


def _read(units):
    modules = {}
    for path in units:
        if path in modules:
            raise AssertionError(("duplicate unit", path))
        modules[path] = _parse(path.read_text())
    return modules


def verify_ir(units):
    """Check linked .ll paths and return the number of reachable memory guards."""
    return len(_walk(_read(units)))


def mutations(units):
    """Exercise the same parser and traversal on in-memory edits of real IR."""
    modules = _read(units)
    guards = _walk(modules)
    for path, name in guards:
        header, body = modules[path].definitions[name]
        if "call void @fletllvm_fail_overflow(ptr %status)" in body:
            break
    else:
        raise AssertionError("missing guarded arithmetic for mutation tests")
    text = path.read_text()
    start = text.index(header)
    end = text.index("\n}", start)
    original = text[start:end]
    blocks = _blocks(name, body)
    test = GUARD.fullmatch("\n".join(blocks["entry"]))
    call = FALLBACK.fullmatch("\n".join(blocks["limited"]))
    fallback = modules[path].definitions[call[2]][1]
    factory = re.search(rf"call {{ i64, i64 }} @({NAME})\(", "\n".join(fallback))
    if not factory:
        raise AssertionError("missing fallback factory for mutation tests")
    allocation = "%t9000 = call i64 @fletllvm_new_object(ptr %mod, i32 0, ptr %status)"
    inject = "unlimited:\n"
    faults = [
        (inject, inject + "  %t9000 = add nuw nsw i64 %p0.0, 9223372036854775807\n"),
        ("icmp eq ptr", "icmp ne ptr"), ("icmp ne i8", "icmp eq i8"),
        ("or i1", "and i1"), (f"or i1 {test[2]}, {test[4]}", f"or i1 {test[2]}, {test[2]}"),
        (f"br i1 {test[5]}", f"br i1 {test[4]}"),
        ("label %limited, label %unlimited", "label %unlimited, label %limited"),
        ("ptr %status, i64 %p0.0", "ptr %mod, i64 %p0.0"),
        (f"ret i64 {call[1]}, !either !2", "ret i64 0, !either !2"),
        ("!either !2", "!fails !2"), (f"@{call[2]}(", "@flcall_.limited.missing("),
        ("br label %start", "br label %limited"), ("br label %start", "br label %missing"),
        ("call void @fletllvm_fail_overflow", "call void @unrecognized"),
        (header, header.replace("@" + name, "@flcall_missing_definition")),
    ]
    for line in (
        "call void %mod()", "tail call void %mod()",
        "call void @fletllvm_call_by_name(ptr %mod, ptr null, i32 0, ptr null, i32 0, ptr null, ptr %status)",
        "call void @fletllvm_future_then(ptr null, ptr null, ptr null, ptr %status)",
        "call void @fletllvm_val_release(ptr @flet_top)",
        "call void @unknown()", allocation,
        "%t9000 = call i64 @flcall_missing(ptr %mod, ptr %status, i64 0)",
        f"%t9000 = call {{ i64, i64 }} @{factory[1]}(ptr %mod, ptr %status, i64 0)",
        f"%t9000 = call i64 @{call[2]}(ptr %mod, ptr %status, i64 %p0.0)",
        "store i8 1, ptr @froglet_oom_catchable",
    ):
        faults.append((inject, inject + "  " + line + "\n"))

    def check(unit, source):
        edited = _parse(source)
        return _walk({**modules, unit: edited})

    dead = text[:end] + f"\ndead:\n  {allocation}\n  ret i64 0" + text[end:]
    check(path, dead)
    root = next(p for p, unit in modules.items() if MAIN in unit.definitions)
    entry = root.read_text()
    edits = [
        (root, "entry call", entry.replace(TOP_CALL, "call void %mod()")),
        (root, "allocation on refusal", entry.replace("ungranted:\n", f"ungranted:\n  {allocation}\n")),
        (path, "reachable dead block", dead.replace(original, original.replace("br label %start", "br label %dead"))),
        (path, "missing fallback", text.replace(f"define internal i64 @{call[2]}(", "define internal i64 @missing(")),
        (path, "shadowed memory flag", text.replace(OOM, "@froglet_oom_catchable = global i8 0")),
        (path, "shadowed world", text.replace(WORLD, "define ptr @froglet_world_current() {\nentry:\n  ret ptr null\n}")),
    ]
    for old, new in faults:
        changed = original.replace(old, new, 1)
        if changed == original:
            raise AssertionError(("mutation did not apply", old))
        edits.append((path, new, text[:start] + changed + text[end:]))
    for unit, label, source in edits:
        try:
            check(unit, source)
        except AssertionError:
            continue
        raise AssertionError(("undetected IR mutation", label))
    return len(edits)
