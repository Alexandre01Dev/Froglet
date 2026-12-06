#!/usr/bin/env python3
"""The examples of frog_memory's doc comments, as a page and as checked programs.

    python3 -I tools/examples.py                       # write docs/examples.md from the doc comments
    python3 -I tools/examples.py --check               # fail when docs/examples.md is not what the sources give
    python3 -I tools/examples.py --run FROG FOLDER     # run every example (and the README's) in FOLDER, an
                                                       # installed copy of the package, and compare what it prints

An example is a ```froglet block inside a `///` comment, right above the declaration it is for. It is a whole
program once the package's imports are put before it, and each `print(...)` line ends with a comment giving what
it prints; a line printed several times (in a loop) gives each output, separated by " | ":

    /// ```froglet
    /// var gov = Governor(1000);
    /// print(gov.thread);   // 1
    /// ```

frog publish runs ```froglet run blocks, but without the `ffi` capability these examples need, so the page shows
them as plain ```froglet blocks and --run (called by tools/test.sh) runs them instead.
"""
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = os.path.join(HERE, "frog_memory.flet")
PAGE = os.path.join(HERE, "docs", "examples.md")
IMPORTS = [
    "import frog_memory.{Governor, Node, Account, Event, EventKind, Pressure, Cost, Visibility};",
    "import frog_memory.{NodeStats, AccountStats, ProcessMemory, statusText, processMemory, currentThread};",
]

DOC = re.compile(r"^\s*/// ?(.*)$")
PRINT = re.compile(r"^\s*print\(.*\);?\s*// ?(.*)$")


def examples():
    """(line, title, code lines, expected output lines) for every example of the source."""
    lines = open(SOURCE, encoding="utf-8").read().split("\n")
    found = []
    index = 0
    while index < len(lines):
        match = DOC.match(lines[index])
        if not match or match.group(1).strip() != "```froglet":
            index += 1
            continue
        start = index
        code = []
        index += 1
        while index < len(lines) and DOC.match(lines[index]) and DOC.match(lines[index]).group(1).strip() != "```":
            code.append(DOC.match(lines[index]).group(1))
            index += 1
        index += 1
        after = index
        while after < len(lines) and DOC.match(lines[after]):
            after += 1
        declaration = lines[after].strip() if after < len(lines) else ""
        title = re.sub(r"^export ", "", declaration)
        if title.endswith("{"):  # the declaration is stripped: only the brace and the blanks before it go
            title = title[:-1].rstrip()
        if title.startswith("///") or not title or title.startswith("//"):
            title = "the module"
        expected = []
        for line in code:
            printed = PRINT.match(line)
            if printed:
                expected.extend(part.strip() for part in printed.group(1).split(" | "))
        found.append((start + 1, title, code, expected))
    return found


def readme_examples():
    """The ```froglet blocks of README.md, as (line, title, code, expected), run like the others."""
    lines = open(os.path.join(HERE, "README.md"), encoding="utf-8").read().split("\n")
    found = []
    index = 0
    while index < len(lines):
        if lines[index].strip() != "```froglet":
            index += 1
            continue
        start = index
        index += 1
        code = []
        while index < len(lines) and lines[index].strip() != "```":
            code.append(lines[index])
            index += 1
        expected = []
        for line in code:
            printed = PRINT.match(line)
            if printed:
                expected.extend(part.strip() for part in printed.group(1).split(" | "))
        found.append((start + 1, "README.md", [line for line in code if not line.startswith("import ")], expected))
    return found


def page():
    parts = ["# Examples of `frog_memory`, one per public declaration", "",
             "Every example of the package's doc comments, as a program: put the two imports below before it and run",
             "it with `frog run` in a project that added the package (they call the C library, so they need the `ffi`",
             "capability and do not run in the browser playground). `tools/test.sh` runs each one and compares what it",
             "prints with the output shown, so this page cannot drift from the code. It is written by",
             "`tools/examples.py` from the sources: change the doc comment, not this page.", "",
             "```froglet"] + IMPORTS + ["```", ""]
    for line, title, code, expected in examples():
        parts.append(f"## `{title}`")
        parts.append("")
        parts.append(f"<!-- frog_memory.flet:{line} -->")
        parts.append("```froglet")
        parts.extend(code)
        parts.append("```")
        parts.append("")
        parts.append("```output")
        parts.extend(expected)
        parts.append("```")
        parts.append("")
    return "\n".join(parts)


def run(frog, folder):
    failures = 0
    found = examples() + readme_examples()
    for number, (line, title, code, expected) in enumerate(found):
        path = os.path.join(folder, f"example_{number:03d}.flet")
        with open(path, "w", encoding="utf-8") as handle:
            handle.write("\n".join(IMPORTS + code) + "\n")
        result = subprocess.run([frog, "run", "--plain", os.path.basename(path)], cwd=folder, capture_output=True,
                                text=True, timeout=120)
        got = result.stdout.strip("\n").split("\n") if result.stdout.strip() else []
        if result.returncode != 0 or got != expected:
            failures += 1
            print(f"FAIL example of {title} (line {line})")
            print("  expected: " + " | ".join(expected))
            print("  got:      " + " | ".join(got))
            if result.stderr.strip():
                print("  " + result.stderr.strip().replace("\n", "\n  "))
        os.remove(path)
    print(f"{len(found) - failures} of {len(found)} examples (doc comments and README) print what they say")
    return failures == 0


def main():
    if len(sys.argv) > 1 and sys.argv[1] == "--run":
        sys.exit(0 if run(sys.argv[2], sys.argv[3]) else 1)
    text = page()
    if len(sys.argv) > 1 and sys.argv[1] == "--check":
        current = open(PAGE, encoding="utf-8").read() if os.path.exists(PAGE) else ""
        if current != text:
            sys.exit("docs/examples.md is not what the doc comments give: run tools/examples.py")
        return
    os.makedirs(os.path.dirname(PAGE), exist_ok=True)
    with open(PAGE, "w", encoding="utf-8") as handle:
        handle.write(text)
    print(f"{PAGE}: {len(examples())} examples")


if __name__ == "__main__":
    main()
