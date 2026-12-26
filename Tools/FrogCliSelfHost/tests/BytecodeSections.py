"""python3 BytecodeSections.py <native frog> <work folder> [reference frog]"""
import os
from pathlib import Path
import subprocess
import sys


def verify(data, body, names):
    assert data[:12] == bytes.fromhex("464c42430100020003000000")
    pos = 12

    def uint():
        nonlocal pos
        n = 0
        for i in range(10):
            b = data[pos]
            pos += 1
            n |= (b & 127) << (7 * i)
            if b < 128:
                assert i == 0 or b != 0, "noncanonical section or field length"
                return n
        raise ValueError("invalid integer")

    def text():
        nonlocal pos
        size = uint()
        pos += size
        return data[pos - size:pos].decode("utf-8")

    sections = {}
    while pos < len(data):
        tag = data[pos]
        pos += 1
        size = uint()
        assert tag not in sections
        sections[tag] = (pos, pos + size)
        pos += size
    assert pos == len(data)
    pos, end = sections[1]
    strings = [text() for _ in range(uint())]
    assert pos == end
    pos, end = sections[2]
    sources = [(strings[uint()], text()) for _ in range(uint())]
    assert pos == end and any(source == body for _, source in sources)
    pos, end = sections[5]
    count = uint()
    for _ in range(count):
        op, first, second, source, start, size = (uint() for _ in range(6))
        assert source < len(sources) and op < 128
    assert pos == end
    pos, end = sections[129]
    for _ in range(uint() * 4):
        uint()
    assignments = set()
    for _ in range(uint()):
        ip, source, line, name, kind, result = (uint() for _ in range(6))
        if kind == 0 and name:
            assignments.add(strings[name - 1])
    assert names <= assignments, (names, assignments)
    assert pos <= end
    return count, sections[5][1] - sections[5][0]


def main():
    frog, work = map(Path, sys.argv[1:3])
    work = work.resolve()
    work.mkdir(parents=True, exist_ok=True)
    source = work / "boundary.flet"
    env = dict(os.environ, FROG_NO_CACHE="1", FROG_REPO_ROOT=str(Path(__file__).resolve().parents[3]))
    tools = [frog.resolve()] + [Path(arg).resolve() for arg in sys.argv[3:]]
    for n in (0, 1, 12, 100, 800, 3000):
        body = 'print("🐸é");\n' + 'print("x");\n' * n
        names = set()
        if n == 100:
            body += """Int globalValue = 2;
fun compute(arg: Int?): Int {
    Int total = 0;
    if (arg != null) {
        Int first = arg;
        total = first;
    }
    if (total > 0) {
        Int second = total;
        total = second + 1;
    }
    var add = (x: Int) => x + total;
    return add(1);
}
globalValue = compute(globalValue);
print(globalValue);
"""
            names = {"globalValue", "first", "second", "total", "add"}
        source.write_bytes(body.encode("utf-8"))
        outputs = []
        for i, tool in enumerate(tools):
            path = work / f"{n}-{i}.fletbc"
            subprocess.run([tool, "build", "--no-cache", "--bytecode", source, "-o", path],
                           env=env, check=True, stdout=subprocess.DEVNULL)
            outputs.append(path.read_bytes())
        assert all(data == outputs[0] for data in outputs), n
        count, size = verify(outputs[0], body, names)
        print(f"ok   {count} instructions, {size} code bytes")


if __name__ == "__main__":
    main()
