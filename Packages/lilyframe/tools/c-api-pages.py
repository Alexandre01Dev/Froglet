#!/usr/bin/env python3
"""Writes each LilyFrame package's docs/c-api.md from its raw module, the C API as frog bind bound it.

frog doc documents a package's Froglet declarations from their /// comments, but not the functions of an
`extern` block: this page is that part of the reference. For each function it gives the Froglet signature frog bind
wrote and the comment the C header puts above the declaration; then the constants, the handles, the rules of
bind.rules that changed frog bind's defaults, and what frog bind skipped and why.

    python3 -I Packages/lilyframe/tools/c-api-pages.py            # write the pages
    python3 -I Packages/lilyframe/tools/c-api-pages.py --check    # fail when a page is not what the sources give
"""
import os
import re
import sys

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PACKAGES = ["jsbridge", "compiler", "ui", "webview", "host", "cronet"]


def read(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def raw_module(folder, package):
    """The raw module's file name: it lives in <package>/, the folder an import of lilyframe.<package>.<module> reads."""
    names = [n for n in os.listdir(os.path.join(folder, package)) if n.endswith("_raw.flet")]
    if len(names) != 1:
        sys.exit(f"{folder}/{package}: expected one *_raw.flet, found {names}")
    return names[0]


def header_comment(header, name):
    """The /* */ or // comment right above the declaration of `name` in the header, as plain text."""
    lines = header.split("\n")
    pattern = re.compile(r"\b" + re.escape(name) + r"\s*\(")
    for i, line in enumerate(lines):
        stripped = line.strip()
        if not pattern.search(line) or stripped.startswith(("*", "/*", "//", "#")):
            continue
        # A declaration may span lines: its first line is the one that does not continue a previous declaration.
        start = i
        while start > 0 and lines[start - 1].rstrip().endswith(",") and not lines[start - 1].strip().startswith(("*", "/")):
            start -= 1
        j = start - 1
        if j < 0:
            return ""
        above = lines[j].rstrip()
        if above.endswith("*/"):
            block = []
            while j >= 0:
                block.insert(0, lines[j])
                if "/*" in lines[j]:
                    break
                j -= 1
            text = "\n".join(block)
            text = re.sub(r"^\s*/\*+\s?", "", text)
            text = re.sub(r"\s*\*+/\s*$", "", text)
            parts = [re.sub(r"^\s*\*\s?", "", l) for l in text.split("\n")]
            return " ".join(p.strip() for p in parts if p.strip())
        if above.strip().startswith("//"):
            block = []
            while j >= 0 and lines[j].strip().startswith("//"):
                block.insert(0, lines[j].strip().lstrip("/").strip())
                j -= 1
            return " ".join(b for b in block if b)
        return ""
    return ""


def page(package):
    folder = os.path.join(HERE, package)
    raw_name = raw_module(folder, package)
    raw = read(os.path.join(folder, package, raw_name))
    rules = read(os.path.join(folder, "bind.rules"))
    header_path = re.search(r"^header\s+(\S+)", rules, re.M).group(1)
    header = read(os.path.join(folder, header_path))
    library = re.search(r'extern\s+"([^"]+)"', raw).group(1)
    module = raw_name[: -len(".flet")]

    handles, constants, functions, skipped = [], [], [], []
    for line in raw.split("\n"):
        s = line.strip()
        m = re.match(r"handle (\w+) close (\w+)\s*//\s*(.*)", s)
        if m:
            handles.append(m.groups())
            continue
        m = re.match(r"const (\w+): (\w+) = (\S+)", s)
        if m:
            constants.append(m.groups())
            continue
        m = re.match(r"fun (\w+)\((.*)\)(?:: (.+))?$", s)
        if m:
            functions.append((m.group(1), s))
            continue
        m = re.match(r"// skipped: (.*)", s)
        if m:
            skipped.append(m.group(1))

    # The rules above frog bind's own section, grouped under the comment that explains them.
    own_rules = []  # (why, [rules])
    comment = []
    for line in rules.split("\n"):
        if line.startswith("# ─── frog bind's decisions"):
            break
        if line.startswith("#"):
            comment.append(line.lstrip("#").strip())
            continue
        if re.match(r"(param|handle|free|borrowed|owned|skip|rename|implementation|macro)\b", line):
            why = " ".join(c for c in comment if c)
            if own_rules and own_rules[-1][0] == why:
                own_rules[-1][1].append(line.strip())
            else:
                own_rules.append((why, [line.strip()]))
        if not line.strip():
            comment = []

    out = []
    out.append(f"# The C API: `{module}`")
    out.append("")
    out.append(f"`{package}/{raw_name}` is `{header_path}` as `frog bind` bound it: {len(functions)} functions of the library "
               f"`{library}`, Froglet's names and types for C's. The package's own module wraps them; this page is "
               "for what it does not wrap yet. Import it beside the package's module:")
    out.append("")
    out.append("```froglet")
    out.append(f"import lilyframe.{package}.{module}.*;")
    out.append("```")
    out.append("")
    out.append("Every function here takes and gives what C does: statuses as numbers, handles that must be freed, "
               "buffers passed with their size. The comment under each one is the C header's. This page is written "
               "by `tools/c-api-pages.py` from the raw module and the header: change those, not this page.")
    out.append("")
    if own_rules:
        out.append("## Rules applied")
        out.append("")
        out.append("Where `bind.rules` overrides what `frog bind` would do on its own:")
        out.append("")
        for why, group in own_rules:
            out.append("```")
            out.extend(group)
            out.append("```")
            out.append("")
            if why:
                out.append(why)
                out.append("")
    out.append("## Functions")
    out.append("")
    for name, signature in sorted(functions):
        out.append(f"### `{name}`")
        out.append("")
        out.append("```froglet")
        out.append(signature)
        out.append("```")
        out.append("")
        text = header_comment(header, name)
        if text:
            out.append(text)
            out.append("")
    if handles:
        out.append("## Handles")
        out.append("")
        out.append("| Handle | C type | Freed by |")
        out.append("|---|---|---|")
        for name, close, ctype in handles:
            out.append(f"| `{name}` | `{ctype}` | `{close}` |")
        out.append("")
    if constants:
        out.append("## Constants")
        out.append("")
        out.append("| Name | Type | Value |")
        out.append("|---|---|---|")
        for name, ctype, value in sorted(constants):
            out.append(f"| `{name}` | `{ctype}` | `{value}` |")
        out.append("")
    if skipped:
        out.append("## Not bound")
        out.append("")
        out.append("What `frog bind` could not bind yet, and why:")
        out.append("")
        for line in skipped:
            out.append(f"- {line}")
        out.append("")
    return "\n".join(out)


def main():
    check = "--check" in sys.argv[1:]
    stale = []
    for package in PACKAGES:
        path = os.path.join(HERE, package, "docs", "03-c-api.md")
        text = page(package)
        if check:
            if not os.path.exists(path) or read(path) != text:
                stale.append(path)
        else:
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8", newline="\n") as f:
                f.write(text)
    if stale:
        sys.exit("not what the sources give (run tools/c-api-pages.py): " + ", ".join(stale))


if __name__ == "__main__":
    main()
