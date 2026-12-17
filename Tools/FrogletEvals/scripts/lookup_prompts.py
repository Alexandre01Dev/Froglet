#!/usr/bin/env python3
"""lookup_prompts.py: adds to each task's statement the examples a lookup by keyword would fetch (trial Q2).

    lookup_prompts.py --suite <assembled suite> --pack <pack folder> --usage <suites/froglet-usage>
                      [--max-examples 3] [--max-chars 2400] [--dry-run]

For each tasks/<id>/prompt.md of an ASSEMBLED suite (a copy made by trial_suite.sh or draw_suite.py, never a suite
of the repository), it finds the keywords of <pack>/by-keyword.md that the statement contains as whole words,
ranks the usage examples those keywords name, and appends the best ones (their solution.flet) to the statement
under "## Examples from the lookup pack". A model then answers with what a lookup would have put in front of it.

Ranking: an example's score is the sum of the scores of the statement's keywords that name it; a keyword scores
its number of words times 10 plus its length, so that "split once" outranks "split" and "list". Keywords without
a letter, and keywords of fewer than three characters, are not matched. Ties go to the example id, so the same
suite and pack give the same statements, byte for byte.

It refuses a suite that has no trial marker (suite.json beside a tasks folder inside the repository's suites/).
Prints one line per task and a total. Exit code: 0 done, 2 on a bad call. No model is called.
"""
import argparse
import os
import re
import sys

MARK = "## Examples from the lookup pack"


def read_keywords(path):
    """keyword -> [(example id, one-line title)], from by-keyword.md."""
    keywords, current = {}, None
    with open(path, encoding="utf-8") as lines:
        for line in lines:
            line = line.rstrip("\r\n")
            if line.startswith("## "):
                current = line[3:].strip().lower()
                keywords.setdefault(current, [])
            elif current is not None:
                match = re.match(r"- `([^`]+)`: (.*)$", line)
                if match:
                    keywords[current].append((match.group(1), match.group(2).strip()))
    return {k: v for k, v in keywords.items() if v}


def keyword_score(keyword):
    return 10 * len(keyword.split()) + len(keyword)


def matched_keywords(statement, keywords):
    """The keywords the statement contains as whole words, best first."""
    text = " " + re.sub(r"\s+", " ", statement.lower()) + " "
    found = []
    for keyword in keywords:
        if len(keyword) < 3 or not re.search(r"[a-z]", keyword):
            continue
        if re.search(r"(?<![a-z0-9_])" + re.escape(keyword) + r"(?![a-z0-9_])", text):
            found.append(keyword)
    return sorted(found, key=lambda k: (-keyword_score(k), k))


def pick_examples(statement, keywords, limit):
    """The (example id, title, keywords that named it) to add, best first."""
    scores, titles, named_by = {}, {}, {}
    for keyword in matched_keywords(statement, keywords):
        for example, title in keywords[keyword]:
            scores[example] = scores.get(example, 0) + keyword_score(keyword)
            titles.setdefault(example, title)
            named_by.setdefault(example, []).append(keyword)
    ranked = sorted(scores, key=lambda e: (-scores[e], e))
    return [(e, titles[e], named_by[e]) for e in ranked[:limit]]


def section(examples, usage, max_chars):
    """The text to append, and how many examples it holds (it stops before max_chars is passed)."""
    parts = [MARK, "", "Fetched by the words of this task. Each is a Froglet program that compiles and runs.", ""]
    used = 0
    for example, title, _ in examples:
        path = os.path.join(usage, "tasks", example, "solution.flet")
        if not os.path.isfile(path):
            continue
        with open(path, encoding="utf-8") as source:
            code = source.read().replace("\r\n", "\n").strip("\n")
        block = [f"### {example}: {title}", "", "```froglet", code, "```", ""]
        if len("\n".join(parts + block)) > max_chars and used > 0:
            break
        if len("\n".join(parts + block)) > max_chars:
            continue
        parts += block
        used += 1
    return ("\n".join(parts) if used else ""), used


def main(argv):
    parser = argparse.ArgumentParser(add_help=True)
    parser.add_argument("--suite", required=True)
    parser.add_argument("--pack", required=True)
    parser.add_argument("--usage", required=True)
    parser.add_argument("--max-examples", type=int, default=3)
    parser.add_argument("--max-chars", type=int, default=2400)
    parser.add_argument("--dry-run", action="store_true")
    try:
        args = parser.parse_args(argv)
    except SystemExit:
        return 2
    tasks = os.path.join(args.suite, "tasks")
    index = os.path.join(args.pack, "by-keyword.md")
    for needed in (tasks, index, os.path.join(args.usage, "tasks")):
        if not os.path.exists(needed):
            print(f"lookup_prompts.py: not found: {needed}", file=sys.stderr)
            return 2
    parent = os.path.basename(os.path.dirname(os.path.abspath(args.suite)))
    if parent == "suites":
        print("lookup_prompts.py: refusing a suite of the repository; give an assembled copy", file=sys.stderr)
        return 2
    keywords = read_keywords(index)
    total_tasks = total_examples = total_chars = without = 0
    for task in sorted(os.listdir(tasks)):
        prompt = os.path.join(tasks, task, "prompt.md")
        if not os.path.isfile(prompt):
            continue
        with open(prompt, encoding="utf-8", newline="") as source:
            statement = source.read()
        if MARK in statement:
            print(f"lookup_prompts.py: {task} already holds examples; assemble the suite again", file=sys.stderr)
            return 2
        examples = pick_examples(statement, keywords, args.max_examples)
        text, used = section(examples, args.usage, args.max_chars)
        total_tasks += 1
        total_examples += used
        total_chars += len(text)
        without += used == 0
        print(f"{task}: {used} examples ({', '.join(e for e, _, _ in examples[:used]) or 'none'})")
        if text and not args.dry_run:
            with open(prompt, "w", encoding="utf-8", newline="\n") as out:
                out.write(statement.replace("\r\n", "\n").rstrip("\n") + "\n\n" + text + "\n")
    print(f"{total_tasks} tasks, {total_examples} examples added, {total_chars} characters, "
          f"{without} tasks without any")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
