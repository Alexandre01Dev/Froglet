#!/usr/bin/env python3
"""Turns the examples of the doc comments into a page of runnable, checked examples.

    python3 -I Packages/tools/doc-examples.py              # write each package's docs/examples.md
    python3 -I Packages/tools/doc-examples.py --check      # fail when a page is not what the sources give
    python3 -I Packages/tools/doc-examples.py --annotate   # copy filled outputs back into the doc comments

An example is a ```froglet block inside a `///` comment, right above the declaration it is for. It is a whole
program once the package's imports are put before it, and each `print(...);` line ends with a comment giving
what that line prints:

    /// ```froglet
    /// var writer = ByteWriter();
    /// writer.u16(258);
    /// print(writer.bytes);   // [2, 1]
    /// ```

The page this script writes holds every example as a ```froglet run block followed by its ```output block, so
`frog publish` runs each one and refuses the package when one prints something else (and frogpkg shows them
with a Run button). `Packages/run-tests.sh` calls --check, so a doc comment changed without its page fails.

To add an example without working its output out by hand: write it with bare `print(...);` lines, run this
script (the page gets a lone `?` as output), run `FILL=1 Packages/run-tests.sh none` (the `?` becomes what the
example printed), then `--annotate` writes those lines back into the doc comment. Read them: they are what the
code printed, which is only right if the code is.
"""
import os
import re
import sys

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# Source file -> the imports its examples run with. `run` False: the examples need a real folder and the `ffi`
# capability, so the page shows them without a Run button and the package's tests cover them instead.
SOURCES = {
    "byte_buffer/byte_buffer.flet": (True, [
        "import byte_buffer.{ByteWriter, ByteReader, adler32, floatParts, floatFromParts};"]),
    "lz4_block/lz4_block.flet": (True, [
        "import lz4_block.{compress, decompress, tryDecompress, errorText};"]),
    "block_storage/block_storage.flet": (True, [
        "import block_storage.{Storage, MemoryStorage, storageErrorText, validName};"]),
    "file_storage/file_storage.flet": (False, [
        "import file_storage.{FileStorage};"]),
    "append_log/append_log.flet": (True, [
        "import append_log.{AppendLog, LogOptions, BlockHeader, logErrorText, logError};",
        "import block_storage.{MemoryStorage};"]),
    "bounded_cache/bounded_cache.flet": (True, [
        "import bounded_cache.{BoundedCache, CacheOptions};",
        "import block_storage.{MemoryStorage};"]),
    "paged_list/paged_list.flet": (True, [
        "import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform, RangeLoad};",
        "import paged_list.codecs.{intCodec, intDelta};",
        "import block_storage.{MemoryStorage};"]),
    "paged_list/paged_list/codecs.flet": (True, [
        "import paged_list.{PagedList, PagedListOptions};",
        "import paged_list.codecs.{intCodec, floatCodec, bytesCodec, intDelta};",
        "import block_storage.{MemoryStorage};"]),
    "paged_list/paged_list/future.flet": (True, [
        "import paged_list.{PagedList, PagedListOptions};",
        "import paged_list.codecs.{intCodec};",
        "import paged_list.future.{loadRange, loadRangeThen};",
        "import block_storage.{MemoryStorage};"]),
    "paged_queue/paged_queue.flet": (True, [
        "import paged_queue.{PagedQueue};",
        "import paged_list.{PagedListOptions};",
        "import paged_list.codecs.{intCodec};",
        "import block_storage.{MemoryStorage};"]),
    "paged_map/paged_map.flet": (True, [
        "import paged_map.{PagedMap};",
        "import paged_list.{PagedListOptions};",
        "import paged_list.codecs.{intCodec};",
        "import block_storage.{MemoryStorage};"]),
}

PRINT = re.compile(r"^(\s*print\(.*\);)(?:\s*// ?(.*))?$")
DOC = re.compile(r"^\s*/// ?(.*)$")
OUTPUT = re.compile(r"<!-- (\S+):(\d+) -->\n```froglet run\n.*?```\n\n```output\n(.*?)\n```", re.S)


def examples_of(path):
    """(first line of the fence, code lines, title) for every example of a source file."""
    lines = open(os.path.join(HERE, path)).read().split("\n")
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
        title = declaration[:-1].rstrip() if declaration.endswith(("{", ";")) else declaration  # declaration is stripped
        title = re.sub(r"^export ", "", title)
        found.append((start + 1, code, title))
    return found


def page_of(package):
    parts = [f"# Examples of `{package}`, one per public declaration", "",
             "Every example of the package's doc comments, as a program you can run. `frog publish` runs each one",
             "and compares what it prints with the output shown, so this page cannot drift from the code. It is",
             "written by `Packages/tools/doc-examples.py` from the sources: change the doc comment, not this page.",
             ""]
    count = 0
    for path, (run, imports) in SOURCES.items():
        if not path.startswith(package + "/"):
            continue
        module = path[len(package) + 1:-len(".flet")].replace("/", ".")
        for line, code, title in examples_of(path):
            count += 1
            outputs = []
            known = True
            for text in code:
                match = PRINT.match(text)
                if match:
                    if match.group(2) is None:
                        known = False
                    else:
                        outputs.append(match.group(2))
            parts.append(f"## `{title}`")
            parts.append("")
            parts.append(f"<!-- {path}:{line} -->")
            parts.append("```froglet run" if run else "```froglet")
            parts.extend(imports)
            parts.append("")
            parts.extend(code)
            parts.append("```")
            parts.append("")
            if run:
                parts.append("```output")
                parts.extend(outputs if known else ["?"])
                parts.append("```")
                parts.append("")
    return "\n".join(parts), count


def annotate(package):
    """Writes the output lines of the package's page back onto the print lines of the doc comments."""
    page = open(os.path.join(HERE, package, "docs", "examples.md")).read()
    changed = 0
    by_file = {}
    for path, line, output in OUTPUT.findall(page):
        by_file.setdefault(path, []).append((int(line), output.split("\n")))
    for path, entries in by_file.items():
        lines = open(os.path.join(HERE, path)).read().split("\n")
        for line, outputs in entries:
            index = line
            prints = []
            while DOC.match(lines[index]).group(1).strip() != "```":
                if PRINT.match(DOC.match(lines[index]).group(1)):
                    prints.append(index)
                index += 1
            if outputs == ["?"]:
                continue
            if len(prints) != len(outputs):
                sys.exit(f"{path}:{line}: {len(prints)} print lines and {len(outputs)} lines of output")
            for at, output in zip(prints, outputs):
                prefix = lines[at][:lines[at].index("print(")]
                statement = PRINT.match(DOC.match(lines[at]).group(1)).group(1).strip()
                indent = DOC.match(lines[at]).group(1)
                indent = indent[:len(indent) - len(indent.lstrip())]
                new = f"{prefix.rstrip()} {indent}{statement}   // {output}"
                if new != lines[at]:
                    lines[at] = new
                    changed += 1
        open(os.path.join(HERE, path), "w").write("\n".join(lines))
    return changed


def main():
    mode = sys.argv[1] if len(sys.argv) > 1 else ""
    packages = sorted({path.split("/")[0] for path in SOURCES})
    stale = []
    for package in packages:
        if mode == "--annotate":
            print(f"{package}: {annotate(package)} lines annotated")
        text, count = page_of(package)
        target = os.path.join(HERE, package, "docs", "examples.md")
        current = open(target).read() if os.path.exists(target) else ""
        if mode == "--check":
            if current != text:
                stale.append(package)
        elif current != text:
            open(target, "w").write(text)
            print(f"{package}: docs/examples.md written, {count} examples")
    if stale:
        sys.exit("docs/examples.md is not what the doc comments give in: " + ", ".join(stale) +
                 "\nrun: python3 -I Packages/tools/doc-examples.py")


main()
