#!/usr/bin/env python3
"""The Python side of the Froglet <-> Apache Fory XLang interoperability test.

    python3 peer.py write <dir>   writes <dir>/python/<case>.bin, one XLang message per case
    python3 peer.py read <dir>    decodes <dir>/froglet/<case>.bin and checks each value

Needs pyfory (the official Apache Fory Python library): python3 -m pip install pyfory
Every case prints PASS or FAIL with the bytes involved, so a failure says which side to look at.
"""

import dataclasses
import enum
import os
import sys

try:
    import pyfory
except ImportError:
    sys.exit("pyfory is not installed: python3 -m pip install pyfory")


@dataclasses.dataclass
class Point:
    x: float
    y: float
    label: str


@dataclasses.dataclass
class NumberedPoint:
    x: float
    y: float
    label: str


class Color(enum.Enum):
    Red = 0
    Green = 1
    Blue = 2


def make_fory():
    """An XLang Fory in schema-consistent mode without reference tracking, whatever this pyfory calls it."""
    attempts = (
        dict(xlang=True, ref=False, compatible=False),
        dict(xlang=True, ref=False),
        dict(xlang=True),
    )
    for options in attempts:
        try:
            return pyfory.Fory(**options)
        except TypeError:
            continue
    language = getattr(pyfory, "Language", None)
    return pyfory.Fory(language=language.XLANG, ref_tracking=False)


def register(fory, cls, namespace=None, typename=None, type_id=None):
    for method in ("register_type", "register"):
        function = getattr(fory, method, None)
        if function is None:
            continue
        if type_id is not None:
            return function(cls, type_id=type_id)
        return function(cls, namespace=namespace, typename=typename)
    raise RuntimeError("this pyfory has neither register_type nor register")


def named_fory():
    fory = make_fory()
    register(fory, Point, namespace="demo", typename="Point")
    register(fory, Color, namespace="demo", typename="Color")
    return fory


def numbered_fory():
    fory = make_fory()
    register(fory, NumberedPoint, type_id=100)
    return fory


# case -> (the Fory to use, the Python value)
CASES = {
    "int": ("named", 300),
    "negative": ("named", -9_000_000_000),
    "string": ("named", "grenouille \N{FROG FACE} é"),
    "float": ("named", 1.5),
    "bool": ("named", True),
    "list_of_strings": ("named", ["a", "bc", ""]),
    "map_of_ints": ("named", {"a": 1, "b": 2}),
    "bytes": ("named", b"\x00\x01\xff"),
    "point_named": ("named", Point(1.5, -2.0, "frog")),
    "color": ("named", Color.Blue),
    "point_by_id": ("numbered", NumberedPoint(0.25, 8.0, "id")),
}


def fory_for(kind):
    return named_fory() if kind == "named" else numbered_fory()


def same(expected, actual):
    if isinstance(expected, (bytes, bytearray)):
        return bytes(actual) == bytes(expected)
    if dataclasses.is_dataclass(expected):
        return dataclasses.asdict(expected) == dataclasses.asdict(actual)
    if isinstance(expected, list):
        return list(actual) == expected
    if isinstance(expected, dict):
        return dict(actual) == expected
    return actual == expected


def write(directory):
    target = os.path.join(directory, "python")
    os.makedirs(target, exist_ok=True)
    for case, (kind, value) in CASES.items():
        data = fory_for(kind).serialize(value)
        with open(os.path.join(target, case + ".bin"), "wb") as file:
            file.write(bytes(data))
        print(f"wrote python/{case}.bin  {bytes(data).hex()}")


def read(directory):
    source = os.path.join(directory, "froglet")
    failures = 0
    for name in sorted(os.listdir(source)):
        if not name.endswith(".bin"):
            continue
        case = name[:-4]
        kind, expected = CASES[case.split("@")[0]]
        with open(os.path.join(source, name), "rb") as file:
            data = file.read()
        try:
            actual = fory_for(kind).deserialize(data)
            ok = same(expected, actual)
            detail = repr(actual)
        except Exception as error:  # report every failure, keep going
            ok = False
            detail = f"{type(error).__name__}: {error}"
        failures += 0 if ok else 1
        print(f"{'PASS' if ok else 'FAIL'} froglet/{name}: {detail}  [{data.hex()}]")
    return failures


if __name__ == "__main__":
    if len(sys.argv) != 3 or sys.argv[1] not in ("write", "read"):
        sys.exit(__doc__)
    if sys.argv[1] == "write":
        write(sys.argv[2])
    else:
        sys.exit(1 if read(sys.argv[2]) else 0)
