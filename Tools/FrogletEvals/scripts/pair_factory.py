"""Pairs (broken Froglet, working Froglet) made without a model, for the local corrector (DESIGN-AI-FIRST.md, C5).

    python3 -I pair_factory.py [--out ~/evals-out/corrector/pairs] [--origins mutation,half,real]
                               [--seed 20261217] [--per-file 3] [--limit 0] [--jobs 6]

Three origins, each recorded on the pair:

- `mutation`: a working Froglet file with one to three foreign forms put into it. Each mutator is named after
  what it reverses: a row of the table of foreign forms (`table/<kind>/<on>/<foreign form>`, the Froglet form
  turned back into the other language's) or a syntax rule (`syntax/fun-to-def`, `syntax/and-to-word`, ...).
  The choice is drawn from `--seed` and the file's id: the same seed gives the same pairs.
- `half`: py2flet.py's translation with one or two rules left out (`py2flet/without-<rule>`), against its full
  translation.
- `real`: the stored repair pairs that box_pairs.py extracted (`<corpus>/pairs`), train half only.

Working files: the reference solutions of the corpus's train-half tasks (never `froglet-exam`, the eight wide
tasks close to it, or a test-half task), `suites/froglet-usage`, and py2flet.py's accepted translations.

Each pair is validated: the broken file fails `frog check`, the fixed one passes. The fixed file's tests: a
reference solution passes its task by construction, an accepted translation passed the sandboxed grader, a real
pair's fixed file passed in the stored run (column `tested`). A pair is `easy` when `frog fix` alone makes the
broken file check clean, else `hard`. Identical pairs count once.

Output, outside the repository: `<out>/files/<id>/{broken.flet,fixed.flet,diagnostic.txt}`, `<out>/pairs.tsv`,
and `<out>/train.jsonl`: one chat per pair in the exact prompt of corrector_bench.py's `diag` arm (prompt v3: the
system text, the made-up exchange, the file with its messages), the answer being the fixed file in one ```flet
block. Prints counts only. Standard library only; run with `python3 -I`.
"""

import argparse
import collections
import concurrent.futures
import hashlib
import json
import os
import random
import re
import shutil
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
EVALS = os.path.dirname(HERE)
sys.path.insert(0, HERE)

import corrector_bench  # noqa: E402
import py2flet  # noqa: E402

FORBIDDEN_WIDE = py2flet.FORBIDDEN_WIDE
TABLE = "~/worktrees/ai-first-integrate/Tools/FletSelfHost/Diagnostics/data/foreign-forms.tsv"
COLUMNS = ("id", "origin", "source", "mutators", "first_code", "errors", "label", "fix_same", "lines_changed",
           "tested")
# Rules whose half-translation is a realistic slip of a writer with Python habits.
HALF_RULES = ("function", "init", "self", "block", "elif", "for-range", "for-each", "for-string", "for-enumerate",
              "for-items", "literals", "bool-ops", "truthiness", "none-test", "ternary", "len", "str-method",
              "split", "join", "list-method", "dict-method", "in-operator", "int-div", "str-index", "slice",
              "comprehension", "fstring", "typed-decl", "var-decl", "tuple-assign", "lambda", "sorted", "reversed",
              "builtin", "raise", "try")
SEP = " ;; "  # between the names of the mutators of one pair
STRING = re.compile(r'"(?:[^"\\\n]|\\.)*"')


def log(msg):
    print(msg, flush=True)


# ---------------------------------------------------------------- mutators

class Mutator:
    """A named rewrite of a working file into a form another language would write. sites(text) -> [(a, b, new)]."""

    def __init__(self, name, pattern, repl, flags=re.M, guard=None):
        self.name, self.rx, self.repl, self.guard = name, re.compile(pattern, flags), repl, guard

    def sites(self, text):
        spans = [m.span() for m in STRING.finditer(text)]
        out = []
        for m in self.rx.finditer(text):
            a, b = m.span()
            if any(s < a < e or s < b < e for s, e in spans if not (a <= s and e <= b)):
                continue  # starts or ends inside a string literal
            if self.guard and not self.guard(m):
                continue
            new = m.expand(self.repl) if isinstance(self.repl, str) else self.repl(m)
            if new != m.group(0):
                out.append((a, b, new))
        return out


def expression_body(m):
    return f"{m.group(1)} = {m.group(2)}\n"


def c_for(m):
    var, lo, hi = m.group(2), m.group(3), m.group(4)
    return f"{m.group(1)}for (int {var} = {lo}; {var} < {hi}; {var}++) {{"


SYNTAX = [
    Mutator("syntax/fun-to-def", r"^(\s*)fun (\w+)\(", r"\1def \2("),
    Mutator("syntax/fun-to-fn", r"^(\s*)fun (\w+)\(", r"\1fn \2("),
    Mutator("syntax/fun-to-function", r"^(\s*)fun (\w+)\(", r"\1function \2("),
    Mutator("syntax/return-type-arrow", r"^(\s*(?:fun|init)[^\n]*\)): ([\w<>, ?]+) \{$", r"\1 -> \2 {"),
    Mutator("syntax/expression-body", r"^(\s*fun [^\n]*\)(?:: [\w<>, ?]+)?) \{\n\s*return ([^\n]+)\n\s*\}\n", expression_body),
    Mutator("syntax/var-to-val", r"^(\s*)var (\w+) =", r"\1val \2 ="),
    Mutator("syntax/var-to-let", r"^(\s*)var (\w+) =", r"\1let \2 ="),
    Mutator("syntax/var-to-let-mut", r"^(\s*)var (\w+) =", r"\1let mut \2 ="),
    Mutator("syntax/and-to-word", r" && ", " and "),
    Mutator("syntax/or-to-word", r" \|\| ", " or "),
    Mutator("syntax/not-to-word", r"(?<![\w)\]!=])!(?=[\w(])", "not "),
    Mutator("syntax/if-without-brackets", r"^(\s*(?:\} else )?)if \((.+)\) \{$", r"\1if \2 {"),
    Mutator("syntax/if-python-colon", r"^(\s*)if \((.+)\) \{$", r"\1if \2:"),
    Mutator("syntax/else-if-to-elif", r"\} else if \(", "} elif ("),
    Mutator("syntax/while-without-brackets", r"^(\s*)while \((.+)\) \{$", r"\1while \2 {"),
    Mutator("syntax/for-without-brackets", r"^(\s*)for \((\w+(?:, \w+)?) in (.+)\) \{$", r"\1for \2 in \3 {"),
    Mutator("syntax/for-of", r"^(\s*)for \((\w+) in (.+)\) \{$", r"\1for (const \2 of \3) {"),
    Mutator("syntax/for-c-style", r"^(\s*)for \((\w+) in ([\w.]+)\.\.([\w.]+)\) \{$", c_for),
    Mutator("syntax/for-python-range", r"^(\s*)for \((\w+) in 0\.\.([\w.]+)\) \{$", r"\1for (\2 in range(\3)) {"),
    Mutator("syntax/true-capital", r"\btrue\b", "True"),
    Mutator("syntax/false-capital", r"\bfalse\b", "False"),
    Mutator("syntax/null-to-none", r"\bnull\b", "None"),
    Mutator("syntax/null-to-nil", r"\bnull\b", "nil"),
    Mutator("syntax/this-to-self", r"\bthis\.", "self."),
    Mutator("syntax/this-dropped", r"\bthis\.(?=\w+\s*[^\w(])", ""),
    Mutator("syntax/init-to-constructor", r"^(\s*)init\(", r"\1constructor("),
    Mutator("syntax/init-to-python", r"^(\s*)init\(", r"\1def __init__(self, "),
    Mutator("syntax/new-object", r"(= |return )([A-Z]\w*)\(", r"\1new \2("),
    Mutator("syntax/coalesce-to-elvis", r" \?\? ", " ?: "),
    Mutator("syntax/ternary", r"(= |return )if \(([^()\n]+)\) ([^\s{}]+) else ([^\s{}]+)$", r"\1\2 ? \3 : \4"),
    Mutator("syntax/interpolation-python", r'"([^"\n]*)\$\{(\w+)\}([^"\n]*)"', r'f"\1{\2}\3"'),
    Mutator("syntax/interpolation-kotlin-dollar", r'\$\{(\w+)\}', r"$\1"),
    Mutator("syntax/interpolation-js", r'"([^"\n]*)\$\{(\w+)\}([^"\n]*)"', r"`\1${\2}\3`"),
    Mutator("syntax/semicolons", r"^(\s*(?:var|return) [^\n{}]+)$", r"\1;"),
    Mutator("types/int-lower", r": Int\b", ": int"),
    Mutator("types/int-rust", r": Int\b", ": i32"),
    Mutator("types/string-lower", r": String\b", ": string"),
    Mutator("types/string-rust", r": String\b", ": &str"),
    Mutator("types/bool-to-boolean", r": Bool\b", ": boolean"),
    Mutator("types/list-to-vec", r"\bList<(\w+)>", r"Vec<\1>"),
    Mutator("types/list-python", r"\bList<(\w+)>", r"list[\1]"),
    Mutator("types/list-java", r"\bList<(\w+)>(?= \w+ =)", r"ArrayList<\1>"),
    Mutator("types/map-to-dict", r"\bMap<(\w+), (\w+)>", r"Dict<\1, \2>"),
    Mutator("types/map-to-hashmap", r"\bMap<(\w+), (\w+)>", r"HashMap<\1, \2>"),
    Mutator("types/float-to-double", r": Float\b", ": double"),
]


def load_table(path):
    rows = []
    path = os.path.expanduser(path)
    if not os.path.isfile(path):
        return rows
    with open(path, encoding="utf-8") as f:
        head = f.readline().rstrip("\n").split("\t")
        for line in f:
            r = dict(zip(head, line.rstrip("\n").split("\t")))
            if r.get("kind") in ("member", "function", "keyword", "literal"):
                rows.append(r)
    return rows


IDENT = r"([A-Za-z_][\w]*(?:\.[A-Za-z_]\w*)*)"
OPERAND = r'[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*|"(?:[^"\\\n]|\\.)*"|\d+(?:\.\d+)?'
# Names the table uses for values besides corrector_bench.PLACEHOLDERS (d for a default, sep for a separator).
EXTRA_HOLDERS = {"d", "y", "w", "j", "u", "z", "q", "r", "sep"}


def table_mutators(rows):
    """Rows of the table turned backwards: a regex of the Froglet form, the other language's form as template."""
    out, seen = [], set()
    holders = set(corrector_bench.PLACEHOLDERS) | EXTRA_HOLDERS
    for r in rows:
        fl, fo = r.get("froglet", ""), r.get("foreign", "")
        if not fl or not fo or fl == fo or "\\n" in fl or ";" in fl or "\\n" in fo or "{" in fl:
            continue
        toks = re.findall(r'"[^"]*"|\d+(?:\.\d+)?|[A-Za-z_]\w*|\s+|.', fl)
        pattern, groups, ok, anchor, n = [], {}, True, False, 0
        for i, t in enumerate(toks):
            prev = toks[i - 1] if i else ""
            if t.startswith('"'):
                n += 1
                groups.setdefault(t, n)
                pattern.append(r'("(?:[^"\\\n]|\\.)*")')
            elif re.fullmatch(r"\d+(?:\.\d+)?", t):
                n += 1
                groups.setdefault(t, n)
                pattern.append(r"(\d+(?:\.\d+)?)")
            elif t in holders and prev != "." and (toks[i + 1] if i + 1 < len(toks) else "") != "(":
                if t in groups:
                    pattern.append(f"(?P={'g' + t})")
                else:
                    n += 1
                    groups[t] = n
                    pattern.append(f"(?P<g{t}>" + OPERAND + ")")
            elif t.isspace():
                pattern.append(r"\s*")
            else:
                if re.fullmatch(r"[A-Za-z_]\w*", t) and len(t) >= 3:
                    anchor = True
                pattern.append(re.escape(t))
        if not ok or not anchor:
            continue
        # the template: each placeholder or literal of the foreign form becomes the text it matched
        tmpl, used = [], set()
        ftoks = re.findall(r'"[^"]*"|\d+(?:\.\d+)?|[A-Za-z_]\w*|\s+|.', fo)
        bad = False
        for i, t in enumerate(ftoks):
            prev = ftoks[i - 1] if i else ""
            nxt = ftoks[i + 1] if i + 1 < len(ftoks) else ""
            if (t.startswith('"') or re.fullmatch(r"\d+(?:\.\d+)?", t) or (t in holders and prev != "." and nxt != "(")):
                if t not in groups:
                    if t in holders:
                        bad = True
                        break
                    tmpl.append(t.replace("\\", "\\\\"))
                    continue
                tmpl.append(f"\\g<{groups[t]}>")
                used.add(t)
            else:
                tmpl.append(t.replace("\\", "\\\\"))
        if bad:
            continue
        lead = r"(?<![\w.])" if re.match(r"[A-Za-z_]", fl) else ""
        tail = r"(?![\w(])" if re.search(r"\w$", fl) else ""
        rx = lead + "".join(pattern) + tail
        name = "table/{}/{}/{}".format(r["kind"], r.get("on") or "-", fo.replace("\t", " "))
        if name in seen:
            continue
        seen.add(name)
        try:
            out.append(Mutator(name, rx, "".join(tmpl), flags=0))
        except re.error:
            continue
    return out


def mutate(text, mutators, rng, count):
    """Applies up to `count` different mutators, one site each. -> (text, names)."""
    names = []
    pool = list(mutators)
    rng.shuffle(pool)
    for m in pool:
        if len(names) >= count:
            break
        sites = m.sites(text)
        if not sites:
            continue
        a, b, new = rng.choice(sites)
        text = text[:a] + new + text[b:]
        names.append(m.name)
    return text, names


# ---------------------------------------------------------------- the compiler

class Frog:
    def __init__(self, frog, home):
        self.frog, self.home = frog, home

    def run(self, args, path):
        try:
            p = subprocess.run([self.frog] + args + [os.path.basename(path)], cwd=os.path.dirname(path),
                               capture_output=True, text=True, errors="replace", timeout=60,
                               env=dict(os.environ, HOME=self.home))
            return p.returncode, p.stdout + p.stderr
        except subprocess.TimeoutExpired:
            return 124, "timeout\n"

    def check(self, path):
        code, text = self.run(["check", "--format", "agent-line"], path)
        diags = corrector_bench.parse_diags(text)
        return {"clean": code == 0 and not diags, "diags": diags, "text": text}

    def easy(self, text):
        """Whether `frog fix` alone makes this text check clean; and the text it leaves."""
        with tempfile.TemporaryDirectory(prefix="pf-fix-", dir=self.home) as d:
            p = os.path.join(d, "input.flet")
            with open(p, "w", encoding="utf-8") as f:
                f.write(text)
            self.run(["fix"], p)
            st = self.check(p)
            with open(p, encoding="utf-8") as f:
                return st["clean"], f.read()


# ---------------------------------------------------------------- working files and sources

def read_tsv(path):
    with open(path, encoding="utf-8") as f:
        head = f.readline().rstrip("\n").split("\t")
        return [dict(zip(head, l.rstrip("\n").split("\t"))) for l in f if l.strip()]


def forbidden(gsuite, task):
    return gsuite.startswith("froglet-exam") or task in FORBIDDEN_WIDE


def working_files(corpus, translations):
    """-> list of {"id", "kind", "path", "tested"}; and counts of what was left out."""
    out, left = [], collections.Counter()
    index = os.path.join(corpus, "index.tsv")
    halves = collections.defaultdict(set)
    for r in read_tsv(index):
        halves[(r["gsuite"], r["task"])].add(r["half"])
    folders = {r["gsuite"]: r["folder"] for r in read_tsv(os.path.join(corpus, "suites.tsv"))}
    for (g, t), hs in sorted(halves.items()):
        if forbidden(g, t):
            left["forbidden"] += 1
            continue
        if hs != {"train"}:
            left["test-half"] += 1
            continue
        p = os.path.join(folders.get(g, ""), "tasks", t, "solution.flet")
        if not os.path.isfile(p):
            left["no-reference"] += 1
            continue
        out.append({"id": f"ref/{g}/{t}", "kind": "reference", "path": p, "tested": "reference"})
    usage = os.path.join(EVALS, "suites", "froglet-usage", "tasks")
    for t in sorted(os.listdir(usage)):
        p = os.path.join(usage, t, "solution.flet")
        if os.path.isfile(p):
            out.append({"id": f"usage/{t}", "kind": "usage", "path": p, "tested": "reference"})
    root = os.path.join(translations, "files")
    if os.path.isdir(root):
        for src in sorted(os.listdir(root)):
            for i in sorted(os.listdir(os.path.join(root, src))):
                d = os.path.join(root, src, i)
                if os.path.isfile(os.path.join(d, "meta.json")):
                    meta = json.load(open(os.path.join(d, "meta.json"), encoding="utf-8"))
                    out.append({"id": f"py2flet/{src}/{i}", "kind": "translation",
                                "path": os.path.join(d, "full.flet"), "dir": d, "used": meta.get("used", []),
                                "tested": "graded" if meta.get("graded") == "passed" else "checked"})
    return out, left


def slurp(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def candidates_mutation(works, mutators, seed, per_file):
    for w in works:
        text = slurp(w["path"])
        for k in range(per_file):
            rng = random.Random(f"{seed}/{w['id']}/{k}")
            broken, names = mutate(text, mutators, rng, rng.randint(1, 3))
            if names:
                yield {"origin": "mutation", "source": w["id"], "broken": broken, "fixed": text,
                       "mutators": names, "tested": w["tested"]}


def candidates_half(works, seed, log_fn):
    n = 0
    for w in works:
        if w["kind"] != "translation":
            continue
        src = os.path.join(w["dir"], "source.py")
        drv = os.path.join(w["dir"], "driver.py")
        source = slurp(src)
        obs = py2flet.observe(src, drv if os.path.isfile(drv) else None) if (
            os.path.isfile(drv) or "/python-core/" in w["id"]) else None
        full = slurp(w["path"])
        rules = [r for r in w["used"] if r in HALF_RULES]
        rng = random.Random(f"{seed}/{w['id']}/half")
        combos = [[r] for r in rules]
        for _ in range(min(3, len(rules) // 2)):
            combos.append(sorted(rng.sample(rules, 2)))
        for c in combos:
            text, refused, _ = py2flet.translate(source, obs, c)
            if text is None or text == full:
                continue
            n += 1
            yield {"origin": "half", "source": w["id"], "broken": text, "fixed": full,
                   "mutators": [f"py2flet/without-{r}" for r in c], "tested": w["tested"]}
    log_fn(f"half: {n} half-translations made")


def candidates_real(corpus):
    root = os.path.join(corpus, "pairs")
    tsv = os.path.join(root, "pairs.tsv")
    if not os.path.isfile(tsv):
        return
    for r in read_tsv(tsv):
        if r.get("half") != "train" or r.get("kind") != ".flet" or forbidden(r.get("suite", ""), r.get("task", "")):
            continue
        b, f = os.path.join(root, r["id"], "broken.flet"), os.path.join(root, r["id"], "fixed.flet")
        if os.path.isfile(b) and os.path.isfile(f):
            yield {"origin": "real", "source": f"box/{r['id']}", "broken": slurp(b), "fixed": slurp(f),
                   "mutators": [f"real/{r.get('source', '-')}"], "tested": "stored-pass"}


# ---------------------------------------------------------------- validation

def pair_id(broken, fixed):
    return hashlib.sha1((broken + "\x00" + fixed).encode()).hexdigest()[:12]


def validate(c, frog, out):
    """-> the pair's row, or (None, reason)."""
    pid = pair_id(c["broken"], c["fixed"])
    d = os.path.join(out, "files", pid)
    meta = os.path.join(d, "row.json")
    if os.path.isfile(meta):
        return json.load(open(meta, encoding="utf-8")), None
    with tempfile.TemporaryDirectory(prefix="pf-", dir=frog.home) as tmp:
        bp, fp = os.path.join(tmp, "input.flet"), os.path.join(tmp, "fixed.flet")
        with open(bp, "w", encoding="utf-8") as f:
            f.write(c["broken"])
        with open(fp, "w", encoding="utf-8") as f:
            f.write(c["fixed"])
        b = frog.check(bp)
        if b["clean"]:
            return None, "broken-compiles"
        if not b["diags"]:
            return None, "broken-no-diagnostic"
        if c["origin"] == "real" and not frog.check(fp)["clean"]:
            return None, "fixed-fails"
    easy, after = frog.easy(c["broken"])
    norm = lambda s: "\n".join(l.rstrip() for l in s.strip().split("\n"))
    changed = sum(1 for a, b2 in zip(c["broken"].split("\n"), c["fixed"].split("\n")) if a != b2) + \
        abs(len(c["broken"].split("\n")) - len(c["fixed"].split("\n")))
    row = {"id": pid, "origin": c["origin"], "source": c["source"], "mutators": SEP.join(c["mutators"]),
           "first_code": b["diags"][0]["code"], "errors": len(b["diags"]), "label": "easy" if easy else "hard",
           "fix_same": "yes" if easy and norm(after) == norm(c["fixed"]) else "no", "lines_changed": changed,
           "tested": c["tested"], "diags": b["diags"]}
    os.makedirs(d, exist_ok=True)
    for name, text in (("broken.flet", c["broken"]), ("fixed.flet", c["fixed"]), ("diagnostic.txt", b["text"])):
        with open(os.path.join(d, name), "w", encoding="utf-8") as f:
            f.write(text)
    with open(meta, "w", encoding="utf-8") as f:
        json.dump(row, f)
    return row, None


def chat(row, broken, fixed):
    """One training example in the exact shape corrector_bench.py's diag arm asks (prompt v3)."""
    lead = corrector_bench.system_for("v3")
    prompt = corrector_bench.build_prompt("diag", None, broken, row["diags"], [])
    answer = "```flet\n" + fixed.rstrip("\n") + "\n```"
    return {"id": row["id"], "origin": row["origin"], "label": row["label"],
            "messages": lead + [{"role": "user", "content": prompt}, {"role": "assistant", "content": answer}]}


# ---------------------------------------------------------------- main

def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    p.add_argument("--out", default="~/evals-out/corrector/pairs")
    p.add_argument("--corpus", default="~/evals-out/box-corpus")
    p.add_argument("--translations", default="~/evals-out/corrector/translations")
    p.add_argument("--table", default=TABLE)
    p.add_argument("--frog", default="/tmp/natfrog/frog-2ccbf159")
    p.add_argument("--origins", default="mutation,half,real")
    p.add_argument("--seed", type=int, default=20261217)
    p.add_argument("--per-file", type=int, default=3)
    p.add_argument("--limit", type=int, default=0, help="only the first N working files (a probe)")
    p.add_argument("--jobs", type=int, default=6)
    a = p.parse_args(argv)
    out = os.path.abspath(os.path.expanduser(a.out))
    corpus = os.path.abspath(os.path.expanduser(a.corpus))
    os.makedirs(out, exist_ok=True)
    home = os.path.join(out, "home")
    os.makedirs(home, exist_ok=True)
    frog = Frog(a.frog, home)
    origins = a.origins.split(",")

    works, left = working_files(corpus, os.path.abspath(os.path.expanduser(a.translations)))
    if a.limit:
        works = works[:a.limit]
    log(f"working files: {len(works)} ({dict(collections.Counter(w['kind'] for w in works))}); "
        f"left out: {dict(left)}")

    def ok_file(w):
        with tempfile.TemporaryDirectory(prefix="pf-w-", dir=home) as d:
            q = os.path.join(d, "w.flet")
            shutil.copy(w["path"], q)
            return frog.check(q)["clean"]
    with concurrent.futures.ThreadPoolExecutor(a.jobs) as ex:
        flags = list(ex.map(ok_file, works))
    bad = sum(1 for f in flags if not f)
    works = [w for w, f in zip(works, flags) if f]
    log(f"working files that check clean: {len(works)} ({bad} left out)")

    mutators = SYNTAX + table_mutators(load_table(a.table))
    log(f"mutators: {len(mutators)} ({len(SYNTAX)} syntax and type rules, {len(mutators) - len(SYNTAX)} table rows)")
    cands = []
    if "mutation" in origins:
        cands += list(candidates_mutation(works, mutators, a.seed, a.per_file))
    if "half" in origins:
        cands += list(candidates_half(works, a.seed, log))
    if "real" in origins:
        cands += list(candidates_real(corpus))
    seen, uniq = set(), []
    for c in cands:
        k = pair_id(c["broken"], c["fixed"])
        if k not in seen:
            seen.add(k)
            uniq.append(c)
    log(f"candidates: {len(cands)}, distinct {len(uniq)} "
        f"({dict(collections.Counter(c['origin'] for c in uniq))})")

    rows, refused = [], collections.Counter()
    done = [0]

    def one(c):
        r, why = validate(c, frog, out)
        done[0] += 1
        if done[0] % 250 == 0:
            log(f"validate: {done[0]} of {len(uniq)}")
        return c, r, why
    with concurrent.futures.ThreadPoolExecutor(a.jobs) as ex:
        for c, r, why in ex.map(one, uniq):
            if r is None:
                refused[(c["origin"], why)] += 1
            else:
                rows.append(r)
    rows.sort(key=lambda r: r["id"])
    with open(os.path.join(out, "pairs.tsv"), "w", encoding="utf-8") as f:
        f.write("\t".join(COLUMNS) + "\n")
        for r in rows:
            f.write("\t".join(str(r[c]) for c in COLUMNS) + "\n")
    with open(os.path.join(out, "train.jsonl"), "w", encoding="utf-8") as f:
        for r in rows:
            d = os.path.join(out, "files", r["id"])
            f.write(json.dumps(chat(r, slurp(os.path.join(d, "broken.flet")),
                                    slurp(os.path.join(d, "fixed.flet")))) + "\n")
    report = summary(rows, refused)
    print(report)
    with open(os.path.join(out, "summary.md"), "w", encoding="utf-8") as f:
        f.write(report + "\n")
    return 0


def summary(rows, refused):
    lines = ["| origin | pairs | easy | hard | frog fix gives the fixed file |", "|---|---:|---:|---:|---:|"]
    for o in ("mutation", "half", "real"):
        rs = [r for r in rows if r["origin"] == o]
        lines.append(f"| {o} | {len(rs)} | {sum(r['label'] == 'easy' for r in rs)} | "
                     f"{sum(r['label'] == 'hard' for r in rs)} | {sum(r['fix_same'] == 'yes' for r in rs)} |")
    lines.append(f"| all | {len(rows)} | {sum(r['label'] == 'easy' for r in rows)} | "
                 f"{sum(r['label'] == 'hard' for r in rows)} | {sum(r['fix_same'] == 'yes' for r in rows)} |")
    codes = collections.Counter(r["first_code"] for r in rows)
    lines += ["", "First error code (top ten): " + ", ".join(f"{k} {v}" for k, v in codes.most_common(10))]
    hard = collections.Counter(r["first_code"] for r in rows if r["label"] == "hard")
    lines += ["First error code of the hard pairs: " + ", ".join(f"{k} {v}" for k, v in hard.most_common(10))]
    muts = collections.Counter("/".join(m.split("/")[:2]) for r in rows for m in r["mutators"].split(SEP))
    lines += ["Mutator families: " + ", ".join(f"{k} {v}" for k, v in muts.most_common(12))]
    if refused:
        lines += ["Candidates dropped: " + ", ".join(f"{o} {w} {v}" for (o, w), v in sorted(refused.items()))]
    return "\n".join(lines)


if __name__ == "__main__":
    sys.exit(main())
