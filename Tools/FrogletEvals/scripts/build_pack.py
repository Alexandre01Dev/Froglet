"""Build the lookup pack (step P1.4 of DESIGN-AI-FIRST.md) from files of the repository.

The pack is what an agent looks up instead of guessing: one entry per keyword, per diagnostic code, per type and
per standard package. Every entry names its source. Every code example in the pack is a usage example of
suites/froglet-usage (its solution is run by `verify`) or a program of the diagnostics catalogue. Nothing is
written by hand: what no source gives is listed in NOT-GENERATED.md.

Run (Windows: py -I, Linux: python3 -I):
    build_pack.py                     regenerate the pack
    build_pack.py --check             exit 1 and name the file when a file on disk differs
    build_pack.py --stats             print the size of the pack and of its median entry
    build_pack.py --verify-with "dotnet frog.dll run --vm" --work /tmp/pack-work [--verify-limit N]
                                      run the examples the pack shows and compare their output
"""

import argparse
import json
import os
import re
import shlex
import subprocess
import sys

MARKER = "==== checks ===="  # Grading/FrogletGrader.cs, Marker
CODE_PATTERN = re.compile(r"\bFLET[A-Z]{0,3}\d{2,5}\b")
INCLUDE_PATTERN = r"^\s*(?:include|import)\s+([A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*)"
MAX_LISTED = 8
MAX_MEMBER_EXAMPLES = 2


# ───────────────────────────── small helpers ─────────────────────────────

def read_text(path):
    with open(path, encoding="utf-8") as handle:
        return handle.read().replace("\r\n", "\n").replace("\r", "\n")


def rel(path, repo):
    return os.path.relpath(path, repo).replace("\\", "/")


def first_sentence(text):
    text = " ".join(text.split())
    for stop in (". ", " (", ": ", "; "):
        index = text.find(stop)
        if index > 0:
            text = text[:index]
    if text.count("`") % 2:
        text = text[:text.rfind("`")].rstrip(" ,;")
    return text.rstrip(".")


def fence(code, language="froglet"):
    body = code.rstrip("\n")
    ticks = "```"
    while ticks in body:
        ticks += "`"
    return f"{ticks}{language}\n{body}\n{ticks}\n"


def safe_file_name(name):
    return re.sub(r"[^A-Za-z0-9_.-]", "_", name)


# ───────────────────────────── usage examples ─────────────────────────────

def split_keywords(text):
    """Comma-separated words; a comma inside (), <> or [] belongs to the word (for (k, v in map))."""
    words = []
    depth = 0
    current = []
    for char in text:
        if char in "(<[":
            depth += 1
        elif char in ")>]" and depth > 0:
            depth -= 1
        if char == "," and depth == 0:
            words.append("".join(current))
            current = []
        else:
            current.append(char)
    words.append("".join(current))
    return [word.strip() for word in words if word.strip()]


def parse_task(directory, repo):
    task_id = os.path.basename(directory)
    prompt = read_text(os.path.join(directory, "prompt.md"))
    solution = read_text(os.path.join(directory, "solution.flet"))
    driver_path = os.path.join(directory, "driver.flet")
    driver = read_text(driver_path) if os.path.exists(driver_path) else None
    title = ""
    for line in prompt.split("\n"):
        if line.startswith("# "):
            title = line[2:].strip()
            break
    keywords = []
    for line in prompt.split("\n"):
        if line.startswith("Keywords:"):
            keywords = split_keywords(line[len("Keywords:"):])
    output = None
    match = re.search(r"^Output:\s*\n```[a-z]*\n(.*?)\n?```", prompt, re.S | re.M)
    if match:
        output = match.group(1)
    code = solution + "\n" + (driver or "")
    return {
        "id": task_id,
        "path": rel(directory, repo),
        "title": title,
        "keywords": keywords,
        "output": output,
        "solution": solution,
        "driver": driver,
        "codes": sorted(set(CODE_PATTERN.findall(prompt))),
        "includes": sorted(set(re.findall(INCLUDE_PATTERN, code, re.M))),
        "size": len(solution) + len(driver or ""),
    }


def load_tasks(examples, repo):
    tasks = []
    if not os.path.isdir(examples):
        return tasks
    for name in sorted(os.listdir(examples)):
        directory = os.path.join(examples, name)
        if os.path.isfile(os.path.join(directory, "prompt.md")) and os.path.isfile(os.path.join(directory, "solution.flet")):
            tasks.append(parse_task(directory, repo))
    return tasks


def compose(task):
    """The program the grader runs: the solution, then the marker and the driver (FrogletGrader.Compose)."""
    body = task["solution"].rstrip() + "\n"
    if task["driver"] is None:
        return body
    return f'{body}\nprint("{MARKER}")\n{task["driver"]}'


def checked_lines(output, after_marker):
    """The lines the grader compares (FrogletGrader.Checks)."""
    lines = [line.rstrip() for line in output.replace("\r\n", "\n").split("\n")]
    if after_marker:
        if MARKER not in lines:
            return []
        lines = lines[len(lines) - lines[::-1].index(MARKER):]
    while lines and not lines[-1]:
        lines.pop()
    return lines


# ───────────────────────────── scanning Froglet text ─────────────────────────────

def brace_positions(line, state):
    """Braces of one line outside strings and comments. state: {'stack': [...], 'block': bool} carries over lines."""
    found = []
    stack = state["stack"]  # "s" inside a string, an int counts braces inside ${ }
    index = 0
    while index < len(line):
        char = line[index]
        if state["block"]:
            if line.startswith("*/", index):
                state["block"] = False
                index += 2
                continue
            index += 1
            continue
        if stack and stack[-1] == "s":
            if char == "\\":
                index += 2
                continue
            if char == '"':
                stack.pop()
            elif line.startswith("${", index):
                stack.append(0)
                index += 2
                continue
            index += 1
            continue
        if line.startswith("//", index):
            break
        if line.startswith("/*", index):
            state["block"] = True
            index += 2
            continue
        if char == '"':
            stack.append("s")
        elif char == "{":
            if stack:
                stack[-1] += 1
            else:
                found.append((index, "{"))
        elif char == "}":
            if stack:
                if stack[-1] == 0:
                    stack.pop()
                else:
                    stack[-1] -= 1
            else:
                found.append((index, "}"))
        index += 1
    if stack and stack[-1] == "s":
        stack.pop()  # strings do not span lines
    return found


def cut_signature(text):
    """A declaration without its body: up to the first '{' outside parentheses, without ';'."""
    depth = 0
    in_string = False
    for index, char in enumerate(text):
        if in_string:
            if char == '"':
                in_string = False
            continue
        if char == '"':
            in_string = True
        elif char in "(<[":
            depth += 1
        elif char in ")>]":
            depth -= 1 if depth > 0 else 0
        elif char == "{" and depth == 0:
            return text[:index].strip().rstrip(";").strip()
    return text.strip().rstrip(";").strip()


DECL_KINDS = ("fun", "const", "var", "class", "record", "enum", "interface", "struct", "type", "event", "syntax")
MEMBER_START = re.compile(r"^(static\s+|async\s+|override\s+|abstract\s+|readonly\s+|const\s+)*(fun|var|const|init|readonly|get|set|case)\b")


def clean_doc(lines):
    kept = []
    writable = None
    for line in lines:
        raw = line.strip()[3:]
        if raw.startswith("    "):
            continue  # code in a doc comment is not a verified example
        text = raw.strip()
        if text.startswith("Real-time:"):
            continue
        if text.startswith("Writable:"):
            writable = text[len("Writable:"):].strip().rstrip(".")
            continue
        kept.append(text)
    doc = " ".join(part for part in kept if part)
    if writable == "no":
        doc = (doc + " Read-only.").strip()
    return doc


def froglet_exports(text):
    """Exported declarations of Froglet source text, with their docs and, for a type, its public members."""
    declarations = []
    state = {"stack": [], "block": False}
    depth = 0
    doc = []
    current = None
    member_doc = []
    for line in text.split("\n"):
        stripped = line.strip()
        start_depth = depth
        braces = brace_positions(line, state)
        for _, char in braces:
            depth += 1 if char == "{" else -1
        if start_depth == 0:
            current = None
            if stripped.startswith("///"):
                doc.append(stripped)
                continue
            if stripped.startswith("export "):
                words = stripped.split()
                kind = next((word for word in words[1:] if word in DECL_KINDS), words[1] if len(words) > 1 else "")
                if kind in ("record", "enum", "struct") and depth == 0 and "{" in stripped:
                    signature = stripped.rstrip(";").strip()
                else:
                    signature = cut_signature(stripped)
                signature = signature[len("export "):].strip()
                name_match = re.search(r"\b" + re.escape(kind) + r"\s+([A-Za-z_]\w*)", signature)
                entry = {"kind": kind, "name": name_match.group(1) if name_match else signature,
                         "signature": signature, "doc": clean_doc(doc), "members": []}
                declarations.append(entry)
                if depth > 0 and kind in ("class", "record", "enum", "interface", "struct"):
                    current = entry
            doc = []
            continue
        if start_depth == 1 and current is not None:
            if stripped.startswith("///"):
                member_doc.append(stripped)
                continue
            if not stripped or stripped.startswith("//") or stripped == "}":
                member_doc = []
                continue
            if stripped.startswith("private ") or stripped.startswith("internal "):
                member_doc = []
                continue
            if current["kind"] in ("enum", "record") or MEMBER_START.match(stripped):
                current["members"].append({"signature": cut_signature(stripped).rstrip(","),
                                           "doc": clean_doc(member_doc)})
            member_doc = []
    return declarations


# ───────────────────────────── .fleti interfaces ─────────────────────────────

def parse_fleti(path):
    text = read_text(path)
    module = None
    functions = []
    types = []
    doc = []
    current = None
    for line in text.split("\n"):
        stripped = line.strip()
        if stripped.startswith("module ") and module is None:
            module = stripped[len("module "):].rstrip(";").strip()
            continue
        if stripped.startswith("///"):
            doc.append(stripped)
            continue
        type_match = re.match(r"native type ([A-Za-z_]\w*)", stripped)
        if type_match and current is None:
            current = {"name": type_match.group(1), "doc": clean_doc(doc), "members": []}
            types.append(current)
            doc = []
            continue
        if stripped == "}" and current is not None:
            current = None
            doc = []
            continue
        if stripped.startswith("native "):
            signature = stripped[len("native "):].rstrip(";").strip()
            name_match = re.match(r"(fun|property|init)\s*([A-Za-z_]\w*)?", signature)
            kind = name_match.group(1) if name_match else "fun"
            name = name_match.group(2) if name_match and name_match.group(2) else kind
            entry = {"kind": kind, "name": name, "signature": signature, "doc": clean_doc(doc)}
            if current is not None:
                current["members"].append(entry)
            else:
                functions.append(entry)
        doc = [] if stripped else doc
    return {"module": module, "functions": functions, "types": types}


def load_interfaces(interfaces, repo):
    """Every .fleti under <dir>/<package>/interfaces/, with its package folder."""
    found = []
    if not os.path.isdir(interfaces):
        return found
    for package in sorted(os.listdir(interfaces)):
        folder = os.path.join(interfaces, package, "interfaces")
        if not os.path.isdir(folder):
            continue
        for name in sorted(os.listdir(folder)):
            if name.endswith(".fleti"):
                path = os.path.join(folder, name)
                parsed = parse_fleti(path)
                parsed["path"] = rel(path, repo)
                parsed["package"] = package
                found.append(parsed)
    return found


# ───────────────────────────── host-surface.txt ─────────────────────────────

def unescape_field(value):
    if value == "\\N":
        return None
    return re.sub(r"\\(.)", lambda m: {"t": "\t", "n": "\n", "r": "\r"}.get(m.group(1), m.group(1)), value)


def read_parameters(fields, index):
    count = int(fields[index])
    index += 1
    parameters = []
    for _ in range(count):
        name, type_name, optional, reference = fields[index:index + 4]
        parameters.append((name, type_name, optional == "1", reference == "1"))
        index += 4
    return parameters, index


def render_parameters(parameters):
    parts = []
    for name, type_name, optional, reference in parameters:
        parts.append(("ref " if reference else "") + name + ("?" if optional else "") + ": " + type_name)
    return ", ".join(parts)


def parse_host_surface(path):
    """Tables written by Tests/Froglet.Tests/SelfHost/FletSelfHostHostSurface.cs (Write)."""
    if not os.path.exists(path):
        return None
    surface = {"functions": [], "members": [], "types": {}, "modules": {}, "generated_sources": 0}
    for raw in read_text(path).split("\n"):
        if not raw:
            continue
        fields = [unescape_field(field) for field in raw.split("\t")]
        kind = fields[0]
        if kind == "function":
            module, name, qualified = fields[2], fields[3], fields[4]
            signature = None
            if fields[12] == "1":
                return_type, variadic = fields[13], fields[14] == "1"
                type_count = int(fields[15])
                type_parameters = fields[16:16 + type_count]
                parameters, _ = read_parameters(fields, 16 + type_count)
                rendered = render_parameters(parameters) + ("..." if variadic else "")
                generic = "<" + ", ".join(type_parameters) + ">" if type_parameters else ""
                signature = f"fun {name}{generic}({rendered}): {return_type}"
            surface["functions"].append({"module": module, "name": name, "qualified": qualified,
                                         "declaring": fields[9], "signature": signature})
        elif kind == "member":
            receiver, name, module, member_kind = fields[2], fields[3], fields[4], fields[7]
            signature = None
            if fields[13] == "1":
                return_type, variadic = fields[14], fields[15] == "1"
                parameters, _ = read_parameters(fields, 16)
                if member_kind == "Property":
                    signature = f"property {name}: {return_type}"
                else:
                    rendered = render_parameters(parameters) + ("..." if variadic else "")
                    signature = f"fun {name}({rendered}): {return_type}"
            surface["members"].append({"type": receiver, "name": name, "module": module, "kind": member_kind,
                                       "signature": signature, "writable": fields[12] == "1"})
        elif kind == "type":
            count = int(fields[4])
            surface["types"][fields[1]] = {"module": fields[2], "name": fields[3], "supertypes": fields[5:5 + count]}
        elif kind == "module":
            surface["modules"][fields[1]] = {"capability": fields[3], "platforms": fields[4]}
        elif kind == "generatedSource":
            surface["generated_sources"] += 1
    return surface


# ───────────────────────────── C# sources, read as data ─────────────────────────────

def read_csharp_string(text, index):
    """Read the C# string literal at index. Returns (value, or None for a $"..." string, end index)."""
    prefix = ""
    while text[index] in "$@":
        prefix += text[index]
        index += 1
    interpolated = "$" in prefix
    if text.startswith('"""', index):
        quotes = 3
        while text[index + quotes] == '"':
            quotes += 1
        closing = '"' * quotes
        end = text.index(closing, index + quotes)
        content = text[index + quotes:end]
        if "\n" in content:
            lines = content.split("\n")
            indent = lines[-1]
            body = lines[1:-1]
            content = "\n".join(line[len(indent):] if line.startswith(indent) else line.lstrip() for line in body)
        # An interpolated raw string keeps its holes ({{name}}) as they are: they are balanced braces.
        return content, end + quotes
    if "@" in prefix:
        index += 1
        value = []
        while True:
            if text[index] == '"':
                if text.startswith('""', index):
                    value.append('"')
                    index += 2
                    continue
                return (None if interpolated else "".join(value)), index + 1
            value.append(text[index])
            index += 1
    index += 1
    value = []
    escapes = {"n": "\n", "t": "\t", "r": "\r", "0": "\0", "\\": "\\", '"': '"', "'": "'"}
    while text[index] != '"':
        if text[index] == "\\":
            following = text[index + 1]
            if following == "u":
                value.append(chr(int(text[index + 2:index + 6], 16)))
                index += 6
                continue
            value.append(escapes.get(following, following))
            index += 2
            continue
        value.append(text[index])
        index += 1
    return (None if interpolated else "".join(value)), index + 1


def starts_string(text, index):
    if text[index] == '"':
        return True
    return text[index] in "$@" and index + 1 < len(text) and text[index + 1] in '"$@'


def split_arguments(text, index):
    """The raw argument texts of a call whose '(' is at index-1, and the index after its ')'."""
    arguments = []
    depth = 0
    start = index
    while index < len(text):
        char = text[index]
        if starts_string(text, index):
            _, index = read_csharp_string(text, index)
            continue
        if text.startswith("//", index):
            index = text.index("\n", index)
            continue
        if char in "([{":
            depth += 1
        elif char in ")]}":
            if depth == 0:
                arguments.append(text[start:index])
                return arguments, index + 1
            depth -= 1
        elif char == "," and depth == 0:
            arguments.append(text[start:index])
            start = index + 1
        index += 1
    return arguments, index


def evaluate_string_expression(expression, constants):
    """A '+' chain of string literals and known constants, else None."""
    parts = []
    index = 0
    expect_value = True
    expression = expression.strip()
    while index < len(expression):
        char = expression[index]
        if char.isspace():
            index += 1
            continue
        if expect_value:
            if starts_string(expression, index):
                value, index = read_csharp_string(expression, index)
                if value is None:
                    return None
                parts.append(value)
            else:
                match = re.match(r"[A-Za-z_][\w.]*", expression[index:])
                if not match or match.group(0) not in constants:
                    return None
                parts.append(constants[match.group(0)])
                index += len(match.group(0))
            expect_value = False
        else:
            if char != "+":
                return None
            index += 1
            expect_value = True
    return "".join(parts) if parts and not expect_value else None


def csharp_constants(text):
    """const string NAME = <literals>; anywhere in the file, also as Class.NAME."""
    constants = {}
    class_name = None
    for match in re.finditer(r"(?:class\s+(\w+))|(?:const\s+string\s+(\w+)\s*=)", text):
        if match.group(1):
            class_name = match.group(1)
            continue
        name = match.group(2)
        end = match.end()
        depth = 0
        index = end
        while index < len(text):
            char = text[index]
            if starts_string(text, index):
                _, index = read_csharp_string(text, index)
                continue
            if char in "([{":
                depth += 1
            elif char in ")]}":
                depth -= 1
            elif char == ";" and depth == 0:
                break
            index += 1
        value = evaluate_string_expression(text[end:index], constants)
        if value is not None:
            constants[name] = value
            if class_name:
                constants[f"{class_name}.{name}"] = value
    return constants


def parse_catalog(path):
    """Hand-written entries of Froglet.Packages/FrogDiagnosticCatalog.cs: Compile(...), Runtime(...), Described(...)."""
    if not os.path.exists(path):
        return None
    text = read_text(path)
    constants = csharp_constants(text)
    entries = {}
    for match in re.finditer(r"yield return (Compile|Runtime|Described)\(", text):
        arguments, _ = split_arguments(text, match.end())
        values = [evaluate_string_expression(argument, constants) for argument in arguments]
        code = values[0] if values else None
        if not code:
            continue
        entries[code] = {"code": code, "stage": "run time" if match.group(1) == "Runtime" else "compile time",
                         "family": values[1] if len(values) > 1 else None,
                         "reason": values[2] if len(values) > 2 else None,
                         "help": values[3] if len(values) > 3 else None,
                         "bad": values[4] if len(values) > 4 else None,
                         "good": values[5] if len(values) > 5 else None,
                         "has_examples": match.group(1) != "Described",
                         "line": text.count("\n", 0, match.start()) + 1}
    return entries


def parse_code_list(path):
    if not os.path.exists(path):
        return None
    return sorted(set(re.findall(r'"(FLET[A-Z]*\d+)"', read_text(path))))


def generated_sources(repo, class_name):
    """The Froglet text a generated provider holds as C# raw strings, found from its class name."""
    parts = class_name.split(".")
    if len(parts) < 3 or parts[0] != "Froglet":
        return None, None
    path = os.path.join(repo, *parts[:-1], parts[-1] + ".cs")
    if not os.path.exists(path):
        return None, None
    text = read_text(path)
    pieces = []
    index = 0
    while True:
        found = text.find('"""', index)
        if found < 0:
            break
        start = found
        while start > 0 and text[start - 1] == "$":
            start -= 1
        value, index = read_csharp_string(text, start)
        if value and "export " in value:
            pieces.append(value)
    return path, pieces


# ───────────────────────────── project.pad and the language registry ─────────────────────────────

def parse_project_pad(path):
    text = read_text(path)
    info = {"description": None, "tiers": None, "modules": [], "capabilities": None, "generated": None}
    match = re.search(r'description\s*=\s*"([^"]*)"', text)
    if match:
        info["description"] = match.group(1)
    for key in ("tiers", "capabilities"):
        match = re.search(r"^\s*" + key + r"\s+(.+)$", text, re.M)
        if match:
            info[key] = match.group(1).strip()
    match = re.search(r"^\s*modules\s+(.+)$", text, re.M)
    if match:
        info["modules"] = [part.strip() for part in match.group(1).split(",") if part.strip()]
    match = re.search(r'generated\s*=\s*"([^"]+)"', text)
    if match:
        info["generated"] = match.group(1)
    return info


def load_language(path):
    if not os.path.exists(path):
        return None
    with open(path, encoding="utf-8") as handle:
        return json.load(handle)


# ───────────────────────────── the pack ─────────────────────────────

class Sources:
    def __init__(self, repo, examples, interfaces):
        self.repo = repo
        self.examples = examples
        self.interfaces = interfaces
        self.tasks = load_tasks(examples, repo)
        self.fleti = load_interfaces(interfaces, repo)
        self.surface_path = os.path.join(repo, "Tools", "Ccmel", "host-surface.txt")
        self.surface = parse_host_surface(self.surface_path)
        self.language_path = os.path.join(repo, "Editors", "Language", "froglet-language.json")
        self.language = load_language(self.language_path)
        self.catalog_path = os.path.join(repo, "Froglet.Packages", "FrogDiagnosticCatalog.cs")
        self.catalog = parse_catalog(self.catalog_path)
        self.codes_path = os.path.join(repo, "Froglet.Packages", "FrogDiagnosticCodes.cs")
        self.codes = parse_code_list(self.codes_path)
        self.mcp_readme = os.path.join(repo, "Tools", "FrogletMcp", "README.md")


def example_block(task):
    lines = [f"Example `{task['id']}` ({task['path']}): {task['title']}. Its output is checked by `verify`.\n"]
    lines.append(fence(task["solution"]))
    if task["driver"] is not None:
        lines.append("driver.flet, appended after the solution by the grader:\n")
        lines.append(fence(task["driver"]))
    if task["output"] is not None:
        lines.append("Output" + (" of the driver" if task["driver"] is not None else "") + ":\n")
        lines.append(fence(task["output"], "text"))
    return "\n".join(lines)


def task_list(tasks, limit=MAX_LISTED):
    text = ", ".join(f"`{task['id']}`" for task in tasks[:limit])
    if len(tasks) > limit:
        text += f" and {len(tasks) - limit} more"
    return text


def word_pattern(word):
    return re.compile(r"(?<![\w.])" + re.escape(word) + r"\b")


def member_pattern(name):
    return re.compile(r"\." + re.escape(name) + r"\b")


class Pack:
    def __init__(self, sources, out):
        self.sources = sources
        self.out = out
        self.files = {}
        self.not_generated = []
        self.shown = {}  # task id -> pages that show it whole

    def note(self, section, line):
        self.not_generated.append((section, line))

    def show(self, task, page):
        self.shown.setdefault(task["id"], []).append(page)
        return example_block(task)

    # ── types ──
    def collect_types(self):
        sources = self.sources
        types = {}
        for interface in sources.fleti:
            for declared in interface["types"]:
                entry = types.setdefault(declared["name"], {"name": declared["name"], "module": interface["module"],
                                                            "doc": declared["doc"], "members": [], "sources": [],
                                                            "supertypes": []})
                entry["sources"].append(f"{interface['path']} (native type {declared['name']})")
                known = {member["name"] for member in entry["members"]}
                for member in declared["members"]:
                    if member["name"] not in known or member["kind"] == "init":
                        entry["members"].append(dict(member))
        if sources.surface is not None:
            surface_path = rel(sources.surface_path, sources.repo)
            by_type = {}
            for member in sources.surface["members"]:
                by_type.setdefault(member["type"], []).append(member)
            for name, info in sorted(sources.surface["types"].items()):
                entry = types.setdefault(name, {"name": name, "module": info["module"], "doc": "", "members": [],
                                                "sources": [], "supertypes": []})
                entry["supertypes"] = info["supertypes"]
                extra = []
                known = {member["name"] for member in entry["members"]}
                for member in by_type.get(name, []):
                    if member["name"] in known:
                        continue
                    known.add(member["name"])
                    signature = member["signature"] or f"{member['kind'].lower()} {member['name']} (no signature in the table)"
                    doc = "" if member["writable"] or member["kind"] != "Property" else "Read-only."
                    extra.append({"kind": member["kind"].lower(), "name": member["name"], "signature": signature,
                                  "doc": doc})
                entry["members"].extend(extra)
                if extra or not entry["sources"]:
                    entry["sources"].append(f"{surface_path} (type and member lines of {name})")
        if sources.language is not None:
            language_path = rel(sources.language_path, sources.repo)
            members = {}
            for member in sources.language.get("typeMembers", []):
                members.setdefault(member["type"], []).append(member)
            for declared in sources.language.get("types", []):
                name = declared["name"]
                entry = types.get(name)
                if entry is None:
                    entry = types[name] = {"name": name, "module": None, "doc": "", "members": [], "sources": [],
                                           "supertypes": []}
                if not entry["doc"] and declared.get("documentation"):
                    entry["doc"] = declared["documentation"]
                    entry["sources"].append(f"{language_path} (types: {name}, its documentation)")
                if not entry["members"] and members.get(name):
                    for member in members[name]:
                        entry["members"].append({"kind": member.get("kind", ""), "name": member["name"],
                                                 "signature": member["signature"],
                                                 "doc": member.get("documentation", "")})
                    entry["sources"].append(f"{language_path} (typeMembers of {name})")
        return types

    def write_types(self):
        tasks = self.sources.tasks
        types = self.collect_types()
        for name in sorted(types):
            entry = types[name]
            page = f"types/{safe_file_name(name)}.md"
            pattern = word_pattern(name)
            using = [task for task in tasks if pattern.search(task["solution"] + "\n" + (task["driver"] or ""))]
            member_names = sorted({member["name"] for member in entry["members"] if member["kind"] != "init"})
            patterns = {member: member_pattern(member) for member in member_names}

            def coverage(task):
                return sum(1 for member in member_names if patterns[member].search(task["solution"]))

            using.sort(key=lambda task: (-coverage(task), task["size"], task["id"]))
            lines = [f"# {name}\n"]
            if entry["module"]:
                lines.append(f"Module: `{entry['module']}`.")
            if entry["supertypes"]:
                lines.append("Supertypes: " + ", ".join(f"`{s}`" for s in entry["supertypes"]) + ".")
            lines.append("Sources: " + "; ".join(entry["sources"]) + ".")
            if entry["doc"]:
                lines.append("\n" + entry["doc"])
            lines.append("")
            if entry["members"]:
                lines.append("## Members\n")
                lines.append("Examples next to a member are usage examples whose solution names this type and "
                             "writes `.member` (a text match, not a type check).\n")
                for member in entry["members"]:
                    text = f"- `{member['signature']}`"
                    if member["doc"]:
                        text += f": {member['doc']}"
                    if member["kind"] != "init":
                        hits = [task["id"] for task in using if patterns[member["name"]].search(task["solution"])]
                        if hits:
                            text += " Examples: " + ", ".join(f"`{hit}`" for hit in hits[:MAX_MEMBER_EXAMPLES]) + "."
                    lines.append(text)
                lines.append("")
            else:
                lines.append("No source lists its members.\n")
                self.note("Types without members", f"`{name}`: no `.fleti`, host-surface or typeMembers entry lists members.")
            if using:
                lines.append("## Example\n")
                lines.append(self.show(using[0], page))
                if len(using) > 1:
                    lines.append("Other examples that name it: " + task_list(using[1:]) + ".\n")
            else:
                lines.append("No verified example names this type.\n")
                self.note("Types without an example", f"`{name}`")
            self.files[page] = "\n".join(lines).rstrip("\n") + "\n"
        return types

    # ── packages ──
    def write_packages(self):
        sources = self.sources
        repo = sources.repo
        interfaces = sources.interfaces
        if not os.path.isdir(interfaces):
            return []
        names = []
        for package in sorted(os.listdir(interfaces)):
            pad = os.path.join(interfaces, package, "project.pad")
            if not os.path.isfile(pad):
                continue
            names.append(package)
            page = f"packages/{package}.md"
            info = parse_project_pad(pad)
            modules = info["modules"] or [package]
            lines = [f"# {package}\n"]
            facts = [f"Source: {rel(pad, repo)}."]
            if info["description"]:
                facts.append(info["description"] + ".")
            facts.append("Modules: " + ", ".join(f"`{module}`" for module in modules) + ".")
            if info["tiers"]:
                facts.append(f"Tiers: {info['tiers']}.")
            if info["capabilities"]:
                facts.append(f"Capabilities: {info['capabilities']}.")
            lines.append(" ".join(facts) + "\n")
            api_lines = []
            # 1. interfaces
            has_interface = False
            for interface in sources.fleti:
                if interface["package"] != package:
                    continue
                has_interface = True
                api_lines.append(f"From {interface['path']}:\n")
                for function in interface["functions"]:
                    api_lines.append(self.api_line(function["signature"], function["doc"], function["name"]))
                for declared in interface["types"]:
                    api_lines.append(f"- `type {declared['name']}`: {len(declared['members'])} members, see "
                                     f"types/{safe_file_name(declared['name'])}.md.")
                api_lines.append("")
            # 2. Froglet files of the package
            folder = os.path.join(interfaces, package)
            flet_files = [name for name in sorted(os.listdir(folder)) if name.endswith(".flet")]
            for name in flet_files:
                path = os.path.join(folder, name)
                declarations = froglet_exports(read_text(path))
                if declarations:
                    api_lines.append(f"From {rel(path, repo)} (exported declarations):\n")
                    api_lines.extend(self.declaration_lines(declarations))
                    api_lines.append("")
            # 3. a generated provider's C# raw strings
            if info["generated"] and not flet_files:
                path, pieces = generated_sources(repo, info["generated"])
                if pieces:
                    declarations = []
                    seen = set()
                    for piece in pieces:
                        for declaration in froglet_exports(piece):
                            if declaration["signature"] not in seen:
                                seen.add(declaration["signature"])
                                declarations.append(declaration)
                    api_lines.append(f"From {rel(path, repo)} ({info['generated']}: the Froglet text it generates, "
                                     "exported declarations):\n")
                    api_lines.extend(self.declaration_lines(declarations))
                    api_lines.append("")
                else:
                    self.note("Packages", f"`{package}`: the generated provider `{info['generated']}` holds no raw "
                              "Froglet string this script can read.")
            # 4. native functions and types of the host
            if sources.surface is not None and not has_interface:
                functions = [f for f in sources.surface["functions"] if f["module"] in modules and not f["declaring"]]
                if functions:
                    api_lines.append(f"From {rel(sources.surface_path, repo)} (function lines of "
                                     + ", ".join(modules) + "):\n")
                    seen = set()
                    for function in functions:
                        if function["name"] in seen:
                            continue
                        if function["name"].startswith("__"):
                            self.note("Left out", f"`{function['qualified']}` ({rel(sources.surface_path, repo)}): "
                                      "a name that starts with __ is the host's own.")
                            continue
                        seen.add(function["name"])
                        signature = function["signature"] or f"fun {function['name']}(…) (no signature in the table)"
                        api_lines.append(self.api_line(signature, "", function["name"]))
                    api_lines.append("")
                for module in modules:
                    member_types = sorted(t for t, found in sources.surface["types"].items() if found["module"] == module)
                    if member_types:
                        api_lines.append("Types: " + ", ".join(f"`{t}` (types/{safe_file_name(t)}.md)"
                                                                for t in member_types) + ".\n")
            if api_lines:
                lines.append("## API\n")
                lines.append("Examples next to a name are usage examples that include this package and write "
                             "that name (a text match).\n")
                lines.extend(api_lines)
            else:
                lines.append("No source this script reads lists its API.\n")
                self.note("Packages without an API source", f"`{package}` ({rel(pad, repo)})")
            using = [task for task in sources.tasks if any(module in task["includes"] for module in modules)]
            using.sort(key=lambda task: (task["size"], task["id"]))
            if package == "std.core":
                lines.append("The prelude: every file sees it without an include (Bundled/std.core/project.pad).\n")
            if using:
                module_pattern = r"\s*(?:include|import)\s+(" + "|".join(map(re.escape, modules)) + r")\b"
                forms = sorted({line.strip() for task in using
                                for line in (task["solution"] + "\n" + (task["driver"] or "")).split("\n")
                                if re.match(module_pattern, line)})
                if forms:
                    lines.append("Include, as the examples write it: " + ", ".join(f"`{form}`" for form in forms) + ".\n")
                lines.append("## Example\n")
                lines.append(self.show(using[0], page))
                if len(using) > 1:
                    lines.append("Other examples that include it: " + task_list(using[1:], 20) + ".\n")
            elif package != "std.core":
                lines.append("No verified example includes this package.\n")
                self.note("Packages without an example", f"`{package}`")
            text = self.mark_examples("\n".join(lines), using)
            self.files[page] = text.rstrip("\n") + "\n"
        return names

    @staticmethod
    def api_line(signature, doc, name):
        text = f"- `{signature}`"
        if doc:
            text += f": {doc}"
        return text + f"\x02{name}\x03"

    def declaration_lines(self, declarations):
        lines = []
        for declaration in declarations:
            lines.append(self.api_line(declaration["signature"], declaration["doc"], declaration["name"]))
            for member in declaration["members"]:
                text = f"  - `{member['signature']}`"
                if member["doc"]:
                    text += f": {member['doc']}"
                lines.append(text)
        return lines

    @staticmethod
    def mark_examples(text, using):
        def replace(match):
            pattern = re.compile(r"(?<![\w])" + re.escape(match.group(1)) + r"\b")
            hits = [task["id"] for task in using if pattern.search(task["solution"] + "\n" + (task["driver"] or ""))]
            if not hits:
                return ""
            return " Examples: " + ", ".join(f"`{hit}`" for hit in hits[:MAX_MEMBER_EXAMPLES]) + "."
        return re.sub("\x02([^\x03]*)\x03", replace, text)

    # ── codes ──
    def write_codes(self):
        sources = self.sources
        repo = sources.repo
        catalog = sources.catalog or {}
        summaries = {}
        if sources.language is not None:
            for diagnostic in sources.language.get("diagnostics", []):
                summaries[diagnostic["code"]] = diagnostic.get("summary", "")
        mentioned = {}
        for task in sources.tasks:
            for code in task["codes"]:
                mentioned.setdefault(code, []).append(task)
        known = set(sources.codes or [])
        codes = sorted(known | set(catalog) | set(summaries) | set(mentioned))
        language_path = rel(sources.language_path, repo)
        catalog_path = rel(sources.catalog_path, repo)
        codes_path = rel(sources.codes_path, repo)
        lines = ["# Froglet diagnostic codes\n",
                 "One entry per code: `grep -n -A 40 \"^## FLET1217$\"` reads one. Sources: "
                 f"{codes_path} (every code the sources emit), {catalog_path} (hand-written explanations; its "
                 "failing and fixed programs are proved by Tests/Froglet.Tests/FrogDiagnosticCatalogTests.cs, the "
                 f"file says), {language_path} (diagnostics: one-line summaries) and the usage examples' prompt.md "
                 "files. `frog explain <code>` and the MCP tool `frog_explain` answer for any code.\n"]
        for code in codes:
            entry = [f"## {code}\n"]
            where = []
            if code in known:
                where.append(f"listed in {codes_path}")
            elif sources.codes is not None:
                where.append(f"not listed in {codes_path}")
            if code in summaries:
                entry.append(f"Summary ({language_path}): {summaries[code]}")
            explained = catalog.get(code)
            if explained:
                family = f"{explained['family']}, " if explained["family"] else ""
                entry.append(f"Explanation ({catalog_path}, line {explained['line']}): {family}{explained['stage']}.")
                if explained["reason"]:
                    entry.append(f"Cause: {explained['reason']}")
                if explained["help"]:
                    entry.append(f"Fix: {explained['help']}")
                if explained["bad"] is not None and explained["good"] is not None:
                    entry.append("\nFails with this code:\n")
                    entry.append(fence(explained["bad"]))
                    entry.append("Fixed:\n")
                    entry.append(fence(explained["good"]))
                elif explained["has_examples"]:
                    entry.append(f"Its programs are built by C# code in the catalogue; `frog explain {code}` prints them.")
                    self.note("Catalogue programs not copied", f"`{code}`: built by a C# helper, not a literal.")
            if mentioned.get(code):
                entry.append("Usage examples whose prompt.md names it (the right form is their solution.flet; "
                             "the wrong form and the message there were measured when written and are not "
                             "re-checked): " + task_list(mentioned[code]) + ".")
            if len(entry) == 1:
                entry.append(f"No summary, explanation or example in the sources ({'; '.join(where)}). "
                             f"`frog explain {code}` gives its family.")
            elif where:
                entry.append(f"Code {'; '.join(where)}.")
            lines.append("\n".join(entry).rstrip("\n") + "\n")
        self.files["by-code.md"] = "\n".join(lines)
        if sources.catalog is None:
            self.note("Sources missing", f"{catalog_path}: no hand-written explanations.")
        if sources.codes is None:
            self.note("Sources missing", f"{codes_path}: the list of codes.")
        return codes

    # ── keywords ──
    def write_keywords(self):
        sources = self.sources
        repo = sources.repo
        index = {}
        for task in sources.tasks:
            for word in task["keywords"]:
                entry = index.setdefault(word.lower(), {"tasks": [], "language": None})
                if task not in entry["tasks"]:
                    entry["tasks"].append(task)
        language_path = rel(sources.language_path, repo)
        if sources.language is not None:
            groups = dict(sources.language.get("keywords", {}))
            groups["futureKeywords"] = sources.language.get("futureKeywords", [])
            for group, words in groups.items():
                for word in words:
                    index.setdefault(word.lower(), {"tasks": [], "language": None})["language"] = group
        lines = ["# Froglet by keyword\n",
                 "One entry per word: `grep -n -i -A 8 \"^## split\"` reads one. A word comes from the Keywords: "
                 f"line of a usage example's prompt.md (its folder is {rel(sources.examples, repo)}/<id>/), or from "
                 f"the keyword lists of {language_path}. Each example has solution.flet, prompt.md with its output, "
                 "and driver.flet when something calls it.\n"]
        for key in sorted(index):
            entry = index[key]
            text = [f"## {key}"]
            if entry["language"]:
                if entry["language"] == "futureKeywords":
                    text.append(f"Listed under futureKeywords in {language_path}.")
                else:
                    text.append(f"Language keyword ({entry['language']}, {language_path}).")
                if not entry["tasks"]:
                    pattern = word_pattern(key)
                    using = sorted((task for task in sources.tasks if pattern.search(task["solution"])),
                                   key=lambda task: (task["size"], task["id"]))
                    if using:
                        text.append("Examples that write it (text match): " + task_list(using, 3) + ".")
                    else:
                        text.append("No verified example writes it.")
                        self.note("Keywords without an example", f"`{key}` ({entry['language']})")
            for task in entry["tasks"][:MAX_LISTED]:
                text.append(f"- `{task['id']}`: {task['title']}")
            if len(entry["tasks"]) > MAX_LISTED:
                text.append(f"- and {len(entry['tasks']) - MAX_LISTED} more: "
                            + ", ".join(f"`{task['id']}`" for task in entry["tasks"][MAX_LISTED:]))
            lines.append("\n".join(text) + "\n")
        self.files["by-keyword.md"] = "\n".join(lines)
        return index

    # ── AGENTS lines ──
    def write_agents_lines(self, types, packages):
        sources = self.sources
        repo = sources.repo
        out = rel(self.out, repo)
        tools = []
        mcp_json = None
        readme = rel(sources.mcp_readme, repo)
        if os.path.exists(sources.mcp_readme):
            text = read_text(sources.mcp_readme)
            for match in re.finditer(r"^\| `(frog_\w+)` \| ([^|]+)\|", text, re.M):
                tools.append((match.group(1), first_sentence(match.group(2))))
            found = re.search(r"mcpServers\.froglet = (\{[^}]*\})", text)
            if found:
                mcp_json = found.group(1)
        examples = rel(sources.examples, repo)
        lines = ["<!-- Generated by Tools/FrogletEvals/scripts/build_pack.py; paste the lines below into a "
                 f"project's AGENTS.md or CLAUDE.md. Sources: the pack's layout, and {readme} for the MCP server. -->",
                 "",
                 "## Froglet lookup",
                 "",
                 f"- Before you write a Froglet name you are not sure of, look it up in `{out}/`. Read one entry, not the whole pack.",
                 f"- A diagnostic code: `grep -n -A 40 \"^## FLET1217$\" {out}/by-code.md`.",
                 f"- A need, or a word from another language: `grep -n -i -A 8 \"^## split\" {out}/by-keyword.md`.",
                 f"- A type's members and signatures: `{out}/types/<Type>.md` ({len(types)} types).",
                 f"- A standard package: `{out}/packages/<package>.md` ({len(packages)} packages), such as `std.math.md`.",
                 f"- Every example named there is a folder `{examples}/<id>/`: solution.flet, "
                 "prompt.md with its exact output, driver.flet when something calls it.",
                 f"- What the pack does not cover: `{out}/NOT-GENERATED.md`."]
        if mcp_json:
            lines.append(f"- The MCP server: `frog mcp`, registered in `.mcp.json` as `{mcp_json}`; "
                         "`frog ai skills` writes that file.")
        else:
            self.note("AGENTS lines", f"{readme}: no `.mcp.json` line found; the MCP line is left out.")
        if tools:
            hover = [name for name, _ in tools if name in ("frog_hover", "frog_definition")]
            if hover:
                lines.append("- Whether a member exists: " + " and ".join(f"`{name}`" for name in hover)
                             + " on the name, before you guess.")
            lines.append("- Its tools: " + "; ".join(f"`{name}` ({summary})" for name, summary in tools) + ".")
        else:
            self.note("AGENTS lines", f"{readme}: no tool table found; the tools line is left out.")
        self.files["AGENTS-lines.md"] = "\n".join(lines) + "\n"

    # ── NOT-GENERATED ──
    def write_not_generated(self):
        sources = self.sources
        repo = sources.repo
        fixed = [
            ("Not attempted", "The book's chapter for each deep area (DESIGN-AI-FIRST.md, P1.4): no file of the "
             "repository maps an area of the examples to a chapter of Site/, so no link is written."),
            ("Not attempted", "IL-tier codes (FLETIL…): Froglet/Compilation/Il/FletIlSupportMatrix.cs builds them "
             "from an enum at run time; no list of them is in a file."),
            ("Not attempted", "Generic families of codes without a hand-written entry: FrogDiagnosticCatalog.FamilyOf "
             "is C# logic; `frog explain <code>` gives them."),
            ("Not re-checked", "The wrong forms and messages quoted in the `Not:` lines of prompt.md: measured when the "
             "examples were written; `verify` does not check them (suites/froglet-usage/README.md). The pack names "
             "the example, never the wrong form."),
            ("Not copied", "Code inside doc comments (lines indented under ///): it is not a verified example."),
        ]
        if sources.surface is not None and sources.surface["generated_sources"] == 0:
            fixed.append(("Sources missing", f"{rel(sources.surface_path, repo)} holds no `generatedSource` lines "
                          "on this branch; generated packages are read from Bundled/<package>/*.flet or from the "
                          "provider's C# raw string instead."))
        if sources.surface is None:
            fixed.append(("Sources missing", f"{rel(sources.surface_path, repo)}: no host types or native functions."))
        if sources.language is not None:
            words = {word for group in sources.language.get("keywords", {}).values() for word in group}
            used = sorted(word for word in ("async", "await", "match", "record", "pool", "move", "worker")
                          if word not in words and any(word_pattern(word).search(task["solution"]) for task in sources.tasks))
            if used:
                fixed.append(("Sources disagree", f"{rel(sources.language_path, repo)} keywords lists none of "
                              + ", ".join(f"`{word}`" for word in used) + ", which verified examples write; they "
                              "appear in by-keyword.md only through the examples' Keywords lines."))
        sections = {}
        for section, line in fixed + self.not_generated:
            sections.setdefault(section, []).append(line)
        lines = ["# What the pack does not hold\n",
                 "Generated by build_pack.py next to the pack. Each line is something no source it reads could give, "
                 "and why. Nothing was written by hand in its place.\n"]
        for section in sorted(sections):
            lines.append(f"## {section}\n")
            for line in sorted(set(sections[section])):
                lines.append(f"- {line}")
            lines.append("")
        self.files["NOT-GENERATED.md"] = "\n".join(lines).rstrip("\n") + "\n"

    def build(self):
        types = self.write_types()
        packages = self.write_packages()
        self.write_codes()
        self.write_keywords()
        self.write_agents_lines(types, packages)
        self.write_not_generated()
        return self.files


def build(repo, examples, interfaces, out):
    pack = Pack(Sources(repo, examples, interfaces), out)
    pack.build()
    return pack


# ───────────────────────────── disk ─────────────────────────────

def files_on_disk(out):
    found = {}
    for root, _, names in os.walk(out):
        for name in names:
            if name.endswith(".md"):
                path = os.path.join(root, name)
                found[os.path.relpath(path, out).replace("\\", "/")] = path
    return found


def write_pack(files, out):
    for name, text in sorted(files.items()):
        path = os.path.join(out, *name.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        if os.path.exists(path):
            with open(path, encoding="utf-8", newline="") as handle:
                if handle.read() == text:
                    continue
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(text)


def check_pack(files, out):
    problems = []
    disk = files_on_disk(out)
    for name, text in sorted(files.items()):
        path = disk.get(name)
        if path is None:
            problems.append(f"missing: {name}")
            continue
        with open(path, encoding="utf-8", newline="") as handle:
            if handle.read() != text:
                problems.append(f"differs: {name}")
    for name in sorted(set(disk) - set(files)):
        problems.append(f"not generated any more: {name}")
    return problems


def entries_of(files):
    """The entries an agent reads one at a time, by kind: each '## ' section of the two indexes, each page whole."""
    entries = {"keyword": [], "code": [], "type": [], "package": [], "other": []}
    for name, text in sorted(files.items()):
        if name == "by-keyword.md":
            entries["keyword"].extend(re.split(r"\n(?=## )", text)[1:])
        elif name == "by-code.md":
            entries["code"].extend(re.split(r"\n(?=## )", text)[1:])
        elif name.startswith("types/"):
            entries["type"].append(text)
        elif name.startswith("packages/"):
            entries["package"].append(text)
        else:
            entries["other"].append(text)
    return entries


def median(values):
    values = sorted(values)
    return values[len(values) // 2] if values else 0


def stats(files):
    total = sum(len(text) for text in files.values())
    entries = entries_of(files)
    every = [len(entry) for kind in entries.values() for entry in kind]
    result = {"files": len(files), "characters": total, "tokens": total // 4, "entries": len(every),
              "median_entry_tokens": median(every) // 4, "largest_entry_tokens": max(every) // 4 if every else 0}
    for kind, found in entries.items():
        result[f"{kind}_entries"] = len(found)
        result[f"{kind}_median_tokens"] = median([len(entry) for entry in found]) // 4
    return result


# ───────────────────────────── running the examples ─────────────────────────────

def cited_examples(pack):
    """Every usage example the pack names, with the pages that name it."""
    ids = {task["id"] for task in pack.sources.tasks}
    cited = {}
    for name, text in sorted(pack.files.items()):
        for found in re.findall(r"`([a-z0-9-]+)`", text):
            if found in ids and name not in cited.setdefault(found, []):
                cited[found].append(name)
    return cited


def verify_examples(pack, command, work, limit=None, every_cited=False):
    """Run the tasks the pack shows whole (or every task it names) and compare what they print."""
    tasks = {task["id"]: task for task in pack.sources.tasks}
    pages = cited_examples(pack) if every_cited else pack.shown
    chosen = sorted(pages)
    if limit is not None and limit < len(chosen):
        step = len(chosen) / limit
        chosen = [chosen[int(index * step)] for index in range(limit)]
    os.makedirs(work, exist_ok=True)
    failures = []
    for task_id in chosen:
        task = tasks[task_id]
        path = os.path.join(work, task_id + ".flet")
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(compose(task))
        try:
            run = subprocess.run(command + [path], capture_output=True, text=True, timeout=120, cwd=work)
            output, code = run.stdout, run.returncode
        except subprocess.TimeoutExpired:
            output, code = "", "timeout"
        expected = checked_lines(task["output"] or "", False)
        actual = checked_lines(output, task["driver"] is not None)
        if code != 0 or actual != expected or not expected:
            failures.append(f"{task_id} ({', '.join(pages[task_id][:3])}): exit {code}, "
                            f"expected {expected[:3]}, got {actual[:3]}")
            print(f"FAIL {task_id}")
        else:
            print(f"ok   {task_id}")
    return chosen, failures


def main(argv=None):
    here = os.path.dirname(os.path.abspath(__file__))
    default_repo = os.path.dirname(os.path.dirname(os.path.dirname(here)))
    parser = argparse.ArgumentParser(description="Build the Froglet lookup pack.")
    parser.add_argument("--repo", default=default_repo)
    parser.add_argument("--examples", default=None, help="the usage examples (suites/froglet-usage/tasks)")
    parser.add_argument("--interfaces", default=None, help="the folder of bundled packages (Bundled)")
    parser.add_argument("--out", default=None)
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--stats", action="store_true")
    parser.add_argument("--verify-with", default=None, help="the command that runs one .flet file")
    parser.add_argument("--work", default=None, help="the folder where --verify-with writes the programs")
    parser.add_argument("--verify-limit", type=int, default=None, help="run at most N, spread over the list")
    parser.add_argument("--verify-cited", action="store_true", help="every example the pack names, not only those it shows")
    args = parser.parse_args(argv)
    repo = os.path.abspath(args.repo)
    examples = os.path.abspath(args.examples or os.path.join(repo, "Tools", "FrogletEvals", "suites", "froglet-usage", "tasks"))
    interfaces = os.path.abspath(args.interfaces or os.path.join(repo, "Bundled"))
    out = os.path.abspath(args.out or os.path.join(repo, "Tools", "FrogletEvals", "pack"))
    pack = build(repo, examples, interfaces, out)
    files = pack.files
    if args.verify_with:
        if not args.work:
            print("--verify-with needs --work <folder>", file=sys.stderr)
            return 2
        chosen, failures = verify_examples(pack, shlex.split(args.verify_with), os.path.abspath(args.work),
                                           args.verify_limit, args.verify_cited)
        for failure in failures:
            print(f"example no longer gives its output: {failure}")
        print(f"examples run: {len(chosen)}, failed: {len(failures)}")
        return 1 if failures else 0
    if args.check:
        problems = check_pack(files, out)
        for problem in problems:
            print(problem)
        print(f"pack check: {len(files)} files, {len(problems)} differ")
        return 1 if problems else 0
    if args.stats:
        for key, value in stats(files).items():
            print(f"{key}: {value}")
        return 0
    write_pack(files, out)
    print(f"pack: {len(files)} files in {rel(out, repo)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
