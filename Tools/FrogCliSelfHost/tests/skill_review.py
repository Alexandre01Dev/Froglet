#!/usr/bin/env python3
"""The parts of the frog's review of AI skills that no one writes by hand:

- src/Cli/SkillPatterns.flet: the rules and the look-alike letters, copied from Froglet.Packages/FrogAiRules.cs;
- the tables at the end of src/Cli/UnicodeForms.flet, from Unicode 16.0 (Python 3.14's unicodedata).

  python3 Tools/FrogCliSelfHost/tests/skill_review.py [--write]      without --write: exit 1 when a file is out of date
"""
import pathlib
import re
import sys
import unicodedata

root = pathlib.Path(__file__).resolve().parents[3]
cli = root / "Tools/FrogCliSelfHost/src/Cli"
MARK = "// Tables written by tests/skill_review.py.\n"
DIGITS = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz-_"
CATEGORIES = ("Lu Ll Lt Lm Lo Mn Mc Me Nd Nl No Pc Pd Ps Pe Pi Pf Po Sm Sc Sk So Zs Zl Zp Cc Cf Cs Co Cn").split()


def number(value):
    text = ""
    while value > 31:
        text += DIGITS[value % 32 + 32]
        value //= 32
    return text + DIGITS[value]


def signed(value):
    return number(value * 2 if value >= 0 else -value * 2 - 1)


def table(name, text):
    lines = ",\n".join('        "' + text[i:i + 120] + '"' for i in range(0, len(text), 120))
    return f"\nfun {name}(): List<String> {{\n    return [\n{lines}\n    ];\n}}\n"


def runs(kind_of, start, end):
    first = start
    while first < end:
        kind, last = kind_of(first), first
        while last + 1 < end and kind_of(last + 1) == kind:
            last += 1
        yield first, last, kind
        first = last + 1


def unicode_tables():
    assert unicodedata.unidata_version == "16.0.0", "Python 3.14 has Unicode 16.0, as .NET 10"
    canonical = compatible = classes = categories = right_to_left = ""
    at = first = second = 0
    c_at = c_first = 0
    for point in range(0x110000):
        # The syllables of Hangul are taken apart by rule.
        written = "" if 0xAC00 <= point < 0xE000 else unicodedata.decomposition(chr(point))
        if written.startswith("<"):
            parts = [ord(part) for part in unicodedata.normalize("NFKD", chr(point))]
            compatible += number(point - c_at) + number(len(parts)) + signed(parts[0] - c_first)
            compatible += "".join(signed(b - a) for a, b in zip(parts, parts[1:]))
            c_at, c_first = point, parts[0]
        elif written:
            parts = [int(part, 16) for part in written.split()]
            composes = unicodedata.normalize("NFC", chr(point)) == chr(point)
            canonical += number(point - at) + number((len(parts) - 1) * 2 + composes) + signed(parts[0] - first)
            at, first = point, parts[0]
            if len(parts) == 2:
                canonical += signed(parts[1] - second)
                second = parts[1]
    at = 0
    for first, last, kind in runs(lambda p: unicodedata.combining(chr(p)), 0, 0x110000):
        if kind:
            classes += number(first - at) + number(last - first) + number(kind)
            at = last
    for first, last, kind in runs(lambda p: unicodedata.category(chr(p)), 0x10000, 0x110000):
        categories += number(last - first) + number(CATEGORIES.index(kind))
    at = 0
    for first, last, kind in runs(lambda p: unicodedata.bidirectional(chr(p)) in ("R", "AL"), 0, 0x110000):
        if kind:
            right_to_left += number(first - at) + number(last - first)
            at = last
    return (table("canonicalTable", canonical) + table("compatibleTable", compatible) + table("classTable", classes) +
            table("categoryTable", categories) + table("rightToLeftTable", right_to_left))[1:]


def literal(text):
    return '"' + text.replace("\\", "\\\\").replace('"', '\\"').replace("$", "\\$") + '"'


def verbatim(code):
    """The pieces of a C# expression of verbatim strings joined with +; none for null."""
    return [piece.replace('""', '"') for piece in re.findall(r'@"((?:[^"]|"")*)"', code)]


def joined(pieces, indent):
    return (" +\n" + indent).join(literal(piece) for piece in pieces) if pieces else '""'


def patterns():
    source = (root / "Froglet.Packages/FrogAiRules.cs").read_text(encoding="utf-8")
    body = source[source.index("private static readonly Rule[] Rules ="):source.index("private static readonly HashSet<string> StrongCodes")]
    rules = []
    for entry in re.split(r'\n        new\("', body)[1:]:
        code = entry[:6]
        severity = re.match(r'FAI\d{3}", FrogAiSeverity\.(\w+),', entry).group(1)
        why = re.search(r'\n            "((?:[^"\\]|\\.)*)",', entry).group(1)
        made = re.search(r'\n            W\((.*)\),\n            (null|W\((.*)\)\s*)\),\n', entry, re.S)
        rules.append((code, severity == "Refused", why, verbatim(made.group(1)), verbatim(made.group(3) or "")))
    assert len(rules) == source.count('new("FAI0'), "a rule of FrogAiRules.cs is not read"
    strong = re.search(r'StrongCodes = \[(.*?)\];', source).group(1)
    tables = {name: re.findall(r'"([^"]*)"', re.search(name + r' = Table\((.*?)\);', source, re.S).group(1)) for name in ("UpperConfusables", "LowerConfusables")}
    lines = [
        "// The rules of the review of AI skills and the letters that look like Latin ones: Froglet.Packages/FrogAiRules.cs's own.",
        "// Written by tests/skill_review.py --write, not by hand.",
        "",
        "/// `word` is looked for in the words of the text, `collapsed` in its letters and digits alone; empty for none.",
        "export class SkillRule {",
        "    var code: String;",
        "    var refused: Bool;",
        "    var why: String;",
        "    var word: String;",
        "    var collapsed: String;",
        "",
        "    init(code: String, refused: Bool, why: String, word: String, collapsed: String) {",
        "        this.code = code;",
        "        this.refused = refused;",
        "        this.why = why;",
        "        this.word = word;",
        "        this.collapsed = collapsed;",
        "    }",
        "}",
        "",
        "export fun skillRules(): List<SkillRule> {",
        "    return [",
    ]
    for index, (code, refused, why, word, collapsed) in enumerate(rules):
        assert "\\" not in why and word, code
        lines.append(f'        SkillRule("{code}", {str(refused).lower()}, {literal(why)},')
        lines.append(f"            {joined(word, '            ')},")
        lines.append(f"            {joined(collapsed, '            ')}){',' if index + 1 < len(rules) else ''}")
    lines += [
        "    ];",
        "}",
        "",
        "/// The rules a text written in ROT13 is held to.",
        "export fun strongCodes(): List<String> {",
        f"    return [{strong}];",
        "}",
        "",
    ]
    for name, doc in (("UpperConfusables", "Pairs of a character and the letter it looks like, looked up before the case is folded."),
                      ("LowerConfusables", "The same, looked up in lower case, once the marks are gone.")):
        lines += [f"/// {doc}", f"export fun {name[0].lower() + name[1:]}(): String {{", f"    return {joined(tables[name], '        ')};", "}", ""]
    return "\n".join(lines[:-1]) + "\n"


def main():
    forms = cli / "UnicodeForms.flet"
    text = forms.read_text(encoding="utf-8")
    code = text[:text.index(MARK)] if MARK in text else text
    stale = 0
    for path, wanted in ((cli / "SkillPatterns.flet", patterns()), (forms, code + MARK + unicode_tables())):
        if path.exists() and path.read_text(encoding="utf-8") == wanted:
            print(f"ok   {path.name} is up to date")
        elif "--write" in sys.argv:
            path.write_text(wanted, encoding="utf-8")
            print(f"{path.name} written")
        else:
            print(f"FAIL {path.name} is out of date: skill_review.py --write")
            stale = 1
    return stale


sys.exit(main())
