"""Check the texts given to a model before a Froglet task (Tools/FrogletEvals/text/*.md).

Every rule line (a list item outside a code block) ends with a tag that ties it to verified code:
  <!-- ex: <task id> -->               a folder of suites/froglet-usage/tasks/
  <!-- doc: <path>#<heading or line> --> a file of the repository; only in interfaces.md
No line names another programming language or framework. A text stays under 150 lines.

  py -I Tools/FrogletEvals/scripts/check_text.py Tools/FrogletEvals/text/*.md
  py -I Tools/FrogletEvals/scripts/check_text.py --write-contexts

--write-contexts checks froglet-rules.md and froglet-examples.md, then copies them without their tags into
suites/froglet-core/context/, the folder the harness's conditions read. Exit code: 0 clean, 1 on any error.
Standard library only.
"""

import argparse
import glob
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
EVALS = os.path.dirname(HERE)
DEFAULT_REPO = os.path.dirname(os.path.dirname(EVALS))
DEFAULT_TASKS = os.path.join(EVALS, "suites", "froglet-usage", "tasks")
DEFAULT_TEXT = os.path.join(EVALS, "text")
DEFAULT_CONTEXT = os.path.join(EVALS, "suites", "froglet-core", "context")

CONTEXT_TEXTS = ["froglet-rules.md", "froglet-examples.md"]
DOC_TAG_FILE = "interfaces.md"
MAX_LINES = 150

RULE_LINE = re.compile(r"^\s*(?:[-*+]|\d+[.)])\s+")
FENCE = re.compile(r"^\s*```")
ANY_TAG = re.compile(r"\s*<!--.*?-->")
EX_TAG = re.compile(r"<!--\s*ex:\s*([^\s>]+)\s*-->\s*$")
DOC_TAG = re.compile(r"<!--\s*doc:\s*([^#>]+?)\s*(?:#\s*([^>]*?))?\s*-->\s*$")
LANGUAGES = re.compile(
    r"(?<![\w#])(?:Kotlin|Python|JavaScript|TypeScript|Swift|Rust|Java|React|JSX|Tailwind)(?![\w#])|(?<![\w#])C#",
    re.IGNORECASE)


def _doc_error(repo_root, path, anchor):
    full = os.path.join(repo_root, path.replace("/", os.sep))
    if not os.path.isfile(full):
        return "doc tag names no file of the repository: %s" % path
    if not anchor:
        return None
    with open(full, encoding="utf-8", errors="replace") as f:
        lines = f.read().split("\n")
    if anchor.isdigit():
        if not 1 <= int(anchor) <= len(lines):
            return "doc tag names line %s, but %s has %d lines" % (anchor, path, len(lines))
        return None
    wanted = anchor.lower()
    if not any(wanted in line.lower() for line in lines):
        return "doc tag names '%s', which %s does not contain" % (anchor, path)
    return None


def check_file(path, tasks_dir=DEFAULT_TASKS, repo_root=DEFAULT_REPO):
    """Return the errors of one text, each as 'file:line: message'."""
    with open(path, encoding="utf-8") as f:
        lines = f.read().split("\n")
    if lines and lines[-1] == "":
        lines.pop()
    name = os.path.basename(path)
    errors = []
    if len(lines) >= MAX_LINES:
        errors.append("%s:%d: the text has %d lines; it must stay under %d" % (path, len(lines), len(lines), MAX_LINES))
    in_code = False
    for number, line in enumerate(lines, 1):
        where = "%s:%d: " % (path, number)
        language = LANGUAGES.search(ANY_TAG.sub("", line))
        if language:
            errors.append(where + "names another language or framework: %s" % language.group(0))
        if FENCE.match(line):
            in_code = not in_code
            continue
        if in_code or not RULE_LINE.match(line):
            continue
        ex = EX_TAG.search(line)
        doc = DOC_TAG.search(line)
        if ex:
            task = ex.group(1)
            if not os.path.isdir(os.path.join(tasks_dir, task)):
                errors.append(where + "ex tag names no task of froglet-usage: %s" % task)
        elif doc:
            if name != DOC_TAG_FILE:
                errors.append(where + "a doc tag is allowed only in %s; tie this rule to an example" % DOC_TAG_FILE)
            else:
                problem = _doc_error(repo_root, doc.group(1).strip(), (doc.group(2) or "").strip())
                if problem:
                    errors.append(where + problem)
        else:
            errors.append(where + "rule line with no tag (<!-- ex: <task id> --> at the end)")
    return errors


def strip_tags(text):
    return "\n".join(ANY_TAG.sub("", line).rstrip() for line in text.split("\n"))


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("files", nargs="*", help="texts to check (globs are expanded)")
    parser.add_argument("--write-contexts", action="store_true",
                        help="check the two general texts, then copy them without tags into the context folder")
    parser.add_argument("--tasks-dir", default=DEFAULT_TASKS)
    parser.add_argument("--repo-root", default=DEFAULT_REPO)
    parser.add_argument("--text-dir", default=DEFAULT_TEXT)
    parser.add_argument("--context-dir", default=DEFAULT_CONTEXT)
    args = parser.parse_args(argv)

    files = []
    for item in args.files:
        files.extend(sorted(glob.glob(item)) if any(c in item for c in "*?[") else [item])
    if args.write_contexts:
        files.extend(os.path.join(args.text_dir, n) for n in CONTEXT_TEXTS)
    if not files:
        parser.error("no text to check")

    errors = []
    for path in dict.fromkeys(files):
        if not os.path.isfile(path):
            errors.append("%s: no such file" % path)
            continue
        errors.extend(check_file(path, args.tasks_dir, args.repo_root))
    for error in errors:
        print(error)
    if errors:
        print("FAILED: %d error(s)" % len(errors))
        return 1

    if args.write_contexts:
        os.makedirs(args.context_dir, exist_ok=True)
        for n in CONTEXT_TEXTS:
            with open(os.path.join(args.text_dir, n), encoding="utf-8") as f:
                text = strip_tags(f.read())
            target = os.path.join(args.context_dir, n)
            with open(target, "w", encoding="utf-8", newline="\n") as f:
                f.write(text)
            print("wrote %s" % target)
    print("ok: %d text(s) checked" % len(dict.fromkeys(files)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
