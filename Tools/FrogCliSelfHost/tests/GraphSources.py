"""The runtime sources that the graph and library adapters were read against are those of the tree.

frog compares the length and the mark of five files of Froglet/Native (auditedMemorySource, librarySources). When one differs, it
builds right programs, without the adapters and without a word. This says so first, and what to write once the change is read:
private fields, world setup, release and trimming.
"""
from pathlib import Path
import re


ROOT = Path(__file__).resolve().parents[3]
PLACES = {
    "NativeToolchain.flet": ("froglet-rt.c", "froglet-rt.h", "froglet-rt-mem.h"),
    "LibBuild.flet": ("froglet-rt-lib.h", "froglet-rt-text.h"),
}


def mark(text):
    """textTag of BuildCache.flet."""
    a, b = 7, 11
    data = text.encode("utf-16-le")
    for i in range(0, len(data), 2):
        code = data[i] | data[i + 1] << 8
        a, b = (a * 31 + code) % 2147483647, (b * 131 + code) % 2147483629
    return f"{a:08x}{b:08x}"


def stale(places, sources):
    """What the compiler has recorded of each file, against its text."""
    wrong = []
    for place, names in PLACES.items():
        for name in names:
            found = re.findall(r'(?:name|file) == "' + re.escape(name) + r'"\)?\s*(?:&&|\{ return) text\.utf8Length == (\d+) && textTag\(text\) == "(\w+)"',
                               places[place])
            text = sources[name]
            now = (str(len(text.encode())), mark(text))
            if found != [now]:
                wrong.append(f"{place}: {name} is recorded as {found}, and is now {now}")
    return wrong


def check():
    places = {place: (ROOT / "Tools/FrogCliSelfHost/src/Cli" / place).read_text() for place in PLACES}
    sources = {name: (ROOT / "Froglet/Native" / name).read_bytes().replace(b"\r\n", b"\n").decode()
               for names in PLACES.values() for name in names}
    wrong = stale(places, sources)
    if wrong:
        raise SystemExit("FAIL the runtime changed since the graph adapters were read against it. Read the change, then record it:\n  "
                         + "\n  ".join(wrong))
    for name in sources:
        for changed in (sources[name] + " ", sources[name].replace("a", "b", 1)):
            assert len(stale(places, {**sources, name: changed})) == 1, ("missed change", name)
    print(f"ok   {len(sources)} runtime sources are those the graph adapters were read against, {2 * len(sources)} changes detected")


if __name__ == "__main__":
    check()
