"""Check the frozen native contracts of Ccmel and the self-hosted CLI.

Opaque includes retention, mutation, aliases, callbacks and global effects.
No declaration, including a non-allocating one, licenses a region optimization.
"""
from itertools import zip_longest
from pathlib import Path
import re


CLI = Path(__file__).resolve().parents[1]
BASE = CLI.parent / "Ccmel/host-surface.txt"
OVERLAY = CLI / "surface/cli-host-surface.txt"
EMBEDDED = CLI / "src/Cli/DefaultHostSurface.flet"
CONTRACTS = Path(__file__).with_suffix(".tsv")


def check(ok, message):
    if not ok:
        raise ValueError(message)


def signature(row, key):
    function = row[0] == "function"
    start = 5 if function else 8
    flags = row[start + 2:start + 4]
    check(all(bit in ("0", "1") for bit in flags), key)
    attributes = [s for bit, s in zip(flags, ("realTimeSafe", "mayAllocate")) if bit == "1"]
    check(row[12 if function else 13] == "1", f"{key}: missing interface")
    if function:
        constructor, global_value, standard = row[9:12]
        check(constructor in (r"\N", row[3]) and global_value in ("0", "1") and standard.isidentifier(), key)
        if constructor != r"\N":
            attributes.append("constructor")
        if global_value == "1":
            attributes.append("global")
        if standard != "None":
            attributes.append("builtin=" + standard)
    result, variadic = row[13:15] if function else row[14:16]
    check(variadic in ("0", "1") and row[15] in ("0", "1"), key)
    hidden = int(row[15]) if function else 0
    if variadic == "1":
        attributes.append("variadic")
    if hidden:
        check(row[16].isidentifier(), key)
        attributes.append("generic=" + row[16])
    fields = row[17 + hidden:]
    count = len(fields) // 4
    check(len(fields) == count * 4 and row[16 + hidden] == str(count), f"{key}: parameter count")
    low = hidden
    params = []
    for i in range(0, len(fields), 4):
        name, typ, optional, reference = fields[i:i + 4]
        check(name.isidentifier() and optional in ("0", "1") and reference == "0", f"{key}: parameter {name}")
        low += optional == "0"
        params.append(name + ("?" if optional == "1" else "") + ":" + typ)
    high = 2147483647 if variadic == "1" else count + hidden
    check(row[start:start + 2] == [str(low), str(high)], f"{key}: arity")
    return [result, " ".join(attributes) or "-", *params]


def check_flat(flat, row, setter):
    module, owner, name = row[4:7]
    method = f"${owner}.{name}" + ("=" if setter else "")
    target = module + "." + method
    args = ["value", row[14], "0", "0"] if setter else row[17:]
    low, high = (2, 2) if setter else (int(row[8]) + 1, int(row[9]) + 1)
    expected = [module, method, target, str(low), str(high), *row[10:12], r"\N", "0",
                "None", "1", row[14], "0", "0", str(1 + len(args) // 4),
                "receiver", owner, "0", "0", *args]
    check(flat.pop(target, None) == expected, f"{target}: missing or mismatched flat function")


def surface(rows, overlay):
    """Keep distinct entry points, sharing only signatures proved identical."""
    functions, aliases, selectors, flat = {}, {}, {}, {}
    members, indexed = set(), set()
    writes = 0
    for row in rows:
        kind, index = row[:2]
        if kind == "function":
            module, name, key = row[2:5]
            check(index == ("@" if overlay else "") + str(len(functions)), f"{key}: function id")
            check(key == module + "." + name and key not in functions.values(), f"{key}: binding")
            functions[index] = key
            if name.startswith("$"):
                flat[key] = row[2:]
                yield ["flat", key]
            else:
                check(name.isidentifier(), key)
                yield ["function", key, *signature(row, key)]
        elif kind == "functionName":
            check(len(row) == 3 and index not in aliases and row[2] in functions, f"functionName {index}")
            aliases[index] = functions[row[2]]
            if index != aliases[index]:
                yield ["alias", index, aliases[index]]
        elif kind == "member":
            module, owner, name, form = row[4:8]
            key = f"{module}.{owner}.{name}"
            check(index == ("%" if overlay else "") + str(len(members)), f"{key}: member id")
            check(row[2:4] == [owner, name] and (owner, name) not in members and
                  owner.isidentifier() and name.isidentifier(), f"{key}: binding")
            members.add((owner, name))
            selectors.setdefault(name, []).append(index)
            writable = row[12] == "1"
            check(form in ("Property", "Method") and row[12] in ("0", "1") and
                  (form == "Property" or not writable), f"{key}: kind")
            yield ["get" if form == "Property" else "method", key, *signature(row, key)]
            if writable:
                writes += 1
                yield ["set", key]
            if module in ("std.dom", "std.json"):
                check_flat(flat, row, setter=False)
                if writable:
                    check_flat(flat, row, setter=True)
        elif kind == "memberName":
            ids = selectors.pop(index, None)
            check(index not in indexed and ids and row[2:] == [str(len(ids)), *ids], f"memberName {index}")
            indexed.add(index)
        elif kind in ("module", "moduleAlias", "type", "target", "platform", "nativeLibraries",
                      "sourceModuleProviders", "generatedModuleProviders"):
            yield row
        elif kind not in ("generatedModule", "generatedSource", "bundledModule"):
            raise ValueError(f"unreviewed host row: {kind}")
    check(not flat and not selectors, "unpaired flat function or missing memberName")
    check(all(aliases.get(key) == key for key in functions.values()), "missing canonical functionName")
    check((len(functions), len(members), writes) == ((42, 271, 0) if overlay else (252, 284, 13)),
          "native operation count changed")


def inventory(base, overlay, contracts):
    expected = [s for s in contracts.split("\n") if s and not s.startswith("#")]
    actual = ["effects\topaque"]
    for label, rows in (("Ccmel", base), ("CLI", overlay)):
        actual.append("surface\t" + label)
        actual.extend("\t".join(row) for row in surface(rows, label == "CLI"))
    for old, new in zip_longest(expected, actual):
        check(old == new, f"native contract drift: expected {old!r}, found {new!r}")


def embedded(base, overlay, source):
    # surface/generate.flet appends replacement candidate lists for shared selectors.
    offsets = {p: sum(r[0] == k for r in base) for p, k in (("@", "function"), ("%", "member"))}
    previous = {r[1]: r[3:] for r in base if r[0] == "memberName"}
    merged = list(base)
    for fields in overlay:
        row = [str(offsets[s[0]] + int(s[1:])) if re.fullmatch(r"[@%][0-9]+", s) else s for s in fields]
        if row[0] == "memberName" and row[1] in previous:
            ids = previous[row[1]] + row[3:]
            row = [*row[:2], str(len(ids)), *ids]
        merged.append(row)
    lines = [s.strip() for s in source.split("\n") if s.strip() and not s.lstrip().startswith("//")]
    check(lines[:2] == ["export fun defaultHostSurfaceText(): String {", "List<String> chunks = [];"] and
          lines[-2:] == [r'return chunks.join("\n");', "}"], "unexpected embedded surface wrapper")
    chunks = []
    for line in lines[2:-2]:
        match = re.fullmatch(r'chunks\.add\("((?:[^"\\$]|\\["\\$ntr])*)"\);', line)
        check(match, "unexpected embedded surface expression")
        chunks.append(match[1])
    text = "\n".join("\t".join(r) for r in merged)
    escaped = text.replace("\\", "\\\\").replace('"', '\\"').replace("$", "\\$").replace("\t", "\\t")
    check(r"\n".join(chunks) == escaped.replace("\n", "\\n"), "stale DefaultHostSurface.flet")


def audit():
    base = [s.split("\t") for s in BASE.read_text(encoding="utf-8").split("\n") if s]
    cli = [s.split("\t") for s in OVERLAY.read_text(encoding="utf-8").split("\n") if s and not s.startswith("#")]
    contracts = CONTRACTS.read_text(encoding="utf-8")
    source = EMBEDDED.read_text(encoding="utf-8")
    inventory(base, cli, contracts)
    embedded(base, cli, source)

    def change(rows, kind, key, field, value):
        edited = [r.copy() for r in rows]
        column = {"function": 4, "member": 3}.get(kind, 1)
        row, = [r for r in edited if r[0] == kind and r[column] == key]
        row[field] = value
        return edited

    # Test the contract independently: a stale embedded copy must not mask a missed change.
    extra = ["function", "@42", "std", "probe", "std.probe", "0", "0", "0", "1",
             r"\N", "0", "None", "1", "Void", "0", "0", "0"]
    title = "std.dom.$Document.title"
    setter = change(base, "function", title + "=", 22, "Int")
    paired = change(setter, "function", title + "=", 13, "Int")
    paired = change(paired, "function", title, 13, "Int")
    paired = change(paired, "member", "title", 14, "Int")
    faults = [
        (inventory, base, cli + [extra, ["functionName", "std.probe", "@42"]], contracts),
        (inventory, base, [r for r in cli if "interop.jvm.maxMemory" not in r], contracts),
        (inventory, change(base, "function", "std.str", 18, "String"), cli, contracts),
        (inventory, base, change(cli, "function", "std.codec.fromBytes", 16, "U"), contracts),
        (inventory, base, change(cli, "member", "repeat", 9, "2"), contracts),
        (inventory, change(base, "functionName", "print", 2, "1"), cli, contracts),
        (inventory, base, change(cli, "moduleAlias", "codec", 2, "std.fory"), contracts),
        (inventory, base, change(cli, "memberName", "length", 3, "%0"), contracts),
        (inventory, change(base, "member", "title", 12, "0"), cli, contracts),
        (inventory, change(base, "function", title, 18, "Element"), cli, contracts),
        (inventory, setter, cli, contracts),
        (inventory, paired, cli, contracts),
        (inventory, base, cli, contracts.replace("set\tstd.dom.Document.title\n", "")),
        (inventory, base, cli, contracts.replace("effects\topaque", "effects\tpure")),
        (embedded, base, cli, source.replace("std.print", "std.probe", 1)),
    ]
    for i, (test, *args) in enumerate(faults):
        try:
            test(*args)
        except ValueError:
            continue
        raise AssertionError(f"undetected host mutation {i}")
    print(f"ok   hosts: 862 opaque operations, embedded CLI matches, {len(faults)} rejected mutations")


if __name__ == "__main__":
    try:
        audit()
    except (OSError, ValueError, IndexError) as error:
        raise SystemExit(f"GraphHosts: {error}")
