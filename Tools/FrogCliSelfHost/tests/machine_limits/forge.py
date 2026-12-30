"""Writes bytecode no compiler of Froglet writes, from a compiled guest.flet, for MachineLimits.sh:

    forge.py <guest.fletbc> <output folder>

Each file is the guest with the body of its function `forged` replaced: the first instruction jumps to the end of the
code, where the new body is added. The names and constants it needs are added to their tables.
"""
import os
import sys

OPS = {"LoadConstant": 0, "LoadLocal": 3, "StoreLocal": 4, "CheckType": 13, "TypeIs": 14, "Duplicate": 16, "Add": 17,
       "Jump": 31, "JumpIfFalse": 32, "CallFlet": 33, "CallNativeMethod": 55, "CreateList": 41, "GetIndex": 43,
       "EnterTry": 50, "LeaveTry": 51, "Throw": 53, "Return": 56, "Pop": 57, "Halt": 58, "CallNative": 35}


class Reader:
    def __init__(self, data, at=0):
        self.data, self.at = data, at

    def unsigned(self):
        value = shift = 0
        while True:
            byte = self.data[self.at]
            self.at += 1
            value |= (byte & 127) << shift
            shift += 7
            if byte < 128:
                return value

    def signed(self):
        raw = self.unsigned()
        return raw >> 1 ^ -(raw & 1)


def unsigned(value):
    out = bytearray()
    while True:
        out.append(value & 127 | (128 if value > 127 else 0))
        value >>= 7
        if value == 0:
            return bytes(out)


def signed(value):
    return unsigned(value << 1 if value >= 0 else (-value << 1) - 1)


class Module:
    def __init__(self, data):
        self.header = data[:12]
        self.sections = []
        reader = Reader(data, 12)
        while reader.at < len(data):
            tag = data[reader.at]
            reader.at += 1
            size = reader.unsigned()
            self.sections.append([tag, data[reader.at:reader.at + size]])
            reader.at += size
        strings = Reader(self.section(1))
        self.strings = []
        for _ in range(strings.unsigned()):
            size = strings.unsigned()
            self.strings.append(strings.data[strings.at:strings.at + size])
            strings.at += size
        constants = Reader(self.section(4))
        self.constant_count = constants.unsigned()
        self.constants = self.section(4)[constants.at:]
        code = Reader(self.section(5))
        self.code = [[code.unsigned(), code.signed(), code.signed(), code.unsigned(), code.unsigned(), code.unsigned()]
                     for _ in range(code.unsigned())]
        functions = Reader(self.section(7))
        functions.unsigned()
        # Only the functions without parameters, which the guest's are: name, entry, parameters...
        self.functions = functions

    def section(self, tag):
        return next(data for name, data in self.sections if name == tag)

    def entry(self, name):
        """The entry of the exported function `name`, by the bytes its record starts with."""
        prefix = unsigned(self.strings.index(name.encode()))
        data = self.section(7)
        at = 0
        while True:
            at = data.index(prefix, at)
            reader = Reader(data, at + len(prefix))
            entry, parameters = reader.unsigned(), reader.unsigned()
            if parameters == 0 and 0 < entry < len(self.code):
                return entry
            at += 1

    def string(self, text):
        self.strings.append(text.encode())
        self.constants += b"\x05" + unsigned(len(self.strings) - 1)
        return self.count()

    def number(self, value):
        self.constants += b"\x03" + signed(value)
        return self.count()

    def truth(self, value):
        self.constants += b"\x02" if value else b"\x01"
        return self.count()

    def count(self):
        self.constant_count += 1
        return self.constant_count - 1

    def body(self, build):
        """Replaces forged's code by build(at): a list of (op, operand, operand2), `at` being where it will stand."""
        entry = self.entry("forged")
        at = len(self.code)
        place = self.code[entry][3:]
        self.code[entry] = [OPS["Jump"], at, 0] + place
        for op, operand, operand2 in build(at):
            self.code.append([OPS[op], operand, operand2] + place)

    def bytes(self):
        strings = unsigned(len(self.strings)) + b"".join(unsigned(len(text)) + text for text in self.strings)
        code = bytearray(unsigned(len(self.code)))
        for op, operand, operand2, source, start, length in self.code:
            code += unsigned(op) + signed(operand) + signed(operand2) + unsigned(source) + unsigned(start) + unsigned(length)
        out = bytearray(self.header)
        for tag, data in self.sections:
            data = {1: strings, 4: unsigned(self.constant_count) + self.constants, 5: bytes(code)}.get(tag, data)
            out += bytes([tag]) + unsigned(len(data)) + data
        return bytes(out)


def forge(data):
    """name -> the module's bytes."""
    files = {}

    def case(name, build, prepare=lambda module: None):
        module = Module(data)
        given = prepare(module)
        module.body(lambda at: build(at, given))
        files[name] = module.bytes()

    case("loop-closed-by-its-test", lambda at, no: [("LoadConstant", no, 0), ("JumpIfFalse", at, 0), ("Halt", 0, 0)],
         lambda module: module.truth(False))
    case("loop-through-a-catch", lambda at, any_: [("EnterTry", at, any_), ("LoadConstant", any_, 0), ("Throw", 0, 0)],
         lambda module: module.string("Any"))
    case("stack-without-end", lambda at, one: [("LoadConstant", one, 0), ("Jump", at, 0)], lambda module: module.number(1))
    case("long-turn", lambda at, one: [("LoadConstant", one, 0), ("Pop", 0, 0)] * 100000 + [("Jump", at, 0)],
         lambda module: module.number(1))
    # Called in a loop by the guest's callForged.
    case("long-call", lambda at, one: [("LoadConstant", one, 0), ("Pop", 0, 0)] * 100000 + [("LoadConstant", one, 0), ("Return", 0, 0)],
         lambda module: module.number(1))
    case("jump-out", lambda at, _: [("Jump", 1 << 30, 0)])
    case("jump-below", lambda at, _: [("Jump", -7, 0)])
    case("no-end", lambda at, one: [("LoadConstant", one, 0)], lambda module: module.number(1))
    case("empty-stack", lambda at, _: [("Pop", 0, 0), ("Add", 0, 0), ("Return", 0, 0)])
    case("no-such-constant", lambda at, _: [("LoadConstant", 1 << 30, 0), ("Return", 0, 0)])
    case("no-such-local", lambda at, _: [("LoadLocal", 1 << 30, 0), ("Return", 0, 0)])
    case("no-such-function", lambda at, _: [("CallFlet", 1 << 30, 0), ("Return", 0, 0)])
    case("minus-one-argument", lambda at, _: [("CallFlet", 0, -1), ("Return", 0, 0)])
    case("list-of-nothing", lambda at, _: [("CreateList", 1 << 30, 0), ("Return", 0, 0)])
    case("list-of-less", lambda at, _: [("CreateList", -1, 0), ("Return", 0, 0)])
    case("native-below", lambda at, one: [("LoadConstant", one, 0), ("CallNativeMethod", one, 1 << 30), ("Return", 0, 0)],
         lambda module: module.string("length"))
    case("caught-nothing", lambda at, _: [("LeaveTry", 0, 0), ("Throw", 0, 0)])

    def of_type(name):
        def build(at, given):
            value, type_name = given
            return [("LoadConstant", value, 0), ("CheckType", type_name, 0), ("Return", 0, 0)]
        return build, lambda module: (module.number(1), module.string(name))

    case("type-of-many-marks", *of_type("Int" + "?" * 200000))
    case("type-in-types", *of_type("Result<" * 50000 + "Int" + ", Error>" * 50000))
    case("type-of-functions", *of_type("fun(" * 50000 + "Int" + "): Int" * 50000))
    case("type-of-brackets", *of_type("List<" * 100000 + "Int" + ">" * 100000))
    return files


if __name__ == "__main__":
    with open(sys.argv[1], "rb") as file:
        good = file.read()
    assert Module(good).bytes() == good, "the format changed: forge.py reads another one"
    os.makedirs(sys.argv[2], exist_ok=True)
    for name, data in forge(good).items():
        with open(os.path.join(sys.argv[2], name + ".fletbc"), "wb") as file:
            file.write(data)
