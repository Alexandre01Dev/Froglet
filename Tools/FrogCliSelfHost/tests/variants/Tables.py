"""What a module's tables say of its enums, read from LLVM text: fl_tables, as fletllvm_mod_load reads it.

    Tables.py <file.ll or folder of units>...      each variant: its arity, and whether the layouts give it too

Every construction in the code (fletllvm_new_variant, fletllvm_make_enum) is compared with that arity.
Only the unoptimized spellings emitted by FullEmitter are supported. Refuse missing
or ambiguous tables, unknown constructors, unresolved loads and out-of-range IDs.
"""
from pathlib import Path
import re
import sys


class Reader:
    def __init__(self, data):
        self.data, self.at = data, 0

    def next(self, at=None):
        here = self.at if at is None else at
        value = shift = 0
        while True:
            byte = self.data[here]
            here += 1
            value |= (byte & 127) << shift
            shift += 7
            if byte < 128:
                break
        if at is None:
            self.at = here
            return value
        return value, here

    def signed(self):
        value = self.next()
        return value >> 1 ^ -(value & 1)

    def text(self):
        place = self.next()
        if place == 0:
            return None
        length, start = self.next(self.at if place == 1 else place - 2)
        if place == 1:
            self.at = start + length + 1
        return self.data[start:start + length].decode()


def unescape(text):
    out, at = bytearray(), 0
    raw = text.encode()
    while at < len(raw):
        if raw[at] == 92:
            out.append(int(raw[at + 1:at + 3], 16))
            at += 3
        else:
            out.append(raw[at])
            at += 1
    return bytes(out)


def enums(data):
    """The enums, each (name, [(variant, arity)]), and the arities that the layouts give: None without layouts."""
    r = Reader(data)
    globals_, constants, functions, classes, count, records, natives = (r.next() for _ in range(7))
    for _ in range(natives):
        r.text()
    for _ in range(constants):
        kind = r.next()
        if kind == 3:
            r.signed()
        elif kind in (4, 6):
            r.at += 8
        elif kind == 5:
            r.text()
        if kind in (6, 7):
            r.next()
    for _ in range(functions):
        r.text(), r.next(), r.next()
    fields_of = []
    for _ in range(classes):
        r.next(), r.text(), r.signed(), r.next()
        fields, methods, assignable = r.next(), r.next(), r.next()
        fields_of.append(fields)
        for _ in range(fields):
            r.text()
            kind = r.next()
            if kind == 3:
                r.signed()
            elif kind == 4:
                r.at += 8
            elif kind == 5:
                r.text()
            elif kind >= 100:
                r.next()
        for _ in range(methods):
            r.text(), r.signed(), r.next()
        for _ in range(assignable):
            r.text()
    found = []
    for _ in range(count):
        r.next()
        name = r.text()
        found.append((name, [(r.text(), r.next()) for _ in range(r.next())]))
    for _ in range(records):
        r.next(), r.text()
        fields = r.next()
        fields_of.append(fields)
        r.text()
        for _ in range(fields):
            r.text(), r.text()
    for _ in range(records):
        if r.next() != 0:
            for _ in range(r.next()):
                r.next(), r.next(), r.signed()
    for _ in range(r.next()):
        r.next()
    words = [r.next() for _ in range(r.next())]
    if not words:
        return found, None
    at, placed = sum(fields_of), []
    for _, variants in found:
        placed.append(words[at:at + len(variants)])
        at += len(variants)
        at += 1 + words[at]
    if at != len(words):
        raise ValueError(f"invalid layout length: read {at} out of {len(words)}")
    return found, placed


TABLE = r"@flet_refs_[\w.$-]+"
TEMP = r"%t\d+"
ASSIGN = re.compile(rf"({TEMP}) = ")
SLOT = re.compile(rf"({TEMP}) = getelementptr inbounds i32, ptr ({TABLE}), i64 (\d+)")
LOAD = re.compile(rf"({TEMP}) = load i32, ptr ({TEMP}), !invariant.load !2")
NEW = re.compile(rf"{TEMP} = call i64 @fletllvm_new_variant\(ptr %mod, i32 ({TEMP}|\d+), i32 (\d+), i32 (\d+), ptr %status\)")
MAKE = re.compile(rf"call void @fletllvm_make_enum\(ptr %mod, i32 ({TEMP}|\d+), i32 (\d+), ptr [^,]+, i32 (\d+), ptr %tmp, ptr %status\)")


def references(texts):
    """The initialization unit defines all the unit tables, including the top level."""
    refs = {}
    sizes = {}
    for text in texts:
        for line in text.splitlines():
            if not line.startswith("@flet_refs_"):
                continue
            match = re.fullmatch(rf"({TABLE}) = (external )?constant \[(\d+) x i32\](.*)", line)
            if not match:
                raise ValueError(f"unknown unit table: {line[:120]}")
            name, external, length, values = match.groups()
            size = int(length)
            if sizes.setdefault(name, size) != size:
                raise ValueError(f"conflicting lengths for {name}")
            if external and not values:
                continue
            if external or name in refs or not re.fullmatch(r" \[i32 -?\d+(?:, i32 -?\d+)*\]", values):
                raise ValueError(f"invalid or duplicate unit table {name}")
            refs[name] = [int(n) for n in re.findall(r"i32 (-?\d+)", values)]
            if len(refs[name]) != size:
                raise ValueError(f"wrong item count for {name}")
    if sizes.keys() != refs.keys():
        raise ValueError(f"missing unit tables: {sorted(sizes.keys() - refs.keys())}")
    return refs


def built(text, refs, found):
    """Resolve the writer's slot and invariant load in the same function as the call."""
    slots, loads = {}, {}
    seen = set()
    inside = False
    for line in text.splitlines():
        row = line.strip()
        if row.startswith("define ") or row == "}":
            inside = row != "}"
            slots.clear()
            loads.clear()
            seen.clear()
            continue
        if row.startswith(("declare ", ";")):
            continue
        if inside and (assignment := ASSIGN.match(row)):
            if assignment[1] in seen:
                raise ValueError(f"duplicate temporary: {row}")
            seen.add(assignment[1])
        if inside and (slot := SLOT.fullmatch(row)):
            slots[slot[1]] = (slot[2], int(slot[3]))
        elif inside and (load := LOAD.fullmatch(row)) and load[2] in slots:
            loads[load[1]] = slots[load[2]]
        elif "@fletllvm_new_variant" in row or "@fletllvm_make_enum" in row:
            call = NEW.fullmatch(row) or MAKE.fullmatch(row)
            if not inside or not call:
                raise ValueError(f"unknown enum construction: {row}")
            operand, variant, count = call.groups()
            indirect = operand.startswith("%")
            if indirect:
                if operand not in loads:
                    raise ValueError(f"unresolved enum operand: {row}")
                name, index = loads[operand]
                if index >= len(refs.get(name, ())):
                    raise ValueError(f"unknown slot {name}[{index}]")
                enum = refs[name][index]
            else:
                enum = int(operand)
            if not 0 <= enum < len(found) or int(variant) >= len(found[enum][1]):
                raise ValueError(f"unknown enum or variant: {enum}.{variant}")
            yield enum, int(variant), int(count), indirect


def main(paths):
    files = [f for p in map(Path, paths) for f in (sorted(p.glob("*.ll")) if p.is_dir() else [p])]
    texts = [f.read_text() for f in files]
    tables = [m[1] for t in texts for m in re.finditer(r'^@fl_tables = .*? c"(.*)"$', t, re.M)]
    if len(tables) != 1:
        print(f"{len(tables)} tables in {len(files)} files")
        return 1
    found, placed = enums(unescape(tables[0]))
    refs = references(texts)
    made, bad, resolved = {}, 0, 0
    for text in texts:
        for e, v, n, indirect in built(text, refs, found):
            made.setdefault((e, v), set()).add(n)
            resolved += indirect
    for e, (name, variants) in enumerate(found):
        for v, (variant, arity) in enumerate(variants):
            counts = made.get((e, v), set())
            wrong = counts - {arity} or placed is not None and placed[e][v] != arity
            bad += bool(wrong)
            print(f"{e:3} {name}.{variant}: arity {arity}, layouts {'absent' if placed is None else placed[e][v]}, "
                  f"built with {sorted(counts) or '-'}{'  DISAGREES' if wrong else ''}")
    print(f"{len(files)} files, {resolved} constructions by a unit's own table, {bad} disagree")
    return 1 if bad else 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except (ValueError, IndexError) as error:
        sys.exit(f"FAIL: {error}")
