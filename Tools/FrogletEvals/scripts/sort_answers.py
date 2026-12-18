"""Sort the stored answers of frog-evals by the kind of their failure (step P1.1 of DESIGN-AI-FIRST.md).

Usage:
    sort_answers.py <evals-out dir> [--exclude-suite <name>]... --report <file.md> --unclear <file.jsonl>

Reads every `results.jsonl` under the folder (layout: Tools/FrogletEvals/README.md) and, for a failed first answer,
the first diagnostic of `attempts/<condition>/<task>/t<trial>-r1.feedback.txt`. Each first answer gets a kind of
section 4 (A to I), `pass`, `none` (no diagnostic at all: not answered, empty, timeout, grader crash), `unsorted`
(sorted by hand into none of the kinds) or `unclear` (neither the code, the message nor the hand table decides).

Left out of the answers: the `reference` model (the task's own solution) and suites in another language
(`python-core`); their records are only used to estimate the tokens of a text. The `froglet-exam` suite is kept apart
and sorted by its first code alone: its feedback files are never opened (counts only).

Standard library only. Windows: `py -I`; Linux: `python3 -I` (also as `python3 -I - <args> < sort_answers.py`).
"""

import argparse
import json
import os
import re
import statistics
import sys
from collections import Counter, defaultdict

KINDS = ["A", "B", "C", "D", "E", "F", "G", "H", "I"]
OTHER = ["none", "unsorted", "unclear"]
FORMS = ["bare", "kotlin-diff", "skill", "skill-check"]
FORM_NAMES = {"bare": "bare (no text)", "kotlin-diff": "kotlin-diff", "skill": "skill",
              "skill-check": "skill, compiler feedback (first answer)"}
REPAIR_KINDS = {"A"}
LANGUAGE_KINDS = {"B", "C", "D", "E", "F", "G", "H"}
MODEL_KINDS = {"I"}
EXAM_PREFIX = "froglet-exam"

# A code that decides the kind by itself (section 4, appendix A).
CODE_KINDS = {
    "FLET2503": "F",  # T1: s[i] on a String, at run time
    "FLET2502": "F",  # T5: map[k] on a missing key, at run time
    "FLET2001": "F",  # T6: "n=" + n with a var, at run time
    "FLET2005": "F",  # T7: untyped lambda, at run time
    "FLET2006": "F",  # T7
    "FLET2032": "F",  # a Future failed and nothing awaited it
    "FLET3002": "C",  # T3: substring(start, length)
    "FLET1405": "A",  # T8: field default
    "FLET1472": "A",  # 'as' between numbers: Int(x)
    "FLET1258": "D",  # Result<T, E>
    "FLET1409": "D",  # value method equals(other: T): Bool
    "FLET1446": "D",  # super(...) on the built-in Error
    "FLET1234": "D",  # a variable needs an initializer or an optional type
    "FLET1219": "B",  # for-in over a String
}

# Froglet's own spelling of a name other languages write differently (kind A), and names Froglet lacks (kind B).
SPELLED_TYPES = {"Boolean", "Long", "Unit", "val", "let", "Fun", "Integer", "Double", "Short", "Byte"}
SPELLED_MEMBERS = {"size", "count", "toLowerCase", "toUpperCase", "lowercase", "uppercase", "lower", "upper", "put",
                   "toInt", "toString", "isEmpty", "push", "append"}
MISSING_MEMBERS = {"split", "keys", "values", "insert"}

# (code, pattern on the message, kind): first match wins, after CODE_KINDS.
MESSAGE_RULES = [
    ("FLET1214", re.compile(r"^Unknown type '(\w+)'"), lambda m: "A" if m.group(1) in SPELLED_TYPES else None),
    ("FLET1213", re.compile(r"^Undefined native (?:method|property) '(\w+)'"),
     lambda m: "A" if m.group(1) in SPELLED_MEMBERS else "B" if m.group(1) in MISSING_MEMBERS else None),
    ("FLET1215", re.compile(r"'(?:List|Map|Set)<Any(?:, Any)?>'"), lambda m: "A"),  # T8: [] on a typed local
    ("FLET1217", re.compile(r"returns '(?:List|Map|Set)<.*'(?:List|Map|Set)<Any"), lambda m: "A"),  # T8
    ("FLET1217", re.compile(r"Future<|Stream<"), lambda m: "D"),  # async functions and streams
    ("FLET1103", re.compile(r"^Expected IdentifierToken, found OpenParenthesisToken"), lambda m: "A"),  # (T) -> R
    ("FLET1103", re.compile(r"^Expected IdentifierToken, found ClassKeyword"), lambda m: "A"),  # enum class
    ("FLET1101", re.compile(r"is a keyword and cannot name a record field"), lambda m: "D"),  # record body
    ("FLET1224", re.compile(r"found 'String' and 'String'"), lambda m: "B"),  # String comparison
    ("FLET1218", re.compile(r"^Type 'List<.*>' has no method 'get'"), lambda m: "A"),  # xs[i]
]

# Answers sorted by hand (key: "<run folder>|<condition>|<task>|<trial>"), read on 2026-12-17 from the runs of
# 2026-12-16. No exam answer is in this table.
MANUAL = {
    # Enum payloads written with labels, `Num(value: Int)`: Froglet writes `Num(Int)`.
    "20261216-sonnet/froglet|kotlin-diff|enums-expression|1": ("A", "enum payload with labels"),
    "20261216-wide/haiku|kotlin-diff|enums-stack-machine|1": ("A", "enum payload with labels"),
    "20261216-wide/haiku|kotlin-diff|errors-result-settings|1": ("A", "enum payload with labels"),
    "20261216-haiku45/wide|kotlin-diff|errors-result-settings|1": ("A", "enum payload with labels"),
    # A local assigned before any declaration (`n = ...`): Froglet writes `var n = ...`.
    "20261216-sonnet/froglet|kotlin-diff|nullable-greeting|1": ("A", "assignment that should declare"),
    "20261216-haiku/froglet|kotlin-diff|nullable-greeting|1": ("A", "assignment that should declare"),
    "20261216-wide/haiku|kotlin-diff|lists-rotate|1": ("A", "assignment that should declare"),
    "20261216-wide/haiku|kotlin-diff|maps-group-by-length|1": ("A", "assignment that should declare"),
    "20261216-wide/haiku|kotlin-diff|maps-merge-counts|1": ("A", "assignment that should declare"),
    "20261216-wide/haiku|kotlin-diff|nullable-nested-lookup|1": ("A", "assignment that should declare"),
    "20261216-wide/haiku|kotlin-diff|nullable-parse-flag|1": ("A", "assignment that should declare"),
    "20261216-haiku45/wide|kotlin-diff|strings-extract-numbers|1": ("A", "assignment that should declare"),
    # A local declared `name: Type = ...` without `var`.
    "20261216-haiku45/wide|kotlin-diff|maps-group-by-length|1": ("A", "local declared without var"),
    "20261216-haiku45/wide|kotlin-diff|maps-invert-first-key|1": ("A", "local declared without var"),
    "20261216-haiku45/wide|kotlin-diff|nullable-nested-lookup|1": ("A", "local declared without var"),
    # A field read without `this.` (T9).
    "20261216-haiku45/core|skill|classes-shapes|1": ("A", "field without this. (T9)"),
    "20261216-wide/haiku|kotlin-diff|classes-ring-buffer|1": ("A", "field without this. (T9)"),
    "20261216-haiku45/wide|kotlin-diff|classes-payroll|1": ("A", "field without this. (T9)"),
    "20261216-haiku45/wide|skill|classes-ticket-counter|1": ("A", "static field without its class name (T9)"),
    # Other spellings of what Froglet has under one other text.
    "20261216-haiku45/core|skill|lambdas-counter|1": ("A", "function type written Void -> Int"),
    "20261216-wide/haiku|kotlin-diff|classes-payroll|1": ("A", "open class: Froglet has no open"),
    "20261216-haiku45/wide|kotlin-diff|classes-ticket-counter|1": ("A", "companion object: Froglet writes static"),
    "20261216-haiku45/wide|kotlin-diff|generics-max-by|1": ("A", "fun <T> f: Froglet writes fun f<T>"),
    "20261216-haiku45/wide|kotlin-diff|generics-pair-zip|1": ("A", "fun <A, B> f: Froglet writes fun f<A, B>"),
    "20261216-haiku45/wide|skill|generics-max-by|1": ("A", "fun <T> f: Froglet writes fun f<T>"),
    "20261216-wide/haiku|skill|interfaces-discounts|1": ("A", "implements: Froglet writes ':'"),
    "20261216-wide/haiku|skill|interfaces-key-value-store|1": ("A", "implements: Froglet writes ':'"),
    "20261216-haiku45/wide|skill|interfaces-discounts|1": ("A", "implements: Froglet writes ':'"),
    "20261216-haiku45/wide|skill|interfaces-key-value-store|1": ("A", "implements: Froglet writes ':'"),
    "20261216-wide/haiku|kotlin-diff|interfaces-ranked-entries|1": ("A", "interface X extends A, B: Froglet writes ':'"),
    "20261216-wide/haiku|skill|interfaces-ranked-entries|1": ("A", "interface X extends A, B: Froglet writes ':'"),
    "20261216-haiku45/wide|kotlin-diff|interfaces-ranked-entries|1": ("A", "interface X extends A, B: Froglet writes ':'"),
    "20261216-haiku45/wide|kotlin-diff|loops-pascal-row|1": ("A", "Long literal 1L: Froglet's Int"),
    "20261216-haiku45/wide|kotlin-diff|numbers-integer-sqrt|1": ("A", "Long literal 0L: Froglet's Int"),
    "20261216-haiku45/core|kotlin-diff|strings-staircase|1": ("A", "for (n: Int in ...): Froglet writes for (n in ...)"),
    "20261216-wide/haiku|kotlin-diff|maps-letter-counts|1": ("A", "for without parentheses"),
    "20261216-haiku45/core|kotlin-diff|records-move-point|1": ("A", "if with braces as a value: if (a) x else y"),
    "20261216-haiku45/core|kotlin-diff|strings-score-line|1": ("A", "if with braces as a value: if (a) x else y"),
    "20261216-haiku45/wide|kotlin-diff|strings-format-money|1": ("A", "if with braces as a value: if (a) x else y"),
    "20261216-haiku45/wide|kotlin-diff|strings-caesar-shift|1": ("A", "if with braces as a value: if (a) x else y"),
    "20261216-haiku45/wide|kotlin-diff|enums-compass|1": ("A", "Char literal 'L': Froglet's \"L\""),
    "20261216-haiku45/wide|skill|numbers-base-convert|1": ("A", "Char literal '-': Froglet's \"-\""),
    # Something Froglet lacks.
    "20261216-haiku45/wide|skill|strings-extract-numbers|1": ("B", "Char type and arithmetic on characters"),
    "20261216-haiku45/wide|kotlin-diff|strings-split-words|1": ("B", "List + List"),
    # Froglet's own constructs written wrongly.
    "20261216-haiku45/core|kotlin-diff|classes-bank-account|1": ("D", "class field without var"),
    "20261216-haiku45/core|kotlin-diff|classes-shapes|1": ("D", "class field without var"),
    "20261216-wide/haiku|kotlin-diff|classes-money-equality|1": ("D", "class field without var"),
    "20261216-wide/haiku|kotlin-diff|classes-ticket-counter|1": ("D", "class field without var"),
    "20261216-wide/haiku|kotlin-diff|errors-custom-validation|1": ("D", "class field without var"),
    "20261216-wide/haiku|kotlin-diff|interfaces-discounts|1": ("D", "class field without var"),
    "20261216-wide/haiku|kotlin-diff|interfaces-key-value-store|1": ("D", "class field without var"),
    "20261216-haiku45/wide|kotlin-diff|classes-ring-buffer|1": ("D", "class field without var"),
    "20261216-haiku45/wide|kotlin-diff|interfaces-key-value-store|1": ("D", "class field without var"),
    "20261216-haiku45/wide|kotlin-diff|interfaces-discounts|1": ("D", "primary constructor: Froglet writes init"),
    "20261216-haiku/froglet|skill|classes-bank-account|1": ("D", "a field and a method with one name"),
    "20261216-haiku/froglet|skill-check|classes-bank-account|1": ("D", "a field and a method with one name"),
    "20261216-haiku45/core|skill|classes-bank-account|1": ("D", "a field and a method with one name"),
    "20261216-haiku45/wide|kotlin-diff|errors-custom-validation|1": ("D", "record extends Error: a class does"),
    "20261216-haiku45/wide|kotlin-diff|generics-search-tree|1": ("D", "match arm with a block as a value"),
    "20261216-haiku45/wide|kotlin-diff|errors-retry|1": ("E", "writes its own generic Result class"),
    "20261216-haiku45/core|kotlin-diff|errors-parse-number|1": ("E", "writes its own sealed Result"),
    # The model's own mistake.
    "20261216-haiku45/wide|skill|loops-first-pair|1": ("I", "returns String? where the task asks for the text none"),
    # Traps: 0..n excludes n.
    "20261216-haiku/froglet|kotlin-diff|strings-staircase|1": ("C", "1..n excludes n (T2)"),
    "20261216-wide/haiku|kotlin-diff|loops-spiral-order|1": ("C", "right..left step -1 excludes left (T2)"),
    # Not a kind: the stored task was defective (its checks called a function the candidate cannot see).
    "20261216-wide/haiku|kotlin-diff|library-streams-evens|1": ("unsorted", "defective task: checks call streamOf"),
    "20261216-wide/haiku|skill|library-streams-evens|1": ("unsorted", "defective task: checks call streamOf"),
}

# Hand-read cases left to the author (no kind given): key -> question.
AUTHOR = {
    "20261216-wide/haiku|skill|lambdas-memoize|1":
        "An untyped field holding a function, called as this.source(n) (FLET1403): D (own construct written wrongly) "
        "or B (calling a function-valued field is missing)?",
}

DIAGNOSTIC = re.compile(r"\b(FLET\d{4})(?: at line (\d+)(?:, column \d+)?| (in the code that checks your file))?: (.*)")


def kind_of(first_diagnostic_code, passed, outcome=None):
    """The kind a first answer's first code decides alone: "A".."I", "pass", "none" or "unclear"."""
    if passed:
        return "pass"
    if not first_diagnostic_code:
        return "unclear" if outcome == "wrongOutput" else "none"
    return CODE_KINDS.get(first_diagnostic_code, "unclear")


def classify(code, message, passed, outcome=None, in_driver=False):
    """kind_of, refined by the diagnostic's message when the code alone does not decide."""
    kind = kind_of(code, passed, outcome)
    if kind != "unclear" or not code or in_driver:
        return kind
    for rule_code, pattern, decide in MESSAGE_RULES:
        if rule_code != code:
            continue
        match = pattern.search(message or "")
        if match:
            decided = decide(match)
            if decided:
                return decided
    return "unclear"


def first_diagnostic(feedback):
    """(code, message, line, in_driver) of the first diagnostic of a feedback text; Nones when it has none."""
    if not feedback:
        return (None, None, None, False)
    match = DIAGNOSTIC.search(feedback)
    if not match:
        return (None, None, None, False)
    line = int(match.group(2)) if match.group(2) else None
    return (match.group(1), match.group(4).strip(), line, bool(match.group(3)))


def _read_jsonl(path):
    with open(path, encoding="utf-8") as source:
        return [json.loads(line) for line in source if line.strip()]


def _feedback(run, record):
    path = os.path.join(run, "attempts", record["condition"], record["task"], "t%d-r1.feedback.txt" % record["trial"])
    if not os.path.exists(path):
        return None
    with open(path, encoding="utf-8", errors="replace") as source:
        return source.read()


def sort_run_folders(root, manual=None, exclude_suites=None, author=None):
    """Every answer under `root`, sorted. Returns {"answers", "exam", "python", "runs"}."""
    manual = MANUAL if manual is None else manual
    author = AUTHOR if author is None else author
    exclude_suites = exclude_suites or set()
    answers, exam, python, runs = [], [], [], []
    for folder, _dirs, files in sorted(os.walk(root)):
        _dirs.sort()
        if "results.jsonl" not in files:
            continue
        run = os.path.relpath(folder, root).replace(os.sep, "/")
        records = _read_jsonl(os.path.join(folder, "results.jsonl"))
        runs.append((run, len(records)))
        for record in records:
            suite = record.get("suite", "")
            if suite in exclude_suites:
                continue
            rounds = record.get("rounds") or []
            first = rounds[0] if rounds else {}
            outcome = first.get("outcome", "notAnswered")
            passed = outcome == "passed"
            entry = {"run": run, "suite": suite, "model": record.get("model"), "condition": record.get("condition"),
                     "task": record.get("task"), "trial": record.get("trial", 1), "outcome": outcome,
                     "inputTokens": first.get("inputTokens"), "outputTokens": first.get("outputTokens"),
                     "rounds": len(rounds), "solvedAtRound": record.get("solvedAtRound")}
            if not suite.startswith("froglet"):
                python.append(entry)
                continue
            if entry["model"] == "reference":
                continue
            codes = first.get("codes") or []
            if suite.startswith(EXAM_PREFIX):
                # Counts only: the first code, never the feedback or the answer.
                entry["code"] = codes[0] if codes else None
                entry["kind"] = kind_of(entry["code"], passed, outcome)
                entry["sorted_by"] = "code"
                exam.append(entry)
                continue
            code, message, line, in_driver = (None, None, None, False)
            if not passed:
                code, message, line, in_driver = first_diagnostic(_feedback(folder, record))
                if code is None and codes and outcome != "wrongOutput":
                    code = codes[0]
            entry.update({"code": code, "message": message, "line": line, "in_driver": in_driver})
            entry["kind"] = classify(code, message, passed, outcome, in_driver)
            entry["sorted_by"] = "script"
            key = "%s|%s|%s|%s" % (run, entry["condition"], entry["task"], entry["trial"])
            entry["key"] = key
            if entry["kind"] == "unclear" and key in manual:
                entry["kind"], entry["reason"] = manual[key]
                entry["sorted_by"] = "hand"
            elif entry["kind"] == "unclear" and key in author:
                entry["question"] = author[key]
                entry["sorted_by"] = "author"
            answers.append(entry)
    return {"answers": answers, "exam": exam, "python": python, "runs": runs}


def _median(values):
    values = [v for v in values if v is not None]
    return int(round(statistics.median(values))) if values else None


def estimate_text_tokens(answers, python):
    """Tokens of the text per (model, condition).

    With the model's `bare` answers on the same suite: the median, over the tasks both share, of the first round's
    input tokens minus those of `bare` (the same task prompt, the same harness, no text). Without them, against the
    model's `python-core` answers (same prompts, another system line), minus the median gap between `bare` Froglet
    and Python measured on the models that have both.
    """
    first_input = defaultdict(dict)
    for a in answers:
        if a["inputTokens"]:
            first_input[(a["model"], a["condition"], a["suite"])][a["task"]] = a["inputTokens"]
    python_input = defaultdict(dict)
    for p in python:
        if p["inputTokens"] and p["condition"] == "bare":
            python_input[p["model"]][p["task"]] = p["inputTokens"]

    texts = {}
    offsets = []
    for (model, condition, suite), by_task in first_input.items():
        bare = first_input.get((model, "bare", suite))
        if not bare:
            continue
        texts[(model, condition)] = _median([by_task[t] - bare[t] for t in by_task if t in bare])
        if condition == "bare" and python_input.get(model):
            offsets.append(_median([bare[t] - python_input[model][t] for t in bare if t in python_input[model]]))
    offset = _median(offsets) or 0
    for (model, condition, suite), by_task in first_input.items():
        if (model, condition) in texts or not python_input.get(model):
            continue
        shared = [by_task[t] - python_input[model][t] for t in by_task if t in python_input[model]]
        if shared:
            texts[(model, condition)] = _median(shared) - offset
    return texts


def _table(header, rows):
    lines = ["| " + " | ".join(header) + " |", "|" + "|".join("---" for _ in header) + "|"]
    lines += ["| " + " | ".join(str(c) for c in row) + " |" for row in rows]
    return lines


def _pct(part, whole):
    return "%.0f %%" % (100.0 * part / whole) if whole else "-"


def _mean(values):
    values = [v for v in values if v is not None]
    return int(round(sum(values) / len(values))) if values else "-"


def build_report(result):
    answers, exam = result["answers"], result["exam"]
    with_text = [a for a in answers if a["condition"] != "bare"]
    failures = [a for a in with_text if a["kind"] != "pass"]
    unsorted = [a for a in failures if a["kind"] in ("unclear", "unsorted")]
    out = []
    if failures and len(unsorted) * 5 > len(failures):
        out.append("**More than a fifth of the failures are unsorted (%d of %d): section 4 is rewritten first.**"
                   % (len(unsorted), len(failures)))
        out.append("")
    out.append("# P1.1 sort (generated by sort_answers.py)")
    out.append("")
    bare = len(answers) - len(with_text)
    out.append("Answers found: %d (outside the exam, models only). Given with no text (`bare`), left out: %d. "
               "Sorted: %d, of which %d pass and %d fail." % (len(answers), bare, len(with_text),
                                                               len(with_text) - len(failures), len(failures)))
    out.append("")
    out += _table(["Run folder", "Records"], [(r, n) for r, n in result["runs"]])
    out.append("")
    per_set = Counter((a["suite"], a["model"], a["condition"]) for a in answers)
    out += _table(["Suite", "Model", "Form", "Answers"], [(s, m, c, n) for (s, m, c), n in sorted(per_set.items())])
    out.append("")

    columns = KINDS + OTHER
    out.append("## Failures per kind and form of the text (first answers)")
    out.append("")
    rows = []
    for form in FORMS[1:]:
        subset = [a for a in with_text if a["condition"] == form]
        kinds = Counter(a["kind"] for a in subset)
        rows.append([FORM_NAMES[form], len(subset), len(subset) - kinds["pass"]] + [kinds[k] for k in columns])
    total = Counter(a["kind"] for a in with_text)
    rows.append(["**all with a text**", len(with_text), len(failures)] + [total[k] for k in columns])
    out += _table(["Form", "Answers", "Failures"] + columns, rows)
    out.append("")
    out.append("Check: %s = %d failures." % (" + ".join(str(total[k]) for k in columns),
                                             sum(total[k] for k in columns)))
    out.append("")
    rows = []
    for model in sorted({a["model"] for a in with_text}):
        subset = [a for a in with_text if a["model"] == model]
        kinds = Counter(a["kind"] for a in subset)
        rows.append([model, len(subset), len(subset) - kinds["pass"]] + [kinds[k] for k in columns])
    out += _table(["Model", "Answers", "Failures"] + columns, rows)
    out.append("")
    by = Counter(a["sorted_by"] for a in failures)
    out.append("Sorted by the script: %d; by hand: %d; left to the author: %d; still unclear: %d."
               % (by["script"], by["hand"], by["author"], sum(1 for a in failures if a["kind"] == "unclear")
                  - by["author"]))
    out.append("")

    out.append("## Who can remove them")
    out.append("")
    repair = sum(total[k] for k in REPAIR_KINDS)
    language = sum(total[k] for k in LANGUAGE_KINDS)
    model_own = sum(total[k] for k in MODEL_KINDS)
    rest = len(failures) - repair - language - model_own
    out += _table(["Remedy", "Kinds", "Failures", "Share"], [
        ("a repair (`frog fix`)", "A", repair, _pct(repair, len(failures))),
        ("the language or its teaching", "B to H", language, _pct(language, len(failures))),
        ("the model (ordinary feedback)", "I", model_own, _pct(model_own, len(failures))),
        ("none, unsorted, unclear", "-", rest, _pct(rest, len(failures))),
    ])
    out.append("")

    texts = estimate_text_tokens(answers, result["python"])
    out.append("## Tokens of a first answer: text, rest of the input, answer")
    out.append("")
    out += _table(["Model", "Form", "Text tokens (estimate)"],
                  [(m, c, t) for (m, c), t in sorted(texts.items(), key=lambda x: (x[0][0], FORMS.index(x[0][1])
                                                                                     if x[0][1] in FORMS else 9))])
    out.append("")
    rows = []
    for model in sorted({a["model"] for a in answers}):
        for form in FORMS:
            for label, want in (("pass", True), ("fail", False)):
                subset = [a for a in answers if a["model"] == model and a["condition"] == form
                          and (a["kind"] == "pass") == want and a["inputTokens"]]
                if not subset:
                    continue
                text = texts.get((model, form))
                rows.append([model, form, label, len(subset), text if text is not None else "?",
                             _mean([a["inputTokens"] - (text or 0) for a in subset]),
                             _mean([a["outputTokens"] for a in subset])])
    out += _table(["Model", "Form", "First answer", "Attempts", "Text", "Rest of the input (mean)",
                   "Answer (mean)"], rows)
    out.append("")
    rows = []
    for kind in ["pass"] + KINDS + OTHER:
        subset = [a for a in with_text if a["kind"] == kind and a["inputTokens"]]
        if subset:
            rows.append([kind, len(subset), _mean([texts.get((a["model"], a["condition"])) for a in subset]),
                         _mean([a["inputTokens"] - (texts.get((a["model"], a["condition"])) or 0) for a in subset]),
                         _mean([a["outputTokens"] for a in subset])])
    out += _table(["Kind", "Attempts", "Text (mean)", "Rest of the input (mean)", "Answer (mean)"], rows)
    out.append("")

    out.append("## Exam (counts only, by the first code alone)")
    out.append("")
    kinds = Counter(a["kind"] for a in exam)
    out.append("Exam answers: %d; %s." % (len(exam), ", ".join("%s %d" % (k, kinds[k])
                                                              for k in ["pass"] + KINDS + OTHER if kinds[k])))
    out.append("")
    out.append("## Hand-sorted and left to the author")
    out.append("")
    rows = [(a["key"], a.get("code") or a["outcome"], a["kind"], a.get("reason") or a.get("question", ""))
            for a in failures if a["sorted_by"] in ("hand", "author")]
    out += _table(["Answer", "First code", "Kind", "Reason"], rows)
    out.append("")
    return "\n".join(out)


def write_outputs(result, report_path, unclear_path):
    with open(report_path, "w", encoding="utf-8", newline="\n") as report:
        report.write(build_report(result))
    with open(unclear_path, "w", encoding="utf-8", newline="\n") as unclear:
        for a in result["answers"]:
            if a["condition"] == "bare":
                continue  # left out of the sort
            if a["kind"] == "unclear" or a["sorted_by"] in ("hand", "author"):
                fields = ("key", "run", "suite", "model", "condition", "task", "trial", "outcome", "code", "message",
                          "line", "in_driver", "kind", "sorted_by")
                row = {f: a.get(f) for f in fields}
                if a.get("reason"):
                    row["reason"] = a["reason"]
                if a.get("question"):
                    row["question"] = a["question"]
                unclear.write(json.dumps(row) + "\n")


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("root", help="the evals-out folder")
    parser.add_argument("--exclude-suite", action="append", default=[], help="a suite to leave out entirely")
    parser.add_argument("--report", required=True, help="the Markdown report to write")
    parser.add_argument("--unclear", required=True, help="the JSON lines of answers the script cannot sort")
    parser.add_argument("--script-only", action="store_true", help="ignore the hand-sorted table")
    args = parser.parse_args(argv)
    result = sort_run_folders(os.path.expanduser(args.root), manual={} if args.script_only else None,
                              exclude_suites=set(args.exclude_suite), author={} if args.script_only else None)
    write_outputs(result, args.report, args.unclear)
    failures = [a for a in result["answers"] if a["condition"] != "bare" and a["kind"] != "pass"]
    print("answers %d, with a text %d, failures %d, unclear %d, exam %d" % (
        len(result["answers"]), sum(1 for a in result["answers"] if a["condition"] != "bare"), len(failures),
        sum(1 for a in failures if a["kind"] == "unclear"), len(result["exam"])))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
