"""Run J2's figures: stored answers graded by the C# engine (before) and again by the grader written in Froglet (after).

    j2.py <label> <before results.jsonl> <after results.jsonl> [<label> <before> <after> ...]

Each triple is one run and suite: the results.jsonl the C# harness wrote when the run was made, and the one
`grader/` wrote from the same answers (`scripts/j2.sh` makes them). Prints Markdown: per run and suite, the attempts,
passed before and after, the outcomes that changed by kind (newly passed, newly failed, failed differently), then the
changes grouped by outcome and first diagnostic code, and pass counts by condition. Counts only: no answer, no task id.
Standard library only. Exit code 0, 2 on a bad call.
"""
import collections
import json
import sys


def attempts(path):
    """The attempts of a results.jsonl by key, as the C# harness reads them: a later line replaces an earlier one."""
    found = {}
    with open(path, encoding="utf-8") as stream:
        for line in stream:
            line = line.strip()
            if not line:
                continue
            try:
                record = json.loads(line)
            except json.JSONDecodeError:
                continue
            key = (record.get("model"), record.get("condition"), record.get("task"), record.get("trial", 1))
            found[key] = record
    return found


def last(record):
    """The outcome and first code of an attempt's last round: ('passed', '') or ('compileError', 'FLET1213')."""
    rounds = record.get("rounds") or []
    if not rounds:
        return ("noAnswer", "")
    codes = rounds[-1].get("codes") or []
    return (rounds[-1].get("outcome", "?"), codes[0] if codes else "")


def name(outcome):
    kind, code = outcome
    return f"{kind} {code}".strip()


def main(arguments):
    if not arguments or len(arguments) % 3 != 0:
        print(__doc__.strip(), file=sys.stderr)
        return 2
    rows = []
    groups = collections.OrderedDict()
    by_condition = []
    for index in range(0, len(arguments), 3):
        label, before_path, after_path = arguments[index:index + 3]
        before = attempts(before_path)
        after = attempts(after_path)
        counts = collections.Counter()
        changes = collections.Counter()
        conditions = collections.defaultdict(lambda: [0, 0, 0])
        for key, old in before.items():
            was = last(old)
            counts["attempts"] += 1
            counts["before"] += was[0] == "passed"
            conditions[key[1]][0] += 1
            conditions[key[1]][1] += was[0] == "passed"
            new = after.get(key)
            if new is None:
                counts["left out"] += 1
                changes[("not graded now (the task's reference does not run)", name(was), "")] += 1
                continue
            now = last(new)
            counts["after"] += now[0] == "passed"
            conditions[key[1]][2] += now[0] == "passed"
            if now == was:
                continue
            counts["changed"] += 1
            if now[0] == "passed":
                counts["newly passed"] += 1
                changes[("newly passed", name(was), "passed")] += 1
            elif was[0] == "passed":
                counts["newly failed"] += 1
                changes[("newly failed", "passed", name(now))] += 1
            else:
                counts["failed differently"] += 1
                changes[("failed differently", name(was), name(now))] += 1
        rows.append((label, counts))
        groups[label] = changes
        for condition in sorted(conditions):
            total, was_passed, now_passed = conditions[condition]
            by_condition.append((label, condition, total, was_passed, now_passed))

    print("| Run and suite | Attempts | Passed, C# engine | Passed, Froglet grader | Changed | Newly passed | Newly failed | Failed differently | Not graded |")
    print("|---|---:|---:|---:|---:|---:|---:|---:|---:|")
    total = collections.Counter()
    for label, counts in rows:
        total.update(counts)
        print(f"| {label} | {counts['attempts']} | {counts['before']} | {counts['after']} | {counts['changed']} | "
              f"{counts['newly passed']} | {counts['newly failed']} | {counts['failed differently']} | {counts['left out']} |")
    print(f"| **All** | {total['attempts']} | {total['before']} | {total['after']} | {total['changed']} | "
          f"{total['newly passed']} | {total['newly failed']} | {total['failed differently']} | {total['left out']} |")

    print()
    print("| Run and suite | Kind | C# engine | Froglet grader | Attempts |")
    print("|---|---|---|---|---:|")
    for label, changes in groups.items():
        for (kind, was, now), count in sorted(changes.items(), key=lambda item: (item[0][0], -item[1], item[0][1], item[0][2])):
            print(f"| {label} | {kind} | {was} | {now or '-'} | {count} |")

    print()
    print("| Run and suite | Condition | Attempts | Passed, C# engine | Passed, Froglet grader |")
    print("|---|---|---:|---:|---:|")
    for label, condition, attempts_count, was_passed, now_passed in by_condition:
        print(f"| {label} | {condition} | {attempts_count} | {was_passed} | {now_passed} |")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
