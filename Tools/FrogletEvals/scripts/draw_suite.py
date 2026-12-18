"""Draws a blind suite of frog-evals tasks from task families with parameters (DESIGN-AI-FIRST.md, P1.7).

    draw_suite.py --families <dir> --seed <int> --per-family <n> --out <suite dir>
                  [--python-out <suite dir>] [--rust-out <suite dir>] [--oracle-out <dir>] [--only <id,id>]
    draw_suite.py --families <dir> --list

A family is a folder `<dir>/<family-id>/` holding `family.json`, `expected.py` and template files with
`{{name}}` or `{{name.field}}` holes (see `Tools/FrogletEvals/blind/README.md`, the normative description of the
format). Each drawn instance becomes a task folder `tasks/<family-id>-<seed>-<k>/` that the frozen harness reads
as it reads `suites/froglet-core`. The same seed always draws the same suite.

`--oracle-out` writes a second suite whose reference solutions are the output `expected.py` computes, printed
line by line, and a scripted model whose answers are each instance's reference with its driver appended: a run
of that model on that suite passes every task exactly when every reference prints what `expected.py` says.

Standard library only. Exit code 0 on success, 2 when a family or an option is refused (the message names why).
"""

import argparse
import importlib.util
import itertools
import json
import os
import random
import re
import shutil
import sys

AREAS = ("values", "functions", "null-errors", "collections", "strings", "classes", "interfaces", "async",
         "modules", "io")

HOLE = re.compile(r"\{\{\s*([A-Za-z_][A-Za-z0-9_]*)(?:\.([A-Za-z_][A-Za-z0-9_]*))?\s*\}\}")
WRONG = re.compile(r"^wrong-[a-z0-9-]+\.(flet|py|rs)$")
WRONG_LANGUAGE = {"flet": "froglet", "py": "python", "rs": "rust"}

# Template file of a family -> (language, name of the file in the task folder).
FIXED_TEMPLATES = {
    "statement.md": ("froglet", "prompt.md"),
    "reference.flet": ("froglet", "solution.flet"),
    "driver.flet": ("froglet", "driver.flet"),
    "task.json": ("froglet", "task.json"),
    "statement.py.md": ("python", "prompt.md"),
    "reference.py": ("python", "solution.py"),
    "driver.py": ("python", "driver.py"),
    "statement.rs.md": ("rust", "prompt.md"),
    "reference.rs": ("rust", "solution.rs"),
    "driver.rs": ("rust", "driver.rs"),
}
REQUIRED = {"froglet": ("statement.md", "reference.flet"), "python": ("statement.py.md", "reference.py"),
            "rust": ("statement.rs.md", "reference.rs")}
TWIN_FLAG = {"python": "python_twin", "rust": "rust_twin"}
TWIN_NAME = {"python": "Python", "rust": "Rust"}
NOT_TEMPLATES = {"family.json", "expected.py"}
MAX_NESTING = 4
ENUMERATION_LIMIT = 100_000
SCRIPTS = os.path.dirname(os.path.abspath(__file__))
SUITES = os.path.join(os.path.dirname(SCRIPTS), "suites")
MARKER = "==== checks ===="


class FamilyError(Exception):
    """A family, or a request, that cannot be drawn; the message says why."""


def read_text(path):
    with open(path, encoding="utf-8") as file:
        return file.read().replace("\r\n", "\n")


def write_text(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as file:
        file.write(text)


# ---------------------------------------------------------------------------------------------------- loading


class Family:
    """One family: its declaration, its templates and its `expected` function."""

    def __init__(self, folder):
        self.folder = folder
        self.id = os.path.basename(os.path.normpath(folder))
        declaration_path = os.path.join(folder, "family.json")
        if not os.path.isfile(declaration_path):
            raise FamilyError(f"Family '{self.id}': no family.json in {folder}.")
        try:
            declaration = json.loads(read_text(declaration_path))
        except json.JSONDecodeError as error:
            raise FamilyError(f"Family '{self.id}': family.json is not valid JSON: {error}.") from None
        self.declaration = declaration
        self._check_declaration()
        self.parameters = {name: values_of(self.id, name, spec) for name, spec in declaration["parameters"].items()}
        self.constraints = self._read_constraints()
        self.templates = self._read_templates()
        self.expected = self._load_expected()
        self._check_holes()

    @property
    def area(self):
        return self.declaration["area"]

    @property
    def python_twin(self):
        return self.declaration["python_twin"]

    @property
    def rust_twin(self):
        return self.declaration.get("rust_twin", False)

    def twin(self, language):
        return self.python_twin if language == "python" else self.rust_twin

    def _check_declaration(self):
        d = self.declaration
        for key in ("id", "area", "python_twin", "parameters"):
            if key not in d:
                raise FamilyError(f"Family '{self.id}': family.json has no '{key}'.")
        if d["id"] != self.id:
            raise FamilyError(f"Family '{self.id}': family.json says id '{d['id']}', but its folder is '{self.id}'.")
        if not re.fullmatch(r"[a-z][a-z0-9]*(-[a-z0-9]+)+", self.id):
            raise FamilyError(f"Family '{self.id}': an id is lower-case words joined by '-', at least two words.")
        if d["area"] not in AREAS:
            raise FamilyError(f"Family '{self.id}': area '{d['area']}' is not one of {', '.join(AREAS)}.")
        if not isinstance(d["python_twin"], bool):
            raise FamilyError(f"Family '{self.id}': python_twin must be true or false.")
        if not isinstance(d.get("rust_twin", False), bool):
            raise FamilyError(f"Family '{self.id}': rust_twin must be true or false.")
        if not isinstance(d["parameters"], dict) or not d["parameters"]:
            raise FamilyError(f"Family '{self.id}': parameters must be a non-empty object of named parameters.")
        unknown = set(d) - {"id", "area", "python_twin", "rust_twin", "parameters", "constraints", "description"}
        if unknown:
            raise FamilyError(f"Family '{self.id}': family.json has unknown keys: {', '.join(sorted(unknown))}.")

    def _read_constraints(self):
        constraints = []
        for index, pair in enumerate(self.declaration.get("constraints", [])):
            if not isinstance(pair, dict) or len(pair) != 2:
                raise FamilyError(f"Family '{self.id}': constraint {index + 1} must name exactly two parameters.")
            for name, value in pair.items():
                if name not in self.parameters:
                    raise FamilyError(f"Family '{self.id}': constraint {index + 1} names '{name}', which is not a parameter.")
                if value not in [key_of(v) for v in self.parameters[name]]:
                    raise FamilyError(f"Family '{self.id}': constraint {index + 1} gives '{name}' the value {value!r}, which it cannot take.")
            constraints.append(pair)
        return constraints

    def _read_templates(self):
        templates = {}
        for name in sorted(os.listdir(self.folder)):
            path = os.path.join(self.folder, name)
            if name in NOT_TEMPLATES or name == "__pycache__":
                continue
            if not os.path.isfile(path):
                raise FamilyError(f"Family '{self.id}': '{name}' is a folder; a family holds files only.")
            if name in FIXED_TEMPLATES:
                language, target = FIXED_TEMPLATES[name]
            elif WRONG.match(name):
                language, target = WRONG_LANGUAGE[name.rsplit(".", 1)[1]], name
            else:
                raise FamilyError(f"Family '{self.id}': '{name}' is not a file of the format (README, 'A family').")
            templates[name] = (language, target, read_text(path))
        for language, names in REQUIRED.items():
            if language in TWIN_FLAG and not self.twin(language):
                if any(lang == language for lang, _, _ in templates.values()):
                    raise FamilyError(f"Family '{self.id}': it has {TWIN_NAME[language]} files but "
                                      f"{TWIN_FLAG[language]} is false.")
                continue
            for name in names:
                if name not in templates:
                    raise FamilyError(f"Family '{self.id}': {name} is missing.")
        return templates

    def _load_expected(self):
        path = os.path.join(self.folder, "expected.py")
        if not os.path.isfile(path):
            raise FamilyError(f"Family '{self.id}': expected.py is missing.")
        spec = importlib.util.spec_from_file_location(f"blind_expected_{self.id.replace('-', '_')}", path)
        module = importlib.util.module_from_spec(spec)
        writes_bytecode = sys.dont_write_bytecode
        sys.dont_write_bytecode = True  # no __pycache__ left in the families
        try:
            spec.loader.exec_module(module)
        finally:
            sys.dont_write_bytecode = writes_bytecode
        if not callable(getattr(module, "expected", None)):
            raise FamilyError(f"Family '{self.id}': expected.py defines no function expected(params).")
        return module.expected

    def _check_holes(self):
        used = set()
        sources = [(name, text) for name, (_, _, text) in self.templates.items()]
        for parameter, values in self.parameters.items():
            for value in values:
                if isinstance(value, dict):
                    for field, text in value.items():
                        if isinstance(text, str):
                            sources.append((f"parameter '{parameter}' (value '{value['id']}', field '{field}')", text))
        for where, text in sources:
            for match in HOLE.finditer(text):
                name, field = match.group(1), match.group(2)
                if name not in self.parameters:
                    raise FamilyError(f"Family '{self.id}': the hole {match.group(0)} in {where} names no parameter "
                                      f"(parameters: {', '.join(self.parameters)}).")
                values = self.parameters[name]
                objects = isinstance(values[0], dict)
                if objects and field is None:
                    raise FamilyError(f"Family '{self.id}': the hole {match.group(0)} in {where} names the object "
                                      f"parameter '{name}' without a field; write {{{{{name}.<field>}}}}.")
                if not objects and field is not None:
                    raise FamilyError(f"Family '{self.id}': the hole {match.group(0)} in {where} asks for a field of "
                                      f"'{name}', whose values are not objects.")
                if objects and any(field not in value for value in values):
                    raise FamilyError(f"Family '{self.id}': the hole {match.group(0)} in {where} asks for field "
                                      f"'{field}', which a value of '{name}' lacks.")
                used.add(name)
        for name in self.parameters:
            if name not in used:
                raise FamilyError(f"Family '{self.id}': the parameter '{name}' has no hole in any template "
                                  f"({', '.join(self.templates)}).")

    # ------------------------------------------------------------------------------------------- drawing

    def allowed(self, params):
        for pair in self.constraints:
            if all(key_of(params[name]) == value for name, value in pair.items()):
                return False
        return True

    def combinations(self):
        """Every allowed combination, in a fixed order, or None when there are more than ENUMERATION_LIMIT."""
        total = 1
        for values in self.parameters.values():
            total *= len(values)
        if total > ENUMERATION_LIMIT:
            return None
        names = list(self.parameters)
        result = []
        for chosen in itertools.product(*(self.parameters[name] for name in names)):
            params = dict(zip(names, chosen))
            if self.allowed(params):
                result.append(params)
        return result

    def distinct_instances(self):
        """How many allowed combinations print different expected outputs (None: too many to count)."""
        combinations = self.combinations()
        if combinations is None:
            return None
        return len({self.expected_output(params) for params in combinations})

    def expected_output(self, params):
        result = self.expected(params)
        if not isinstance(result, str):
            raise FamilyError(f"Family '{self.id}': expected() returned {type(result).__name__}, not str.")
        lines = [line.rstrip() for line in result.replace("\r\n", "\n").split("\n")]
        while lines and not lines[-1]:
            lines.pop()
        if not lines:
            raise FamilyError(f"Family '{self.id}': expected() returned no line for {describe(params)}.")
        return "\n".join(lines)

    def draw(self, seed, count):
        """`count` combinations with pairwise different expected outputs, the same ones for the same seed."""
        rng = random.Random(f"{seed}/{self.id}")
        names = list(self.parameters)
        drawn, outputs, seen = [], set(), set()
        attempts = 0
        while len(drawn) < count:
            attempts += 1
            if attempts > 2000 * count:
                raise FamilyError(f"Family '{self.id}': could not draw {count} instances with different outputs "
                                  f"(found {len(drawn)}).")
            params = {name: rng.choice(self.parameters[name]) for name in names}
            key = tuple(key_of(params[name]) for name in names)
            if key in seen or not self.allowed(params):
                seen.add(key)
                continue
            seen.add(key)
            output = self.expected_output(params)
            if output in outputs:
                continue
            outputs.add(output)
            drawn.append(params)
        return drawn

    def render(self, params):
        """The task files of one instance: {language: {file name: text}}."""
        files = {"froglet": {}, "python": {}, "rust": {}}
        for name, (language, target, text) in self.templates.items():
            files[language][target] = fill(text, params, f"{self.id}/{name}")
        return files


def values_of(family, name, spec):
    if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", name):
        raise FamilyError(f"Family '{family}': '{name}' is not a valid parameter name.")
    if isinstance(spec, dict):
        if set(spec) != {"range"} or not isinstance(spec["range"], list) or len(spec["range"]) != 2 \
                or not all(isinstance(bound, int) for bound in spec["range"]):
            raise FamilyError(f"Family '{family}': parameter '{name}' must be a list of values or {{\"range\": [low, high]}}.")
        low, high = spec["range"]
        if high < low:
            raise FamilyError(f"Family '{family}': parameter '{name}' has an empty range.")
        return list(range(low, high + 1))
    if not isinstance(spec, list) or not spec:
        raise FamilyError(f"Family '{family}': parameter '{name}' must be a non-empty list of values or a range.")
    kinds = {type(value) for value in spec}
    if len(kinds) != 1 or kinds.pop() not in (str, int, dict):
        raise FamilyError(f"Family '{family}': the values of '{name}' must all be strings, all integers or all objects.")
    if isinstance(spec[0], dict):
        for value in spec:
            if not isinstance(value.get("id"), str):
                raise FamilyError(f"Family '{family}': every object value of '{name}' needs a string 'id'.")
            if set(value) != set(spec[0]):
                raise FamilyError(f"Family '{family}': the object values of '{name}' must have the same fields "
                                  f"('{value['id']}' differs from '{spec[0]['id']}').")
    keys = [key_of(value) for value in spec]
    if len(set(keys)) != len(keys):
        raise FamilyError(f"Family '{family}': parameter '{name}' lists a value twice.")
    return spec


def key_of(value):
    return value["id"] if isinstance(value, dict) else value


def describe(params):
    return ", ".join(f"{name}={key_of(value)}" for name, value in params.items())


def fill(text, params, where):
    def one(match):
        value = params[match.group(1)]
        if match.group(2) is not None:
            value = value[match.group(2)]
        return str(value)

    for _ in range(MAX_NESTING + 1):
        if not HOLE.search(text):
            return text
        text = HOLE.sub(one, text)
    raise FamilyError(f"{where}: holes are still left after {MAX_NESTING} rounds of filling (a value names itself?).")


def load_families(folder, only=None):
    if not os.path.isdir(folder):
        raise FamilyError(f"'{folder}' is not a folder of families.")
    families = []
    for name in sorted(os.listdir(folder)):
        if os.path.isdir(os.path.join(folder, name)) and name != "__pycache__":
            if only is None or name in only:
                families.append(Family(os.path.join(folder, name)))
    if only is not None:
        missing = set(only) - {family.id for family in families}
        if missing:
            raise FamilyError(f"No family named {', '.join(sorted(missing))} in {folder}.")
    if not families:
        raise FamilyError(f"'{folder}' holds no family.")
    return families


# ---------------------------------------------------------------------------------------------------- writing


def copy_settings(source, target, name):
    """suite.json (renamed) and the conditions that need no context file, from one of the repository's suites."""
    settings = json.loads(read_text(os.path.join(source, "suite.json")))
    settings["name"] = name
    write_text(os.path.join(target, "suite.json"), json.dumps(settings, indent=2, ensure_ascii=False) + "\n")
    conditions = os.path.join(source, "conditions")
    for condition in sorted(os.listdir(conditions)):
        text = read_text(os.path.join(conditions, condition))
        if all(item.startswith("@") for item in json.loads(text).get("context", [])):
            write_text(os.path.join(target, "conditions", condition), text)


def prepare(folder):
    if os.path.exists(folder) and (not os.path.isdir(folder) or os.listdir(folder)):
        raise FamilyError(f"'{folder}' exists and is not empty: a drawn suite is never written over another.")
    os.makedirs(folder, exist_ok=True)


def flet_string(text):
    return '"' + text.replace("\\", "\\\\").replace('"', '\\"').replace("$", "\\$").replace("\t", "\\t") + '"'


def draw_suite(families, seed, per_family, out, python_out=None, oracle_out=None, rust_out=None):
    """Writes the suites; returns the list of (instance id, family, params)."""
    if per_family < 1:
        raise FamilyError("--per-family must be at least 1.")
    instances = []
    for family in families:
        for k, params in enumerate(family.draw(seed, per_family)):
            instances.append((f"{family.id}-{seed}-{k}", family, params))

    prepare(out)
    copy_settings(os.path.join(SUITES, "froglet-core"), out, f"froglet-blind-{seed}")
    if python_out:
        prepare(python_out)
        copy_settings(os.path.join(SUITES, "python-core"), python_out, f"python-blind-{seed}")
        shutil.copyfile(os.path.join(SUITES, "python-core", "grade.py"), os.path.join(python_out, "grade.py"))
    if rust_out:
        prepare(rust_out)
        copy_settings(os.path.join(SUITES, "rust-core"), rust_out, f"rust-blind-{seed}")
        shutil.copyfile(os.path.join(SUITES, "rust-core", "grade.py"), os.path.join(rust_out, "grade.py"))
    if oracle_out:
        prepare(oracle_out)
        copy_settings(os.path.join(SUITES, "froglet-core"), os.path.join(oracle_out, "suite"), f"froglet-blind-oracle-{seed}")
        write_text(os.path.join(oracle_out, "oracle.json"),
                   json.dumps({"name": "blind-oracle", "kind": "scripted", "answers": "answers"}, indent=2) + "\n")

    manifest = []
    for instance_id, family, params in instances:
        files = family.render(params)
        output = family.expected_output(params)
        record = {"id": instance_id, "family": family.id, "area": family.area,
                  "params": {name: key_of(value) for name, value in params.items()}}
        manifest.append(record)
        targets = [("froglet", out)] + ([("python", python_out)] if python_out and family.python_twin else []) \
            + ([("rust", rust_out)] if rust_out and family.rust_twin else [])
        for language, suite in targets:
            folder = os.path.join(suite, "tasks", instance_id)
            for name, text in sorted(files[language].items()):
                write_text(os.path.join(folder, name), text)
            write_text(os.path.join(folder, "expected.txt"), output + "\n")
            write_text(os.path.join(folder, "params.json"), json.dumps(record, indent=2) + "\n")
        if oracle_out:
            folder = os.path.join(oracle_out, "suite", "tasks", instance_id)
            write_text(os.path.join(folder, "prompt.md"), files["froglet"]["prompt.md"])
            write_text(os.path.join(folder, "solution.flet"),
                       "".join(f"print({flet_string(line)})\n" for line in output.split("\n")))
            if "task.json" in files["froglet"]:
                write_text(os.path.join(folder, "task.json"), files["froglet"]["task.json"])
            program = files["froglet"]["solution.flet"].rstrip() + "\n"
            if "driver.flet" in files["froglet"]:
                program += "\n" + files["froglet"]["driver.flet"].rstrip() + "\n"
            write_text(os.path.join(oracle_out, "answers", instance_id + ".md"), f"```froglet\n{program}```\n")

    record = {"seed": seed, "per_family": per_family, "instances": manifest}
    write_text(os.path.join(out, "draw.json"), json.dumps(record, indent=2) + "\n")
    if python_out:
        twins = [entry for entry in manifest if entry["id"] in
                 {i for i, f, _ in instances if f.python_twin}]
        write_text(os.path.join(python_out, "draw.json"),
                   json.dumps({"seed": seed, "per_family": per_family, "instances": twins}, indent=2) + "\n")
    if rust_out:
        twins = [entry for entry in manifest if entry["id"] in
                 {i for i, f, _ in instances if f.rust_twin}]
        write_text(os.path.join(rust_out, "draw.json"),
                   json.dumps({"seed": seed, "per_family": per_family, "instances": twins}, indent=2) + "\n")
    return instances


def list_families(families, stream):
    for area in AREAS:
        members = [family for family in families if family.area == area]
        if not members:
            continue
        print(f"{area}:", file=stream)
        for family in members:
            count = family.distinct_instances()
            shown = "more than %d combinations" % ENUMERATION_LIMIT if count is None else f"{count} instances"
            twin = (", Python twin" if family.python_twin else "") + (", Rust twin" if family.rust_twin else "")
            print(f"  {family.id}: {shown}{twin}", file=stream)
    missing = [area for area in AREAS if not any(family.area == area for family in families)]
    if missing:
        print(f"areas with no family: {', '.join(missing)}", file=stream)


def main(argv=None):
    parser = argparse.ArgumentParser(description="Draws a blind frog-evals suite from task families.")
    parser.add_argument("--families", required=True, help="folder of family folders")
    parser.add_argument("--list", action="store_true", help="print the families per area and stop")
    parser.add_argument("--seed", type=int)
    parser.add_argument("--per-family", type=int, dest="per_family")
    parser.add_argument("--out", help="the Froglet suite to write (must not exist, or be empty)")
    parser.add_argument("--python-out", dest="python_out", help="the Python suite of the twin families")
    parser.add_argument("--rust-out", dest="rust_out", help="the Rust suite of the twin families")
    parser.add_argument("--oracle-out", dest="oracle_out", help="a suite and a scripted model that check expected.py")
    parser.add_argument("--only", help="comma-separated family ids to draw from")
    args = parser.parse_args(argv)
    try:
        only = [part.strip() for part in args.only.split(",") if part.strip()] if args.only else None
        families = load_families(args.families, only)
        if args.list:
            list_families(families, sys.stdout)
            return 0
        if args.seed is None or args.per_family is None or not args.out:
            raise FamilyError("--seed, --per-family and --out are needed to draw (or --list).")
        instances = draw_suite(families, args.seed, args.per_family, args.out, args.python_out, args.oracle_out,
                               args.rust_out)
    except FamilyError as error:
        print(f"draw_suite: {error}", file=sys.stderr)
        return 2
    twins = sum(1 for _, family, _ in instances if family.python_twin)
    rust_twins = sum(1 for _, family, _ in instances if family.rust_twin)
    print(f"{len(instances)} instances from {len(families)} families, seed {args.seed}, written to {args.out}"
          + (f"; {twins} Python twins to {args.python_out}" if args.python_out else "")
          + (f"; {rust_twins} Rust twins to {args.rust_out}" if args.rust_out else "")
          + (f"; oracle check to {args.oracle_out}" if args.oracle_out else ""))
    return 0


if __name__ == "__main__":
    sys.exit(main())
