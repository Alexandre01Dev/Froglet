"""Fail closed on bytecode schema drift. This checks an inventory, not execution.

The numeric tags here are independent of the emitter. An obligation names the
first ownership question to review. Each instruction may have other effects
(including exceptions, dispatch or a last-use release). Nothing in this table
grants permission to remove a runtime operation.
"""
import json
from pathlib import Path
import re


TOOLS = Path(__file__).resolve().parents[2]
FRONT = TOOLS / "FletSelfHost"
WRITER = TOOLS / "Ccmel/src/Ccmel/BytecodeWriter.flet"
VM = TOOLS / "FletVm/Bytecode/OpCode.flet"
LLVM = TOOLS / "FletLlvm"

# Keep explicit tags: swapping the same two names in every serialization
# table must still be detected. No range defaults or catch-all categories.
OPERATIONS = {
    "source": {0: "LoadConstant", 1: "LoadGlobal", 3: "LoadLocal", 61: "LoadUpvalue"},
    "root replacement": {2: "StoreGlobal", 4: "StoreLocal", 62: "StoreUpvalue"},
    "borrow": {5: "CreateLocalReference", 6: "CreateGlobalReference", 7: "CreateObjectFieldReference",
               8: "CreateNativePropertyReference", 9: "CreateIndexReference", 63: "CreateUpvalueReference"},
    "read edge": {10: "LoadReference", 38: "GetObjectField", 43: "GetIndex", 48: "GetIterationItem",
                  69: "GetEnumPayload", 72: "GetRecordField", 81: "GetIterationValue"},
    "write edge": {11: "StoreReference", 12: "StoreReferenceDiscard", 39: "SetObjectField",
                   40: "InitializeObjectField", 44: "SetIndex", 59: "AppendChildren", 73: "UpdateRecordField"},
    "conversion": {13: "CheckType", 14: "TypeIs", 30: "ToBoolean", 68: "IsEnumVariant", 80: "CastType"},
    "alias or copy": {15: "CopyValue", 16: "Duplicate", 45: "SliceList", 71: "CopyRecord"},
    "operators": {17: "Add", 18: "Subtract", 19: "Multiply", 20: "Divide", 21: "Remainder",
                  22: "Negate", 23: "Not", 24: "Equal", 25: "NotEqual", 26: "Less",
                  27: "LessOrEqual", 28: "Greater", 29: "GreaterOrEqual"},
    "join or back edge": {31: "Jump", 32: "JumpIfFalse"},
    "call": {33: "CallFlet", 34: "CallObjectMethod", 64: "CallValue"},
    "host": {35: "CallNative", 54: "GetNativeProperty", 55: "CallNativeMethod", 74: "CallExtern"},
    "new identity": {36: "CreateObject", 37: "CreateError", 41: "CreateList", 42: "CreateMap",
                     67: "MakeEnum", 70: "MakeRecord", 75: "CreateCollection"},
    "iteration": {46: "GetIterationVersion", 47: "GetIterationCount", 49: "CheckRangeStep"},
    "exception": {50: "EnterTry", 51: "LeaveTry", 52: "LeaveCatch", 53: "Throw"},
    "end lifetime or transfer": {56: "Return", 57: "Pop", 58: "Halt"},
    "capture": {60: "MakeClosure", 65: "FreshLocalCell", 66: "FreshGlobalCell"},
    "suspended root": {76: "CreateFuture", 77: "CompleteFuture", 78: "CompletedFuture", 79: "FutureThen"},
}
SCHEMAS = (
    ("valueKindNames", "Runtime/FletValue.flet", "FletValueKind",
     "Null Bool Integer Float String NativeObject Object List Map Error Reference Length LengthUnit "
     "Function Enum Record Future Set Deque PriorityQueue PersistentList PersistentMap SortedSet SortedMap SlotMap Shared"),
    ("captureSourceNames", "Bytecode/FletFunction.flet", "FletCaptureSource", "Local Upvalue Global"),
    ("fieldDefaultNames", "Bytecode/FletClass.flet", "FletFieldDefaultKind",
     "Value EmptyList EmptyMap EmptySet EmptyDeque EmptyPriorityQueue EmptySortedSet EmptySortedMap EmptySlotMap"),
)

# A second index groups overlapping obligations independently of the
# presentation above. "alloc" includes the policy checker's allocations,
# including reference cells; callees may allocate additional memory.
EFFECTS = {
    "alloc": {5, 6, 7, 8, 9, 15, 36, 37, 41, 42, 45, 60, 63, 65, 66, 67, 70, 71, 73, 75, 76, 78, 79},
    "read": {0, 1, 3, 10, 38, 43, 46, 47, 48, 54, 61, 69, 72, 81},
    "replace": {2, 4, 11, 12, 39, 40, 44, 59, 62, 73, 77},
    "address": {5, 6, 7, 8, 9, 63},
    "convert": {13, 14, 30, 68, 80},
    "copy": {15, 16, 45, 71},
    "operator": {17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29},
    "control": {31, 32, 49, 50, 51, 52, 53, 56, 58},
    "dispatch": {33, 34, 35, 54, 55, 64, 74},
    "host": {8, 35, 54, 55, 74},
    "unwind": {50, 51, 52, 53},
    "release": {2, 4, 11, 12, 39, 44, 51, 52, 53, 56, 57, 58, 62, 65, 66},
    "capture": {60, 61, 62, 63, 65, 66},
    "suspend": {76, 77, 78, 79},
}
REQUIRED = {
    "source": "read", "root replacement": "replace release", "borrow": "address alloc",
    "read edge": "read", "write edge": "replace", "conversion": "convert",
    "alias or copy": "copy", "operators": "operator", "join or back edge": "control",
    "call": "dispatch", "host": "dispatch host", "new identity": "alloc",
    "iteration": "", "exception": "unwind control", "end lifetime or transfer": "release",
    "capture": "capture alloc", "suspended root": "suspend",
}

# Operand-sensitive forms. These are review obligations, not evidence that
# the corresponding collector-free code exists. Pop 2/3 are serialized as
# Pop but both readers turn them into two-input future operations.
FORMS = {
    (57, 0, 0): (57, "discard", "release"),
    (57, 2, 0): (78, "cancel handler or future list", "suspend retain callback"),
    (57, 3, 0): (78, "dynamic cancel handler", "suspend retain callback"),
    (78, 0, 0): (78, "completed value", "alloc suspend retain"),
    (78, 1, 0): (78, "completed failure", "alloc suspend retain unwind"),
    (79, 0, 0): (79, "then", "alloc suspend retain callback"),
    (79, 1, 0): (79, "await", "alloc suspend retain callback unwind"),
    (75, 17, 0): (75, "empty Set", "alloc"),
    (75, 18, 0): (75, "empty Deque", "alloc"),
    (75, 19, 0): (75, "empty PriorityQueue", "alloc"),
    (75, 20, 0): (75, "empty PersistentList", "alloc"),
    (75, 21, 0): (75, "empty PersistentMap", "alloc"),
    (75, 22, 0): (75, "empty SortedSet", "alloc"),
    (75, 23, 0): (75, "empty SortedMap", "alloc"),
    (75, 24, 0): (75, "empty SlotMap", "alloc"),
    (75, 20, 1): (75, "PersistentList source", "alloc copy retain"),
    (75, 21, 1): (75, "PersistentMap source", "alloc copy retain callback"),
}


def check(condition, message):
    if not condition:
        raise AssertionError(message)


def one(pattern, text):
    matches = re.findall(pattern, text, re.S)
    check(len(matches) == 1, (pattern, len(matches)))
    return matches[0]


def names(text, enum):
    body = one(r"\bexport\s+enum\s+" + enum + r"\s*\{([^{}]*)\}", text)
    return [s.strip() for s in body.strip().rstrip(",").split(",")]


def serialized(writer, function):
    return json.loads(one(r"\bexport\s+fun\s+" + function +
                          r"\(\):\s*List<String>\s*\{\s*return\s*(\[[^;]+\]);\s*\}", writer))


def obligations(operations, effects, forms, expected):
    domain = set(range(len(expected)))
    check(set(operations) == set(REQUIRED), "missing or unknown review group")
    check(set().union(*effects.values()) == domain, "incomplete effect inventory")
    for role, tags in operations.items():
        for effect in REQUIRED[role].split():
            check(set(tags) <= effects[effect], (role, effect))
    check(set(operations["iteration"]) == {46, 47, 49}, "iteration protocol")
    policy = (FRONT / "Extensions/FletEffects.flet").read_text()
    alloc = one(r"fun allocates\(code: OpCode\): Bool\s*\{\s*return \[(.*?)\]\.contains\(code\);", policy)
    check({s.strip() for s in alloc.split(",")} == {"OpCode." + expected[i] for i in effects["alloc"]},
          "allocation obligations differ from FletEffects")
    cache = (FRONT / "Compilation/BodyRecords.flet").read_text()
    body = one(r"fun allOpCodes\(\): List<OpCode>\s*\{\s*return \[(.*?)\];", cache)
    check([s.strip() for s in body.split(",")] == ["OpCode." + name for name in expected], "body cache tags")
    stack = (LLVM / "Ir/StackEffects.flet").read_text()
    pops = one(r"fun opPops\([^{]*\{.*?match \(op\) \{(.*?)_ => 0\s*\}", stack)
    check([int(i) for i in re.findall(r"(\d+) =>", pops)] == list(range(len(expected))), "LLVM pop rules")
    pushes = one(r"fun opPushes\([^{]*\{.*?match \(op\) \{(.*?)_ => 1\s*\}", stack)
    zero = [2, 4, 12, 31, 32, 50, 51, 52, 53, 56, 57, 58, 59, 62, 65, 66, 77, 79]
    check(re.findall(r"(\d+) => (\d+)", pushes) == [(str(i), "0") for i in zero] + [("16", "2")],
          "LLVM push rules")
    for reader in (LLVM / "Bytecode/Module.flet", VM.parent / "Serialization/FletBytecodeReader.flet"):
        check("ops.add(if (op == 57 && operand != 0) 78 else op);" in reader.read_text(), str(reader))
    native = (TOOLS / "FrogCliSelfHost/src/Cli/NativeModule.flet").read_text()
    check(re.search(r"tag == pop && operand != 0\) \{\s*(?://[^\n]*\n\s*)?tag = completedFuture;", native),
          "native Pop conversion")
    compiler = (FRONT / "Compilation/BytecodeCompiler.flet").read_text()
    kinds = SCHEMAS[0][3].split()
    kind_table = one(r"fun valueKindNumber\(kind: FletValueKind\): Int \{\s*return match \(kind\) \{(.*?)\};", compiler)
    check(re.findall(r"FletValueKind\.(\w+) => (\d+)", kind_table) == [(k, str(i)) for i, k in enumerate(kinds)],
          "compiler value tags")
    sources = one(r"fun collectionFactoryAcceptsSource\([^{]*\{(.*?)\}", compiler)
    source_kinds = {kinds.index(k) for k in re.findall(r"FletValueKind\.(\w+)", sources)}
    required = {(75, k, 0) for k in range(17, 25)} | {(75, k, 1) for k in source_kinds}
    required |= {(57, i, 0) for i in (0, 2, 3)} | {(op, i, 0) for op in (78, 79) for i in (0, 1)}
    check(set(forms) == required, "missing or unsupported operand form")
    for (op, a, b), (target, case, rules) in forms.items():
        check(target == (78 if op == 57 and a else op) and case and rules, (op, a, b))
        if op == 75:
            check(kinds[a] in case and "alloc" in rules and (not b or "retain" in rules), case)
        if target == 78 and a > 1:
            check({"retain", "callback", "suspend"} <= set(rules.split()), case)


def inventory(operations, writer, frontend, vm, effects=EFFECTS, forms=FORMS):
    tags = {}
    for role, group in operations.items():
        check(role and group and not tags.keys() & group.keys(), ("duplicate or empty", role))
        tags.update(group)
    check(set(tags) == set(range(len(tags))), "non-contiguous opcode obligations")
    expected = [tags[i] for i in range(len(tags))]
    check(len(set(expected)) == len(tags), "duplicate instruction")
    check(serialized(writer, "opCodeNames") == expected, "writer tag order or missing obligation")
    check(names(frontend, "OpCode") == expected, "compiler instruction order")
    check(int(one(r"fun opCodeCount\(\): Int\s*\{\s*return (\d+);", vm)) == len(tags), "VM count")
    pairs = re.findall(r'^\s*(\d+)\s*=>\s*"(\w+)"', vm, re.M)
    check([(int(tag), name) for tag, name in pairs] == list(enumerate(expected)), "VM tag mismatch")
    for function, path, enum, schema in SCHEMAS:
        check(serialized(writer, function) == schema.split(), function)
        check(names((FRONT / path).read_text(), enum) == schema.split(), enum)
    obligations(operations, effects, forms, expected)
    return expected


def audit():
    writer = WRITER.read_text()
    front = (FRONT / "Bytecode/OpCode.flet").read_text()
    vm = VM.read_text()
    expected = inventory(OPERATIONS, writer, front, vm)
    faults = [
        (OPERATIONS, writer, front.replace("LoadConstant,", "NewRoot, LoadConstant,"), vm),
        (OPERATIONS, writer.replace('"LoadGlobal", "StoreGlobal"', '"StoreGlobal", "LoadGlobal"'), front, vm),
        (OPERATIONS, writer, front, vm.replace('8 => "CreateNativePropertyReference"', '8 => "Unknown"')),
        (OPERATIONS, writer.replace('"Shared"', '"NewKind"'), front, vm),
        (OPERATIONS, writer.replace('"Upvalue"', '"NewCapture"'), front, vm),
        (OPERATIONS, writer.replace('"EmptyList"', '"NewDefault"'), front, vm),
    ]
    for role in OPERATIONS:
        faults.append(({k: v for k, v in OPERATIONS.items() if k != role}, writer, front, vm))
    faults.append(({"operators": dict(enumerate(expected))}, writer, front, vm))
    moved = {k: v.copy() for k, v in OPERATIONS.items()}
    moved["operators"][60] = moved["capture"].pop(60)
    faults.append((moved, writer, front, vm))
    faults.append((OPERATIONS, writer, front, vm, dict(EFFECTS, alloc=EFFECTS["alloc"] - {45})))
    for key in FORMS:
        faults.append((OPERATIONS, writer, front, vm, EFFECTS, {k: v for k, v in FORMS.items() if k != key}))
    for key in ((57, 2, 0), (75, 25, 0), (75, 17, 1)):
        faults.append((OPERATIONS, writer, front, vm, EFFECTS, {**FORMS, key: FORMS[(57, 0, 0)]}))
    for index, fault in enumerate(faults):
        try:
            inventory(*fault)
        except AssertionError:
            continue
        raise AssertionError(f"undetected inventory mutation {index}")
    print(f"ok   inventory: {len(expected)} instructions, {len(OPERATIONS)} review groups,"
          f" {len(FORMS)} operand forms, {len(faults)} rejected mutations; value, capture and default tags agree")
    return expected


if __name__ == "__main__":
    audit()
