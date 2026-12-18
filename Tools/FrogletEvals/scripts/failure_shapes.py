"""Counts, per diagnostic code, the shape of the line a stored failure's first diagnostic points at.

    failure_shapes.py --cases <folder> [--codes FLET1101,FLET1106] [--context]

The rules of the compiler's messages are worth what the failures they were written from are worth
(`reports/P3.4-heldout.md`). This gives a rule writer the real failures without the answers: `--cases` is a
folder written by `stored_failures_cases.py` (`<code>-<nn>/failing.flet` and `today.txt`); for each case the
script reads the position of the first diagnostic in `today.txt` (`--> candidate.flet:<line>:<column>`), takes
that line of `failing.flet`, and replaces what belongs to the answer:

    a name that is not in the list below   ID
    a number                               NUM
    a string or a character literal        STR
    a comment                              (dropped)

Kept as written: punctuation, Froglet's keywords and built-in types, the names of the standard packages, and
the keywords, types and built-ins of other languages that a habit brings (WORDS). `<<` marks where the
diagnostic's column falls. `--context` adds the shape of the line before, after `|`.

It prints, per code, each shape with the number of cases that have it, the most frequent first. Shapes and
counts only: no name chosen by the model, no literal, no message. No model is called.

Standard library only. Exit code 2 when a request is refused (the message says why).
"""

import argparse
import os
import re
import sys

POSITION = re.compile(r"-->\s*candidate\.flet:(\d+):(\d+)")
CASE_ID = re.compile(r"^(FLET\d{4})-(\d{2})$")
TOKEN = re.compile(r"""
      (?P<comment>//.*|\#.*)
    | (?P<string>"(?:\\.|[^"\\])*"?|'(?:\\.|[^'\\])*'?|`[^`]*`?)
    | (?P<number>\d[\d_]*(?:\.\d+)?(?:[eE][+-]?\d+)?[A-Za-z]*)
    | (?P<name>[A-Za-z_][A-Za-z_0-9]*)
    | (?P<space>\s+)
    | (?P<other>.)
""", re.VERBOSE)

WORDS = frozenset("""
    fun fn func def function lambda var val let const mut final static public private protected internal open
    override abstract data sealed class interface struct enum object companion trait impl extends implements
    import include from as package module export use using namespace return if else elif for foreach while do
    loop in of until step downTo match when switch case default break continue pass try catch except finally
    throw throws raise new delete del async await suspend defer go yield init constructor get set is not and or
    typeof instanceof where with pool together readonly internal api extern test
    Int Float String Bool Void Any List Map Set Error Result Future Optional Byte SortedMap SortedSet
    PriorityQueue Deque Queue Stack Pair
    int long short double float boolean bool string str char byte void unit Unit Integer Long Double Boolean
    Number number Char Array ArrayList LinkedList HashMap HashSet TreeMap MutableList MutableMap MutableSet Vec
    Option Some None Ok Err dict list tuple object Object Exception RuntimeException Nothing Never undefined
    null nil true false True False self this it super
    print println printf console log len range listOf mutableListOf mapOf mutableMapOf setOf emptyList arrayOf
    toString parseInt Math System out main
    std math strings text collections io fs json time parallel actors streams sync store memory platform
    workers plugins dom ui http random regex
""".split())


class Refused(Exception):
    """A request that cannot be done; the message says why."""


def shape(line, column=None):
    """The line with the answer's own names and literals replaced; `<<` before the token at `column` (1-based)."""
    parts, marked = [], column is None
    for match in TOKEN.finditer(line):
        kind = match.lastgroup
        if kind in ("space", "comment"):
            continue
        if not marked and match.end() >= column:
            parts.append("<<")
            marked = True
        text = match.group()
        parts.append("STR" if kind == "string" else "NUM" if kind == "number" else
                     (text if text in WORDS else "ID") if kind == "name" else text)
    if not marked:
        parts.append("<<")
    return " ".join(parts)


def case_shape(folder, context=False):
    """The shape of one case, or None when today.txt names no position in the answer."""
    with open(os.path.join(folder, "today.txt"), encoding="utf-8", errors="replace") as file:
        found = POSITION.search(file.read())
    if not found:
        return None
    with open(os.path.join(folder, "failing.flet"), encoding="utf-8", errors="replace") as file:
        lines = file.read().replace("\r\n", "\n").replace("\r", "\n").split("\n")
    number, column = int(found.group(1)), int(found.group(2))
    if not 1 <= number <= len(lines):
        return None
    text = shape(lines[number - 1], column)
    if context:
        before = next((line for line in reversed(lines[:number - 1]) if line.strip()), "")
        text += "   |   " + shape(before)
    return text


def count_shapes(cases, codes=None, context=False):
    """{code: {shape: count}} and the number of cases with no position."""
    if not os.path.isdir(cases):
        raise Refused(f"'{cases}' is not a folder of cases.")
    counts, unplaced = {}, 0
    for name in sorted(os.listdir(cases)):
        match = CASE_ID.match(name)
        folder = os.path.join(cases, name)
        if not match or not os.path.isdir(folder) or (codes and match.group(1) not in codes):
            continue
        found = case_shape(folder, context)
        if found is None:
            unplaced += 1
            continue
        per_code = counts.setdefault(match.group(1), {})
        per_code[found] = per_code.get(found, 0) + 1
    if not counts and not unplaced:
        raise Refused(f"'{cases}' holds no case of the codes asked for.")
    return counts, unplaced


def main(argv=None):
    parser = argparse.ArgumentParser(description="Shapes of the lines stored failures stop on, per code.")
    parser.add_argument("--cases", required=True)
    parser.add_argument("--codes", default="", help="comma-separated codes; all when omitted")
    parser.add_argument("--context", action="store_true", help="add the shape of the line before")
    options = parser.parse_args(argv)
    codes = {code.strip() for code in options.codes.split(",") if code.strip()}
    try:
        counts, unplaced = count_shapes(options.cases, codes, options.context)
    except Refused as refused:
        print(f"failure_shapes: {refused}", file=sys.stderr)
        return 2
    for code in sorted(counts, key=lambda item: (-sum(counts[item].values()), item)):
        shapes = counts[code]
        print(f"{code}: {sum(shapes.values())} cases, {len(shapes)} shapes")
        for text in sorted(shapes, key=lambda item: (-shapes[item], item)):
            print(f"  {shapes[text]:3d}  {text}")
    if unplaced:
        print(f"{unplaced} cases with no position in the answer")
    return 0


if __name__ == "__main__":
    sys.exit(main())
