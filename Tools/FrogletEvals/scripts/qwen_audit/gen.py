"""The qwen compiler audit, step 1: the LAN model writes small Froglet programs aimed at one compiler area at a time.

    python3 -I gen.py --out <folder> [--areas a,b] [--per-area N] [--model-profile <json>] [--limit-seconds S]

For each area and each of its topics (rotating), one streamed chat request to the keyless LAN proxy (standard library;
the body scripts/openai_model.py sends, plus stream, max_tokens and reasoning_effort, so that the wait in the queue the
GPU shares with the trials agent is timed apart and a runaway reasoning is cut): the system prompt is today's rules text (text/froglet-rules.md), the area's notes below and two or
three probes of that area (Tools/FletSelfHost/tests/backends/probes, programs this repository already checks); the
user prompt asks for --per-call (default 3) tricky but valid programs, one per topic, that print their results. The
programs are cut from the ```froglet blocks and written to <out>/programs/<area>/<area>-<nn>.flet; every call is a line of
<out>/calls.jsonl (exact model id as the server answered it, tokens, seconds, failure). One request at a time
(parallel 1): the GPU is shared with the trials agent. Resumes: an existing program is not asked again.
No judge material is read or sent: only the rules text, these notes and the backend probes.
"""
import argparse
import json
import os
import re
import subprocess
import sys
import time
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
EVALS = os.path.dirname(os.path.dirname(HERE))
ROOT = os.path.dirname(os.path.dirname(EVALS))
PROBES = os.path.join(ROOT, "Tools", "FletSelfHost", "tests", "backends", "probes")
CLIENT = os.path.join(EVALS, "scripts", "openai_model.py")
BASE = os.environ.get("QWEN_AUDIT_BASE", "http://127.0.0.1:11434/v1")
MODEL = "qwen4:35b-a3b-iq2-nomtp"

AREAS = {
    "numbers": {
        "probes": ["int-add-overflow", "float-to-int-huge", "int-min-div-minus-one"],
        "notes": "Int is 64-bit and overflow is error FLET2003 (catch it with catch (e: Error) and print e.code). "
                 "Int / Int truncates toward zero; % keeps the sign of the left side. Float prints in its shortest form. "
                 "Int(x) truncates a Float. Division by zero is FLET2002 for Ints and Floats. include std.math as math "
                 "gives math.pow, math.sqrt, math.round, math.floor, math.abs, math.PI.",
        "topics": ["Int overflow at the edges of 64 bits in +, -, *, unary minus and compound assignment",
                   "Int division and modulo with negative operands, and the minimum Int divided by -1",
                   "Float printing: shortest form, large and tiny values, negative zero, toFixed",
                   "conversions between Int and Float: Int(x) on negative, huge and fractional Floats",
                   "mixing Int and Float in expressions and comparisons, and accumulating sums in loops",
                   "math functions (pow, sqrt, round, floor, abs) on edge values, NaN and infinity checks",
                   "bit-like arithmetic by hand: powers of two, shifting with * and /, parity",
                   "operator precedence with unary minus, %, / and parenthesized expressions",
                   "compound assignment operators (+=, -=, *=, /=, %=) on Ints and Floats in loops",
                   "integer ranges with step, negative steps and empty ranges summed"],
    },
    "strings": {
        "probes": ["text-length-unicode", "text-substring-unicode", "print-unicode"],
        "notes": "There is no Char: one character is s.substring(i, 1). substring(start, length) takes a length. "
                 "A String is not iterable. Methods: indexOf, contains, startsWith, endsWith, replace (all), trim, toUpper, "
                 "toLower, length. Interpolation is \"${expr}\" only. s[i] compiles but fails at run time. "
                 "The only escapes are \\n, \\r, \\t, \\\", \\\\ and \\$: there is no \\u; write accented letters, "
                 "emoji and combining marks directly in the source text.",
        "topics": ["length and substring on strings with accented letters, emoji and combining marks",
                   "indexOf, contains, startsWith and endsWith with Unicode and empty strings",
                   "replace with empty strings, overlapping patterns and Unicode",
                   "toUpper and toLower on non-ASCII letters (German sharp s, Turkish i, Greek sigma)",
                   "string interpolation with nested expressions, method calls and dollar signs",
                   "trim with tabs, newlines and Unicode spaces",
                   "building strings in loops with a List<String> and join, including empty pieces",
                   "escape sequences in string literals (\\n, \\t, \\\\, \\\", \\$) next to interpolation, and printing them",
                   "comparing strings with == and sorting a list of strings with Unicode",
                   "string equality, hashing as map keys, and strings that differ only in normalization"],
    },
    "collections": {
        "probes": ["list-slice", "map-modify-while-iterating", "list-sort-by-field"],
        "notes": "Slices xs[1:4], xs[::-1], xs[-1]. Assigning a list shares it; xs[:] copies. sort() sorts in place. "
                 "map, filter, fold, flatMap, sum, find. Map literals {a: 1}; map.get(k, d); for (k, v in map). "
                 "Set(), Deque, PriorityQueue, SortedMap, SortedSet. A collection cannot change while a for walks it (FLET2504).",
        "topics": ["slices with negative indexes, steps and out-of-range bounds",
                   "aliasing: lists shared between variables, copies with [:] and clone, nested lists and deepClone",
                   "map iteration order after inserts, removes and re-inserts",
                   "sets of strings and ints: add, contains, remove, iteration order, toSet",
                   "sort with comparators, stability with equal keys, sorting records",
                   "fold, map, filter and flatMap chains with lambdas returning lists",
                   "Deque and PriorityQueue operations in a simulation",
                   "SortedMap and SortedSet with string and int keys, first and last",
                   "modifying a list or map while iterating it and catching the error",
                   "nested maps of lists: counting, grouping and printing the structure",
                   "list equality, record equality inside lists, indexOf and contains on records"],
    },
    "closures": {
        "probes": ["closure-counter", "closure-loop-capture", "closure-shared-capture"],
        "notes": "A function type is fun(Int): Int. A lambda passed to or stored as a fun(...) types its parameters: "
                 "fun(n: Int): Int => n + 5, or (x: Int) => x / 2. The short v -> v * v is only for map, filter, fold, sort. "
                 "A method is not a value: wrap it. Pass a named function by its name.",
        "topics": ["closures capturing loop variables in for and while loops",
                   "two closures sharing one captured variable and mutating it",
                   "a closure capturing a variable that changes after the closure is made",
                   "functions returning functions returning functions (currying)",
                   "recursive local functions and closures stored in a map",
                   "closures stored in lists, then called in order and in reverse",
                   "closures capturing this inside a class method",
                   "higher-order functions taking named functions and lambdas",
                   "closures capturing parameters and shadowed variables in nested blocks",
                   "memoization with a closure over a map"],
    },
    "classes": {
        "probes": ["class-inheritance", "class-interface", "class-equals-hash"],
        "notes": "Classes have var fields and one init; build without new. this. is required. extends with super(...) "
                 "first in init; override fun; abstract class; static var; toString decides print; equals and hashCode "
                 "together. record with named fields and `with`. interface holds methods; class X : I. Generic functions, "
                 "records and enums take type parameters; classes and methods do not.",
        "topics": ["three-level inheritance with overrides and super calls",
                   "interfaces implemented by unrelated classes, stored in a list of the interface type",
                   "abstract classes with template methods",
                   "static fields counting instances across subclasses",
                   "toString, equals and hashCode used by print, == and maps/sets",
                   "generic functions over records and lists with type parameters",
                   "generic records and enums with payloads",
                   "type tests with is, as? and as on class hierarchies",
                   "named constructors and default arguments in init",
                   "readonly and private fields, records with `with` copies",
                   "objects shared between variables versus structs copied"],
    },
    "matching": {
        "probes": ["match-statement-block", "enum-match", "match-int-string"],
        "notes": "match (x) { .Red => ..., .Green => ... } lists every enum case; a match on types, Ints or Strings needs _ =>. "
                 "Arms have no guards. An arm with statements is a block that returns. Enum payloads are positional. "
                 "Result arms are Ok(v) => and Err(e) =>.",
        "topics": ["match on enums with payloads, nested enums and recursive evaluation",
                   "match as an expression returning different types unified to a common type",
                   "match on Ints, Strings and Bools with wildcard",
                   "match on Result values and on optionals",
                   "match on types (is-patterns) over a class hierarchy",
                   "match arms that are blocks with early returns inside loops",
                   "an expression evaluator over an enum tree",
                   "a state machine with an enum and a match in a loop",
                   "match on records and enums that hold lists"],
    },
    "optionals": {
        "probes": ["null-match", "null-coalesce", "null-safe-call"],
        "notes": "T? may be null; ?. and ?? read it; after if (x == null) { return } x is not null below. print and + "
                 "refuse a T?: \"${x}\" or x ?? 0. value ?? throw Error(...). In a condition 0, \"\", empty list and null are false.",
        "topics": ["optional chaining through several levels of class fields",
                   "?? chains and ?? throw inside expressions",
                   "smart casts after null checks in if, while and early return",
                   "optional elements in lists and maps: List<Int?>, Map<String, String?>",
                   "truthiness of 0, empty strings, empty lists and null in conditions",
                   "optional function values: fun(Int): Int? and calling them safely",
                   "map.get(k) returning V? combined with ?. and ??",
                   "interpolating optionals and printing null"],
    },
    "async": {
        "probes": ["async-future-all", "async-try-catch", "async-chain"],
        "notes": "A function that awaits is async; declare the value type, never Future<...>. Top-level code cannot await: "
                 "fun main() { ... } then main().detach(). Future.all, Future.any, sleep(5ms). pool for, pool together, "
                 "include std.parallel as parallel; parallel.map(xs, f) with f a module function; parallel.mapBlocking at top level. "
                 "Results must be deterministic: never print times or depend on scheduling order unless awaited in order.",
        "topics": ["chains of async functions with awaits in loops",
                   "Future.all over a list of async calls, results in order",
                   "errors thrown in async functions caught by try around await",
                   "async functions returning records and lists",
                   "pool for over a list and summing the results",
                   "parallel.mapBlocking with a module function over Ints and Strings",
                   "detached tasks that print, awaited through Future.all at the end",
                   "Result values passed through async functions"],
    },
    "errors": {
        "probes": ["error-catch-runtime-codes", "class-error-subclass", "error-in-closure"],
        "notes": "throw Error(\"CODE\", \"message\"); catch (e: Error) reads e.code and e.message. Custom errors extend "
                 "Error and set this.code and this.message in init. Several catch blocks, most specific first. finally, defer, "
                 "throw; rethrows. Bad index FLET2501, missing map key FLET2502, division by zero FLET2002, overflow FLET2003. "
                 "Result<T, E> with Ok/Err and the ? operator.",
        "topics": ["finally and defer order with returns, throws and rethrows",
                   "custom error classes in a hierarchy with several catch blocks",
                   "runtime error codes caught: bad index, missing key, division by zero, overflow, bad cast",
                   "errors thrown inside lambdas passed to map and fold",
                   "the ? operator chaining Results across several functions",
                   "nested try blocks with rethrow and finally that modify state",
                   "errors in constructors and in toString",
                   "an uncaught error at the end of a program after some output"],
    },
}

SYSTEM_TAIL = """
You write test programs for the Froglet compilers. Several engines must print exactly the same thing for each program.
Rules for every program:
- Valid Froglet only: use only the forms of the rules above and of the examples.
- Deterministic: no input, no files, no network, no clock, no randomness, no environment.
- Never print an object without a toString, a function value or a Future.
- Print every interesting intermediate result with a short label, one per line.
- Comments start with // (a # line is not a comment).
- 20 to 70 lines. Top-level statements run in order (no main needed unless you await).
- Answer with the ```froglet code blocks asked for (one complete program each) and nothing else.
"""


def probe_text(name):
    path = os.path.join(PROBES, name + ".flet")
    if not os.path.isfile(path):
        return ""
    with open(path, encoding="utf-8") as f:
        return f"```froglet\n{f.read().rstrip()}\n```\n"


def system_prompt(area, rules):
    a = AREAS[area]
    examples = "".join(probe_text(p) for p in a["probes"])
    return (rules.rstrip() + "\n\n# Area: " + area + "\n" + a["notes"] + "\n\n# Checked programs of this area\n"
            + examples + SYSTEM_TAIL)


def user_prompt(area, topics, first):
    lines = [f"Write {len(topics)} separate programs for the area '{area}', one per topic, in this order:"]
    for i, topic in enumerate(topics):
        lines.append(f"- Program #{first + i}: {topic}.")
    lines.append("Aim at corner cases a compiler or a virtual machine could get wrong (edge values, evaluation order, "
                 "aliasing, scoping), while staying valid Froglet. Where a run-time error is the point, catch it and "
                 f"print e.code. Print the results. Answer with exactly {len(topics)} ```froglet blocks, one per "
                 "program, in order, each a complete program on its own.")
    return "\n".join(lines)


def extract_all(reply):
    return [normalize(m.rstrip() + "\n") for m in re.findall(r"```(?:froglet|flet)?[ \t]*\n(.*?)```", reply, re.S)]


def normalize(code):
    """The one repair made to a model's program: a line whose first visible character is # (a comment in the
    model's habit, never Froglet) becomes a // comment. It changes no statement; the count is in the program's header."""
    lines, fixed = [], 0
    for line in code.split("\n"):
        stripped = line.lstrip()
        if stripped.startswith("#"):
            line = line[: len(line) - len(stripped)] + "//" + stripped[1:]
            fixed += 1
        lines.append(line)
    out = "\n".join(lines)
    return (f"// normalized: {fixed} '#' comment lines made '//'\n" + out) if fixed else out


def server_model_ids():
    try:
        with urllib.request.urlopen(BASE + "/models", timeout=15) as r:
            return [m["id"] for m in json.load(r).get("data", [])]
    except Exception as e:  # recorded, not fatal
        return ["error: " + str(e)[:100]]


def ask_stream(system, user, args):
    """One streamed chat request (the body openai_model.py sends, plus stream, max_tokens and reasoning_effort), so
    that the wait in the server's queue and the generation are timed apart, and a reasoning that runs away is cut."""
    body = {"model": MODEL, "messages": [{"role": "system", "content": system}, {"role": "user", "content": user}],
            "stream": True, "stream_options": {"include_usage": True}, "options": {"num_ctx": 16384},
            "max_tokens": args.max_tokens}
    if args.reasoning_effort:
        body["reasoning_effort"] = args.reasoning_effort
    out = {"reply": "", "reasoningChars": 0, "inputTokens": 0, "outputTokens": 0, "failed": False, "error": "",
           "queueSeconds": None}
    t0 = time.monotonic()
    reply, reasoning = [], 0
    try:
        http = urllib.request.Request(BASE + "/chat/completions", data=json.dumps(body).encode("utf-8"),
                                      headers={"Content-Type": "application/json"}, method="POST")
        with urllib.request.urlopen(http, timeout=args.timeout) as response:
            for raw in response:
                line = raw.decode("utf-8", "replace").strip()
                if not line.startswith("data:"):
                    continue
                data = line[5:].strip()
                if data == "[DONE]":
                    break
                chunk = json.loads(data)
                if chunk.get("usage"):
                    out["inputTokens"] = int(chunk["usage"].get("prompt_tokens") or 0)
                    out["outputTokens"] = int(chunk["usage"].get("completion_tokens") or 0)
                for choice in chunk.get("choices") or []:
                    delta = choice.get("delta") or {}
                    if out["queueSeconds"] is None:
                        out["queueSeconds"] = round(time.monotonic() - t0, 1)
                    reply.append(delta.get("content") or "")
                    reasoning += len(delta.get("reasoning") or delta.get("reasoning_content") or "")
                if reasoning > args.max_reasoning_chars:
                    out["failed"], out["error"] = True, f"reasoning over {args.max_reasoning_chars} characters, cut"
                    break
                if time.monotonic() - t0 > args.timeout:
                    out["failed"], out["error"] = True, f"over {args.timeout} s, cut"
                    break
    except Exception as error:
        out["failed"] = True
        out["error"] = type(error).__name__ + ": " + str(error)[:300]
    out["reply"] = "".join(reply)
    out["reasoningChars"] = reasoning
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--areas", default=",".join(AREAS))
    ap.add_argument("--per-area", type=int, default=10)
    ap.add_argument("--limit-seconds", type=int, default=660)
    ap.add_argument("--timeout", type=int, default=1500, help="whole request, queue included")
    ap.add_argument("--per-call", type=int, default=3, help="programs asked in one request (the queue wait is long)")
    ap.add_argument("--max-tokens", type=int, default=10000)
    ap.add_argument("--tries", type=int, default=3, help="calls at most per group of programs, earlier runs included")
    ap.add_argument("--max-reasoning-chars", type=int, default=24000)
    ap.add_argument("--reasoning-effort", default="low", help="sent as reasoning_effort; '' sends nothing")
    ap.add_argument("--pause-file", default="", help="while this file exists, wait (another agent holds the GPU)")
    args = ap.parse_args()
    started = time.monotonic()
    with open(os.path.join(EVALS, "text", "froglet-rules.md"), encoding="utf-8") as f:
        rules = f.read()
    os.makedirs(args.out, exist_ok=True)
    calls = open(os.path.join(args.out, "calls.jsonl"), "a", encoding="utf-8")
    ids = server_model_ids()
    if MODEL not in ids:
        print(f"model {MODEL} not offered by {BASE}: {ids}", file=sys.stderr)
        return 3
    done_any = False
    k = max(1, args.per_call)
    tries = {}  # (area, first number) -> calls made, this run and the earlier ones (calls.jsonl)
    with open(os.path.join(args.out, "calls.jsonl"), encoding="utf-8") as f:
        for raw in f:
            c = json.loads(raw)
            if c.get("numbers"):
                key = (c["area"], c["numbers"][0])
                tries[key] = tries.get(key, 0) + 1
    for first in range(1, args.per_area + 1, k):
        for area in args.areas.split(","):
            topics = AREAS[area]["topics"]
            numbers = list(range(first, min(first + k, args.per_area + 1)))
            d = os.path.join(args.out, "programs", area)
            os.makedirs(d, exist_ok=True)
            targets = [os.path.join(d, f"{area}-{n:02d}.flet") for n in numbers]
            if all(os.path.exists(t) for t in targets) or tries.get((area, first), 0) >= args.tries:
                continue
            tries[(area, first)] = tries.get((area, first), 0) + 1
            if time.monotonic() - started > args.limit_seconds:
                print("time limit reached; run again to resume")
                return 2
            while args.pause_file and os.path.exists(args.pause_file):
                time.sleep(10)
            asked = [topics[(n - 1) % len(topics)] for n in numbers]
            t0 = time.monotonic()
            answer = ask_stream(system_prompt(area, rules), user_prompt(area, asked, first), args)
            codes = extract_all(answer.get("reply", ""))
            line = {"area": area, "numbers": numbers, "topics": asked, "model": MODEL, "serverModels": ids[:1],
                    "reasoningEffort": args.reasoning_effort, "seconds": round(time.monotonic() - t0, 1),
                    "queueSeconds": answer.get("queueSeconds"), "inputTokens": answer.get("inputTokens", 0),
                    "outputTokens": answer.get("outputTokens", 0), "reasoningChars": answer.get("reasoningChars", 0),
                    "failed": bool(answer.get("failed")), "error": answer.get("error", ""), "programs": len(codes)}
            calls.write(json.dumps(line) + "\n")
            calls.flush()
            for i, (n, target) in enumerate(zip(numbers, targets)):
                if i < len(codes) and not os.path.exists(target):
                    with open(target, "w", encoding="utf-8") as f:
                        f.write(f"// qwen audit: area {area}, topic: {asked[i]}\n// written by {MODEL}\n" + codes[i])
            print(f"{area}-{first:02d}+{len(numbers)}: {line['seconds']} s (queue {line['queueSeconds']}), "
                  f"{line['outputTokens']} tokens, reasoning {line['reasoningChars']} chars, {len(codes)} programs"
                  f"{'' if codes else ': ' + line['error']}", flush=True)
            done_any = True
            time.sleep(1)
    print("all done" if done_any else "nothing to do")
    return 0


if __name__ == "__main__":
    sys.exit(main())
