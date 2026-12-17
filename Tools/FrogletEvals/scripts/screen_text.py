"""Write the texts the screen trials give a model, from Tools/FrogletEvals/text/interfaces.md.

The text ties every rule to its source with a tag, `<!-- doc: path#anchor -->`. The tags are for
check_text.py, not for a model: they are more than a third of the file. This script writes, into
Tools/FrogletEvals/trials/screens/context/:

  interfaces.md         every line of the text, without the tags
  interfaces-screen.md  only what writing a .fletx screen needs when the task gives the .moss file:
                        where things go, markup, state, events, and how a style of the file is used

  py -I Tools/FrogletEvals/scripts/screen_text.py           writes both files
  py -I Tools/FrogletEvals/scripts/screen_text.py --check   exit 1 when a written file is not what the text gives

A line that the short text leaves out is named below by how it starts; a start that matches no line, or
several, is an error, so an edit of the text cannot silently change what the short text holds.
Standard library only.
"""

import argparse
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
EVALS = os.path.dirname(HERE)
SOURCE = os.path.join(EVALS, "text", "interfaces.md")
OUT = os.path.join(EVALS, "trials", "screens", "context")

TAG = re.compile(r"\s*<!--\s*doc:.*?-->\s*$")

# The sections of the text a screen needs whole, but for the lines of LEFT_OUT.
SCREEN_SECTIONS = ["Where things go", "Markup", "State", "Events"]
LEFT_OUT = [
    "- One source of styles per element",
    "- If a plain `.css` sheet cannot be avoided",
    "- `include \"app.moss\"` failing with FLET1280",
    "- `frog check` does not read `.fletx`",
    "- Shared state: `store",
    "- Silent: after changing a store's list in place",
]
# From the section about styles: how a style is used in markup, not how a .moss file is written.
STYLE_SECTION = "A style, as a recipe"
STYLE_HEADING = "## Using a style of the `.moss` file"
STYLE_KEPT = ["- A yes/no variant is a `Bool` argument", "- A choice is an enum named after the style"]


def read_source():
    with open(SOURCE, encoding="utf-8", newline="") as handle:
        text = handle.read()
    newline = "\r\n" if "\r\n" in text else "\n"
    return [TAG.sub("", line) for line in text.replace("\r\n", "\n").split("\n")], newline


def sections(lines):
    """The lines before the first `## ` heading, then each section as (title, its lines with the heading)."""
    head, found, current = [], [], None
    for line in lines:
        if line.startswith("## "):
            current = (line[3:].strip(), [line])
            found.append(current)
        elif current is None:
            head.append(line)
        else:
            current[1].append(line)
    return head, found


def one(lines, start):
    hits = [line for line in lines if line.startswith(start)]
    if len(hits) != 1:
        raise SystemExit(f"screen_text.py: {len(hits)} lines of interfaces.md start with {start!r}, expected 1")
    return hits[0]


def fenced(lines, language):
    """The one code block of that language, with its fences."""
    blocks, block = [], None
    for line in lines:
        if block is None and line.strip() == "```" + language:
            block = [line]
        elif block is not None:
            block.append(line)
            if line.strip() == "```":
                blocks.append(block)
                block = None
    if len(blocks) != 1:
        raise SystemExit(f"screen_text.py: {len(blocks)} blocks of {language} in the style section, expected 1")
    return blocks[0]


def screen_text(lines):
    head, found = sections(lines)
    by_title = {title: body for title, body in found}
    for title in SCREEN_SECTIONS + [STYLE_SECTION]:
        if title not in by_title:
            raise SystemExit(f"screen_text.py: interfaces.md has no section {title!r}")
    kept = [line for title in SCREEN_SECTIONS for line in by_title[title]]
    dropped = {one(kept, start) for start in LEFT_OUT}
    out = list(head)
    for title in SCREEN_SECTIONS:
        out.extend(line for line in by_title[title] if line not in dropped)
    style = by_title[STYLE_SECTION]
    out.append(STYLE_HEADING)
    out.append("")
    out.extend(fenced(style, "froglet"))
    out.append("")
    out.extend(one(style, start) for start in STYLE_KEPT)
    return out


def joined(lines, newline):
    text = "\n".join(lines).strip("\n")
    while "\n\n\n" in text:
        text = text.replace("\n\n\n", "\n\n")
    return (text + "\n").replace("\n", newline)


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--check", action="store_true", help="compare the written files, write nothing")
    args = parser.parse_args()
    lines, newline = read_source()
    wanted = {
        "interfaces.md": joined(lines, newline),
        "interfaces-screen.md": joined(screen_text(lines), newline),
    }
    stale = 0
    for name, text in wanted.items():
        path = os.path.join(OUT, name)
        if args.check:
            try:
                with open(path, encoding="utf-8", newline="") as handle:
                    same = handle.read() == text
            except OSError:
                same = False
            print(f"{'ok   ' if same else 'STALE'} {name}: {len(text)} characters, {text.count(newline)} lines")
            stale += 0 if same else 1
        else:
            os.makedirs(OUT, exist_ok=True)
            with open(path, "w", encoding="utf-8", newline="") as handle:
                handle.write(text)
            print(f"wrote {name}: {len(text)} characters, {text.count(newline)} lines")
    return 1 if stale else 0


if __name__ == "__main__":
    sys.exit(main())
