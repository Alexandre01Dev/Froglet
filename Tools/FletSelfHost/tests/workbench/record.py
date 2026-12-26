"""Records what the C# engine makes of every case, into lowering.cases, patterns.txt and matches.cases beside this file.

    CSFROG=<the C# frog> python3 Tools/FletSelfHost/tests/workbench/record.py [work folder]

The cases come from Tests/Froglet.Workbench.Tests (DeclarationTests, HardeningTests, PipelineTests), from the grammars of
Examples/, Editors/Languages/ and Tests/Froglet.Conformance/modular/, and from random patterns. Each C# answer is kept
in the work folder, so that a second run asks only for what is new. Run it when a case is added here; the C# engine is
frozen, so its answers do not change.
"""
import bisect, glob, hashlib, json, os, random, re, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "../../../.."))
FROG = os.environ["CSFROG"]
WORK = os.path.abspath(sys.argv[1]) if len(sys.argv) > 1 else tempfile.mkdtemp()
os.makedirs(WORK + "/answers", exist_ok=True)


def expanded(text):
    """<<100*(>> stands for a hundred '(': the cases about caps stay small."""
    return re.sub(r"<<(\d+)\*((?:(?!>>).)*)>>", lambda m: int(m.group(1)) * m.group(2), text)


def run(arguments, folder, environment=None):
    done = subprocess.run([FROG, "lower"] + arguments, cwd=folder, capture_output=True, env=environment or os.environ)
    return {"code": done.returncode, "out": done.stdout.decode(), "err": done.stderr.decode()}


def lowered(grammar, text, extension="x", language="g.fgram", files=()):
    """The C# answer on a grammar (None: the data language `language`) and an input."""
    key = hashlib.sha256(json.dumps([grammar, text, extension, language, files]).encode("utf-8", "surrogatepass")).hexdigest()[:24]
    kept = WORK + "/answers/" + key + ".json"
    if os.path.exists(kept):
        return json.load(open(kept))
    folder = WORK + "/" + key
    os.makedirs(folder, exist_ok=True)
    for name, content in list(files) + ([(language, grammar)] if grammar is not None else []):
        os.makedirs(os.path.dirname(os.path.join(folder, name)), exist_ok=True)
        open(os.path.join(folder, name), "w", encoding="utf-8", newline="").write(expanded(content))
    open(folder + "/project.pad", "w").write('project t {\n    languages { %s = "%s" }\n}\n' % (extension, language))
    path = folder + "/in." + extension
    open(path, "w", encoding="utf-8", newline="").write(expanded(text))
    answer = run([path], folder)
    if answer["code"] == 0:
        answer["map"] = run([path, "--map"], folder)["out"]
    json.dump(answer, open(kept, "w"))
    return answer


def lowered_file(path):
    kept = WORK + "/answers/file-" + hashlib.sha256((path + open(path, encoding="utf-8").read()).encode()).hexdigest()[:24] + ".json"
    if os.path.exists(kept):
        return json.load(open(kept))
    environment = dict(os.environ, FROGLET_LANGUAGES=ROOT + "/Editors/Languages")
    answer = run([path], os.path.dirname(path), environment)
    if answer["code"] == 0:
        answer["map"] = run([path, "--map"], os.path.dirname(path), environment)["out"]
    json.dump(answer, open(kept, "w"))
    return answer


def problems(errors):
    """`frog lower`'s report as `code line:column length message` lines; the length is the caret's, cut at the line's end."""
    found, lines, at = [], errors.split("\n"), 0
    while at < len(lines):
        head = re.match(r"error (FLW\d+): (.*)", lines[at])
        at += 1
        if not head:
            continue
        message = head.group(2)
        while not re.match(r"\s+--> ", lines[at]):
            message += "\\n" + lines[at]
            at += 1
        place = re.search(r":(\d+):(\d+)$", lines[at]).groups()
        caret = 0
        while at < len(lines) and lines[at].strip():
            drawn = re.search(r"\| *(\^+)$", lines[at])
            caret = len(drawn.group(1)) if drawn else caret
            at += 1
        found.append("%s %s:%s %s %s" % (head.group(1), *place, "-" if head.group(1) == "FLW1000" else caret, message))
    if not found:
        raise SystemExit("no diagnostic in: " + errors)
    return "\n".join(found)


def expectation(answer):
    if answer["code"] != 0:
        return "%%% problems\n" + problems(answer["err"]) + "\n"
    rows = ["%d+%d %d+%d%s" % (s["generatedStart"], s["generatedLength"], s["sourceStart"], s["sourceLength"], " =" if s["verbatim"] else "")
            for s in json.loads(answer["map"])["segments"]]
    return "%%% lowered\n" + answer["out"] + "\n%%% map\n" + "\n".join(rows) + "\n"


# ---------------------------------------------------------------- the cases of Tests/Froglet.Workbench.Tests

MINI = """language mini {
    start = File
}
tokens {
    skip  ws   = /[ \\t\\n]+/
    token WORD = /[a-z]+/
}
rules {
    File = WORD* EOF
}"""
WORDS = MINI.replace("mini", "words")
NESTED = """language nest {
    start = File
}
tokens {
    skip  ws = /[ \\t\\n]+/
    token LP = "("
    token RP = ")"
}
rules {
    File = item:Item EOF
    Item = LP inner:Item? RP
}"""
DLG = "Editors/Languages/dialogue/dialogue.fgram"


def rules(text):
    return WORDS.replace("File = WORD* EOF", text)


CASES = [
    # name, grammar (or a path in the repository), input
    ("minimal", MINI, "a b"),
    ("left recursion", MINI.replace("File = WORD* EOF", 'File = Sum EOF\n    Sum = Sum "+" WORD / WORD').replace("/[a-z]+/", '/[a-z]+/\n    token PLUS = "+"'), "a"),
    ("indirect left recursion", MINI.replace("File = WORD* EOF", "File = A EOF\n    A = B? WORD\n    B = A WORD"), "a"),
    ("backtracking", MINI.replace("/[a-z]+/", r"/([a-z])\1/"), "a"),
    ("lookaround", MINI.replace("/[a-z]+/", "/[a-z]+(?=x)/"), "a"),
    ("bad pattern", MINI.replace("/[a-z]+/", "/[a-z/"), "a"),
    ("unknown key", MINI.replace("start = File", 'start = File\n    colour = "green"'), "a"),
    ("unknown block", MINI + "\nwidgets { }", "a"),
    ("layout block", MINI + "\nlayout { }", "a"),
    # `checks` now belongs to the self-hosted workbench (checks.cases).
    ("both forms", MINI.replace("start = File", "start = File\n    forms = module, embedded"), "a b"),
    ("unknown form", MINI.replace("start = File", "start = File\n    forms = module, other"), "a"),
    ("endless repetition", MINI.replace("File = WORD* EOF", "File = (WORD?)* EOF"), "a"),
    ("undeclared names", MINI.replace("File = WORD* EOF", 'File = WORD* Missing "nope" EOF @define(thing, label)'), "a"),
    ("runtime outside", MINI.replace("start = File", 'start = File\n    runtime = "../escape.flet"'), "a"),
    ("runtime missing", MINI.replace("start = File", 'start = File\n    runtime = "runtime/none.flet"'), "a"),
    ("unknown label", MINI + '\nlower {\n    File = "{each words}"\n}\n', "a"),
    ("runaway output", MINI + '\nlower {\n    WORD = "<<204800*x>>"\n}\n', "a b c d e f"),
    ("self splice", NESTED + '\nlower {\n    Item = "{File}"\n}\n', "(())"),
    ("doubling steps", NESTED + '\nlower {\n    Item = "{inner}{inner}"\n}\n', "<<60*(>><<60*)>>"),
    ("doubling output", NESTED + '\nlower {\n    Item = "x{inner}{inner}"\n}\n', "<<60*(>><<60*)>>"),
    ("deep groups", rules("File = <<100000*(>>WORD<<100000*)>> EOF"), "a"),
    ("chained labels", rules("File = <<50000*a:>>WORD EOF"), "a"),
    ("three suffixes", rules("File = WORD??? EOF"), "a"),
    ("many suffixes", rules("File = WORD<<100000*?>> EOF"), "a"),
    ("many arguments", rules("File = WORD* EOF @node(<<9999*fold, >>fold)"), "a"),
    ("hundred problems", rules("File = " + " ".join("Missing%d" % i for i in range(120)) + " EOF"), "a"),
    ("nullable group", rules("File = (B B)* EOF\n    B = WORD?"), "a"),
    ("recursion behind nullable", rules("File = X EOF\n    X = (B B) X WORD / WORD\n    B = WORD?"), "a"),
    ("deep modes", 'language nest {\n    start = File\n}\ntokens {\n    skip  ws    = /[ \\t\\n]+/\n    token OPEN  = "(" push inner\n    token CLOSE = ")"\n}\nmode inner {\n    token OPEN  = "(" push inner\n    token CLOSE = ")" pop\n}\nrules {\n    File = (OPEN / CLOSE)* EOF\n}', "<<100*(>><<100*)>>"),
    ("guessed recovery", 'language guess {\n    start = File\n}\ntokens {\n    skip  ws   = /[ \\t\\n]+/\n    token WORD = /[a-z]+/\n    token BANG = "!"\n    token ASK  = "?"\n    token SEMI = ";"\n}\nrules {\n    File = (A / B) EOF\n    A    = BANG Item* BANG\n    B    = BANG WORD* ASK\n    Item = WORD SEMI\n    recover Item until SEMI\n}', "! x ?"),
    ("labelled recovery", 'language labelled {\n    start = File\n}\ntokens {\n    skip  ws   = /[ \\t\\n]+/\n    token WORD = /[a-z]+/\n    token BANG = "!"\n    token SEMI = ";"\n}\nrules {\n    File = BANG items:Item* BANG EOF\n    Item = WORD SEMI\n    recover Item until SEMI\n}', "! x y ; z ; !"),
    ("duplicate line", 'language defs {\n    start = File\n}\ntokens {\n    skip    ws   = /[ \\t\\n]+/\n    keywords "def"\n    token   WORD = /[a-z]+/\n}\nrules {\n    File = items:Item* EOF\n           @scope(file)\n    Item = "def" name:WORD\n           @define(thing, name, unique)\n}', "\n\ndef a\ndef a\n"),
    # What a file of the reader's own may hold wrong, beyond the C# tests.
    ("empty file", "", "a"),
    ("no tokens", "language mini {\n    start = File\n}\nrules {\n    File = EOF\n}", "a"),
    ("no start", MINI.replace("start = File", 'version = "1"'), "a"),
    ("unknown start", MINI.replace("start = File", "start = Other"), "a"),
    ("bad id", MINI.replace("mini", "Mini"), "a"),
    ("bad option", MINI.replace("/[a-z]+/", "/[a-z]+/ colour"), "a"),
    ("options", MINI.replace("/[a-z]+/", "/[a-z]+/ as Keyword.x complete sql complete sql push other"), "a"),
    ("froglet entry", MINI.replace("/[a-z]+/", '/[a-z]+/ push froglet.thing until "ab"'), "a"),
    ("skip options", MINI.replace("/[ \\t\\n]+/", "/[ \\t\\n]+/ complete sql pop"), "a"),
    ("empty literal", MINI.replace("/[a-z]+/", '""'), "a"),
    ("unclosed text", MINI.replace("/[a-z]+/", '"abc'), "a"),
    ("bad escape", MINI.replace("/[a-z]+/", '"a\\qb"'), "a"),
    ("unclosed pattern", MINI.replace("/[a-z]+/", "/abc"), "a"),
    ("long pattern", MINI.replace("[a-z]+", "<<257*a>>"), "a"),
    ("mode twice", MINI + "\ntokens { }", "a"),
    ("default mode", MINI + "\nmode default { }", "a"),
    ("unknown recovery", MINI.replace("EOF\n", "EOF\n    recover Item until SEMI\n"), "a"),
    ("rule twice", MINI.replace("EOF\n", "EOF\n    File = EOF\n    lower = EOF\n"), "a"),
    ("annotations", MINI.replace("EOF\n", "EOF @scope() @define(a) @define(a, b, c) @ref(a) @node(x, y: z)\n"), "a"),
    ("unknown annotation", MINI.replace("EOF\n", "EOF @other(a)\n"), "a"),
    ("splices", MINI + '\nlower {\n    File = "{WORD:upper} {WORD: int} {a b} {each a sep} {runtime} {nothing"\n    WORD = "x"\n    WORD = "y"\n    Other = "z"\n}\n', "a"),
    ("quoted lines", MINI + '\nlower {\n    File = """\n        one {"x"}\n          two\n\n        {each WORD}{ three }\n        """\n}\n', "a"),
    ("local names", MINI.replace("WORD* EOF", "words:WORD* EOF").replace("/[a-z]+/", "/[a-z_0-9\\\\é]+/") + '\nlower {\n    File = "{local.a} {local.b} {local.a} {file.name} {text}{each words sep \\", \\" or \\"none\\"}"\n    WORD = "{text:pascal}={escape(text)}:{unescape(text)}"\n}\n', "ab éd __fl1 a\\\\nb __fl0"),
    ("each or", MINI.replace("WORD* EOF", "words:WORD* EOF") + '\nlower {\n    File = "[{each words sep \\"\\\\n\\" or \\"no\\\\tne\\"}]"\n}\n', ""),
    ("typed splices", MINI.replace("WORD* EOF", "a:WORD b:WORD EOF") + '\nlower {\n    File = "{a: Int}{b: String}{a:camel}"\n}\n', "ab while"),
    ("names", MINI.replace("/[a-z]+/", "/[a-z_]+/"), "while __x while ok"),
    ("bad characters", MINI, "a %% b %<<30*#>> é😀\n%\n"),
    ("unexpected end", MINI.replace("WORD* EOF", 'WORD WORD "!"').replace("/[a-z]+/", '/[a-z]+/\n    token BANG = "!"'), "a b"),
    ("too deep", NESTED, "<<600*(>><<600*)>>"),
    ("alternative past the group", MINI.replace("/[a-z]+/", "/[a-z]+)|(!!/").replace("/[ \\t\\n]+/", "/[ \\t\\n?]+/"), "ab ?? cd !!"),
    ("dialogue modes", DLG, 'dialogue d(gold: Int)\nscene a\n    Bob: "Hi {gold + 1} \\"x\\""\nend\n'),
    ("dialogue braces", DLG, 'dialogue d(names: List<String>)\nscene a\n    Bob: "{"}" + names[0]}"\nend\n'),
    ("dialogue comments", DLG, "# a comment\ndialogue d()\n%%%\nscene a\nend\n"),
    ("dialogue unclosed hole", DLG, 'dialogue d()\nscene a\n    Bob: "{gold\n'),
    ("dialogue empty hole", DLG, 'dialogue d()\nscene a\n    Bob: "{ }"\nend\n'),
    ("dialogue without a name", DLG, "dialogue d()\nscene\n"),
    ("dialogue recovery", DLG, 'dialogue d()\nscene a\n    Bob "no colon"\n    Bob: "fine"\nend\n'),
    ("dialogue comment in a hole", DLG, 'dialogue d(gold: Int)\nscene a\n    Bob: "You have {gold + 1 // the next coin\n} coins"\nend\n'),
    ("dialogue text", DLG, 'dialogue d()\nscene a\n    Bob: "$5 \\" \\\\ \\{x\\}"\nend\n'),
    ("dialogue keyword", DLG, "dialogue d()\nscene while\nend\n"),
]

DATA = {
    "json": ['{"a":1,"b":1.5,"c":"x$\\"y\\n","d":true,"e":[1,2],"f":{"g":1},"h":1e3,"i":1.0,"j":{}}', "", "{", "[1,2", '{"a":1,}', '{"a":1,"a":2}', '{"a":nul}', '{"a":01}', '{"a":1.}', '{"a":"\\q"}', '{"a" 1}', '{"a":null}', "[]", '{"a":[1,"b"]}', '{"while":1}', '{"a":\n "é" 3}', '[{"id":1,"n":"x"},{"id":2,"n":"y"}]', '[{"n":1},{"n":"y"}]', '[{"n":1},{"m":1}]', '[{"id":1},{"id":1}]', '[{"id":1.5}]', "[1,2,3]", "[{}]"],
    "dataset": ['[{"n":1}]', '[{"id":"a","v":1.5},{"id":"b","v":2.5}]', '{"a":1}'],
    "csv": ['id,name\n1,"a ""q"" b"\n2,c\n', "a,b\n1\n", "", "a,a\n1,2\n", 'a\n"x', 'a\n"x"y\n', "a,b\r\n1.0,true\r\n2.5e3,false\r\n", "a,b\n1,\n2,x\n", "a\n1e400\n", "a\n007\n", "a\n-5\n+5\n"],
    "env": ["# c\nA=1\nexport B=\"x\\ny\"\nC='q $x' # t\nD= a b # c\nE=\n", "1A=2", "A=1\nA=2", 'A="x', 'A="x" y', 'A="\\q"'],
    # Of the four formats C# reads with a library, what is not refused in the library's own words.
    "xml": ['<r a="1" b="x"><c>5</c><c>6</c><d>t</d></r>', "<r>5</r>", "<r><a>1</a>text</r>", "<r/>", '<?xml version="1.0"?>\n<!-- c -->\n<r>a &amp; &#65;<![CDATA[<b>]]></r>\n'],
    "yaml": ["a: 1\nb: \"x\"\nc: 1.5\nd: true\ne:\n  - 1\n  - 2\nf: 'it''s'\n", "a: null\n", "- 1\n- 2\n", "a: |\n  l1\n  l2\nb: >\n  f1\n  f2\n", "a: [1, 2]\nb: {c: 1}\n", "a: &x 1\n", "a: 1\na: 2\n", "- id: 1\n  n: x\n- id: 2\n  n: y\n", 'a: x # c\nb: "a\\tb\\u00e9"\n', "---\na: 1\n...\n", "", "a: one\n  two\nb: 'x\n\n  y'\nc:\n- 1.5\n- 2.5\n"],
    "toml": ["a = 1\nb = \"x\"\nc = 1.5\nd = true\ne = [1, 2]\nf = 'lit'\ng = 0x10\nh = 1_000\ni = \"\"\"\nm1\nm2\"\"\"\n", "a = 1.0\n", "a = 1\na = 2\n", "a = \n", "[t]\na = 1\n[t.u]\nb = 2\n", "[[p]]\nx = 1\n[[p]]\nx = 2\n", "a = [1.0, 2.5]\n", "a = inf\n"],
    "kdl": ['a 1\nb "x"\nc 1.5\nd #true\ne 1 2\n', "a 1.0\n", "a x=1\n", "a 1 x=2\n", "a {\n  b 1\n}\n", "a\n", "a 1; b 2\n", "a 1\na 2\n", "// c\na 1 /* x */\n", "a bare\n", "a 0x10\n", "a 1_000\n", 'a "x\\ny"\n', "a -5\n"],
    "ini": ["; c\na=1\n[s]\nb = x\nc=1.5\n[t]\nd=true\n", "a=1\na=2\n", "x"],
}


def repository_files():
    """(grammar, input) of every document a grammar of the repository lowers."""
    found = []
    for manifest in sorted(glob.glob(ROOT + "/Examples/modular/**/project.pad", recursive=True) + glob.glob(ROOT + "/Tests/Froglet.Conformance/modular/**/project.pad", recursive=True)):
        folder = os.path.dirname(manifest)
        blocks = "".join(re.findall(r"languages\s*\{([^}]*)\}", open(manifest).read()))
        for extension, grammar in re.findall(r'(\w+)\s*=\s*"([\w.\-/]+)"', blocks):
            if grammar.endswith(".fgram"):
                found += [(folder + "/" + grammar, path) for path in sorted(glob.glob(folder + "/**/*." + extension, recursive=True))]
    found += [(ROOT + "/" + DLG, path) for path in sorted(glob.glob(ROOT + "/Editors/Languages/dialogue/corpus/*.dlg")) + [ROOT + "/Examples/Froglet/dialogue/tavern.dlg"]]
    return [(os.path.relpath(a, ROOT), os.path.relpath(b, ROOT)) for a, b in found]


# ---------------------------------------------------------------- random patterns, for the length of their matches

def random_pattern(depth, rng):
    """A pattern over a, b, c and line feeds, with the repetitions of repetitions where engines differ."""
    choice = rng.random()
    if depth == 0 or choice < 0.3:
        return rng.choice(["a", "b", "a", "b", "[ab]", "c", ".", "^", "$", "\\b", "\\n", ""] if rng.random() < 0.35 else ["a", "b", "a", "b", "[ab]", "c"])
    if choice < 0.55:
        return "".join(random_pattern(depth - 1, rng) for _ in range(rng.randint(2, 3)))
    if choice < 0.75:
        return ("(" if rng.random() < 0.5 else "(?:") + "|".join(random_pattern(depth - 1, rng) for _ in range(rng.randint(2, 3))) + ")"
    inner = random_pattern(depth - 1, rng)
    if not inner:
        return inner
    return ("(" if rng.random() < 0.5 else "(?:") + inner + ")" + rng.choice(["*", "+", "?", "{2}", "{0,2}", "{1,2}", "{2,}", "{1,3}"]) + ("?" if rng.random() < 0.35 else "")


def probe_grammar(patterns):
    """One mode per pattern: `@3:` tries the third pattern on what follows; its match is written between brackets."""
    count = range(len(patterns))
    grammar = "language probe {\n    start = File\n}\ntokens {\n" + "".join('    token K%d = "@%d:" push m%d\n' % (i, i, i) for i in count)
    grammar += '    token REST = /[^@]+/\n    token AT = "@"\n}\n'
    grammar += "".join("mode m%d {\n    token P = /%s/ pop\n    token N = /[\\s\\S]/ pop\n}\n" % pair for pair in enumerate(patterns))
    grammar += "rules {\n    File = Any* EOF\n    Any = " + " / ".join("K%d" % i for i in count) + " / REST / AT / P / N\n}\nlower {\n"
    grammar += '    P = "[{text}]"\n    N = "!"\n    REST = ""\n    AT = ""\n' + "".join('    K%d = "\\n"\n' % i for i in count) + "}"
    return grammar


def match_case(name, patterns, texts):
    text = "".join("@%d:%s" % (i, t) for i in range(len(patterns)) for t in texts)
    return "%%%%%% case %s\n%%%%%% grammar\n%s\n%%%%%% input\n%s\n%%%%%% lowered\n%s\n" % (name, probe_grammar(patterns), text, lowered(probe_grammar(patterns), text)["out"])


UNICODE = [r"\w+", r"\W+", r"\p{Lu}+", r"\P{L}+", r"\p{IsGreek}+", r"[\p{L}-[\p{IsCyrillic}]]+", r"\s+", r"\d+", r"(?i)é+", r"(?i:k)+", r"(?i)[à-ü]+", r"[^\x00-\x7f]+", r"\bé\w*\b", r"\u20ac", r"(?i)ω|σ+", r"\p{Sm}+", r"[\p{Nd}\p{Pc}]+", r"\p{_xmlI}\p{_xmlC}*"]
UNICODE_TEXTS = ["Éé", "éÀx1", "ΑβΩ", "Жд", "\u00a0\u2003x", "٣४5", "\u212aKk", "ÀÿÜ÷", "€x", "ΣσςΩ", "∑+=<", "_١a", "日本語", "ﬁ", "😀a", "\u200da", "ǅǆ"]


def main():
    out = []
    for name, grammar, text in CASES:
        is_file = grammar == DLG
        content = open(ROOT + "/" + grammar, encoding="utf-8").read() if is_file else grammar
        runtime = [("runtime/dialogue.flet", "")] if is_file else []
        out.append("%%% case " + name + "\n" + ("%%% grammar-file " + grammar + "\n" if is_file else "%%% grammar\n" + grammar + "\n"))
        out.append("%%% input\n" + text + "\n" + expectation(lowered(content, text, files=runtime)))
    for language in DATA:
        for index, text in enumerate(DATA[language]):
            out.append("%%%%%% case %s %d\n%%%%%% data interop.%s\n%%%%%% input\n%s\n" % (language, index + 1, language, text))
            out.append(expectation(lowered(None, text, extension=language, language="interop." + language)))
    for grammar, path in repository_files():
        out.append("%%% case " + path + "\n%%% grammar-file " + grammar + "\n%%% input-file " + path + "\n" + expectation(lowered_file(ROOT + "/" + path)))
    open(HERE + "/lowering.cases", "w", encoding="utf-8", newline="").write("".join(out))

    lines = []
    for line in open(HERE + "/patterns.txt", encoding="utf-8").read().split("\n"):
        if not line:
            continue
        pattern = line[3:].split(" => ")[0]
        answer = lowered(MINI.replace("/[a-z]+/", "/" + pattern + "/"), "a")
        said = answer["err"].split("\n")[0].partition("the pattern /" + pattern + "/ ")[2] if "FLW1000" in answer["err"] else ""
        kind, _, reason = said.partition(": ")
        lines.append("OK " + pattern if not said else ("NB " if kind.startswith("needs") else "RE ") + pattern + " => " + reason)
    open(HERE + "/patterns.txt", "w", encoding="utf-8", newline="").write("\n".join(lines) + "\n")

    out = [match_case("unicode", UNICODE, UNICODE_TEXTS)]
    for seed in range(1, 9):
        rng = random.Random(seed)
        patterns = [p for p in (random_pattern(4, rng) for _ in range(200)) if p and len(p) < 120][:50]
        texts = ["".join(rng.choice("ababc\n") for _ in range(rng.randint(0, 7))) for _ in range(8)]
        out.append(match_case("random %d" % seed, patterns, texts))
    open(HERE + "/matches.cases", "w", encoding="utf-8", newline="").write("".join(out))


main()
