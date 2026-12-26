#!/usr/bin/env bash
# bash Tools/FrogCliSelfHost/tests/LanguageMatrix.sh <self-hosted frog> [work folder]
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
python3 -I -X utf8 - "$1" "$root" "${2:-${TMPDIR:-/tmp}}" <<'PY'
import json, os, subprocess, sys, tempfile, unittest
from pathlib import Path

frog, root, parent = (Path(arg).resolve() for arg in sys.argv[1:])
parent.mkdir(parents=True, exist_ok=True)
scratch = tempfile.TemporaryDirectory(dir=parent, prefix="language matrix ")
work = Path(scratch.name) / "project"
work.mkdir()
book = work.parent / "pages"
env = dict(os.environ, PWD=str(work), FROG_CWD=str(work), FROG_REPO_ROOT=str(root), FROGLET_LANGUAGES="")
inputs = {}

def fixture(name, text):
    data = text.encode("utf-8")
    with (work / name).open("xb") as file:
        file.write(data)
    inputs[name] = data
    return name

fixture("project.pad", '''project demo.prices {
    version = "1.0.0"
    include std
    languages {
        calcul = "calcul.fgram"
        ledger = "ledger.fgram"
    }
}
''')
fixture("prices.flet", (root / "Examples/modular/library-doc/prices.flet").read_bytes().decode())

fixture("values.fgram", r'''tokens {
    skip SPACE = /[ \t\r\n]+/
    token PATH = /[a-z]+(\.[a-z]+)+/
    token ID = /[a-z][a-z0-9_]*/
    token NUMBER = /[0-9]+(\.[0-9]+)?/ numeric as number
    token STRING = /"([^"\\\r\n]|\\[nrt"\\])*"/ as string
}
rules {
    /// Read all commands in order.
    File = lines:Command+ EOF
    /// Import, print or branch.
    Command = Use / Print / Branch
    /// A literal, call or grouped calculation.
    Atom = Number / STRING / Call / Group
    /// Keep the digits as written.
    Number = digits:NUMBER
}
lower {
    File = core.module(lines)
    Print = core.print(value)
    Branch = core.branch(test, yes, no)
    Use = core.library(path, name)
    Member = core.member(object, name)
    Call = core.call(function, arguments)
    Number = core.number(digits)
    Group = "{inner}"
}
''')

fixture("calcul.fgram", r'''/// Calculate with words and indented branches.
/// ```calcul
/// affiche 12 moins ( 5 moins 2 )
/// affiche 2 plus 3 fois 4
/// ```
/// ```output
/// 9
/// 14
/// ```
language calcul { start = File indentation = spaces }
tokens {
    skip NOTE = /#[^\r\n]*/ as comment
    keywords "importe" "comme" "affiche" "si" "sinon" "de" "avec" "et" "(" ")"
    keywords "plus" "moins" "fois" "négatif" "égale" as operator
}
include "values.fgram"
rules {
    /// Import a library by its full name.
    Use = "importe" path:PATH "comme" name:ID
    /// Print one value.
    Print = "affiche" value:Expr
    /// Choose a block.
    Branch = "si" test:Expr INDENT yes:Command+ DEDENT ("sinon" INDENT no:Command+ DEDENT)?
    /// Call a library function.
    Call = function:Member "avec" arguments:Expr % "et"
    /// The function precedes its library.
    Member = name:ID "de" object:ID
    /// Group a calculation.
    Group = "(" inner:Expr ")"
}
/// Multiplication binds more tightly than addition.
operators Expr over Atom {
    /// Test equality.
    left "égale" = core.equal(left, right)
    /// Subtract.
    left "moins" = core.subtract(left, right)
    /// Add.
    left "plus" = core.add(left, right)
    /// Multiply.
    left "fois" = core.multiply(left, right)
    /// Negate.
    prefix "négatif" = core.negate(value)
}
''')
fixture("ledger.fgram", r'''/// Calculate with punctuation and explicit block boundaries.
/// ```ledger
/// emit 12 - 5 - 2 ;
/// emit 2 + [ 3 × 4 ] ;
/// ```
/// ```output
/// 9
/// 14
/// ```
language ledger { start = File }
tokens {
    skip NOTE = /\/\/[^\r\n]*/ as comment
    keywords "bind" "to" "emit" "when" "else" "{" "}" "::" "(" ")" "," ";" "[" "]"
    keywords "+" "-" "×" "~" "==" as operator
}
include "values.fgram"
rules {
    /// Bind an alias first.
    Use = "bind" name:ID "to" path:PATH ";"
    /// Print one value.
    Print = "emit" value:Expr ";"
    /// Choose a block.
    Branch = "when" test:Expr "{" yes:Command+ "}" ("else" "{" no:Command+ "}")?
    /// Call a library function.
    Call = function:Member "(" arguments:Expr % "," ")"
    /// The library precedes its function.
    Member = object:ID "::" name:ID
    /// Group a calculation.
    Group = "[" inner:Expr "]"
}
/// Addition binds more tightly than multiplication.
operators Expr over Atom {
    /// Test equality.
    left "==" = core.equal(left, right)
    /// Multiply.
    left "×" = core.multiply(left, right)
    /// Add.
    left "+" = core.add(left, right)
    /// Subtract from right to left.
    right "-" = core.subtract(left, right)
    /// Negate.
    prefix "~" = core.negate(value)
}
''')

# Independent source texts: no translation becomes the oracle for another one.
quoted = r'"café 🐸 \"#\" // \\ fin"'
invoice = {
    "calcul": "importe demo.prices comme p\naffiche subtotal de p avec 2 plus 3 fois 4 et 3",
    "ledger": "bind p to demo.prices ;\nemit p :: subtotal ( 2 + [ 3 × 4 ] , 3 ) ;",
    "froglet": "import demo.prices as p;\nprint(p.subtotal(2 + 3 * 4, 3));",
}
cases = {
    "invoice": (invoice["calcul"], invoice["ledger"]),
    "nested": (f'si 1 égale 1\n    si 2 égale 3\n        affiche 7\n    sinon\n        # 🐸\n        affiche {quoted}\n'
               'sinon\n    affiche 0\n# fin',
               f'when 1 == 1 {{\n    when 2 == 3 {{\n        emit 7 ;\n    }} else {{\n        // 🐸\n        emit {quoted} ;\n    }}\n'
               '} else {\n    emit 0 ;\n}\n// fin'),
    "precedence": ("affiche négatif ( 2 plus 3 ) fois 4\naffiche 2 fois 3 plus 4",
                   "emit ~ [ 2 + 3 ] × 4 ;\nemit [ 2 × 3 ] + 4 ;"),
    "associativity": ("affiche 20 moins 9 moins 5\naffiche 12 moins ( 5 moins 2 )",
                      "emit [ 20 - 9 ] - 5 ;\nemit 12 - 5 - 2 ;"),
    "example": ("affiche 12 moins ( 5 moins 2 )\naffiche 2 plus 3 fois 4",
                "emit 12 - 5 - 2 ;\nemit 2 + [ 3 × 4 ] ;"),
    "digits": ("affiche 0.1250\naffiche 9223372036854775807", "emit 0.1250 ;\nemit 9223372036854775807 ;"),
    "unicode": (f'# e\u0301 🐸\naffiche {quoted}\naffiche 8 fois 8\n# 終', f'// e\u0301 🐸\nemit {quoted} ;\nemit 8 × 8 ;\n// 終'),
}

def grammar(lang):
    return lang if lang == "froglet" else lang + ".fgram"

def fence(tag, text):
    return f"```{tag}\n{text}\n```"

def tabs(source, raw, targets):
    result = f":::: tabs\n::: tab {source}\n{raw}\n:::\n"
    for tag, text in targets:
        result += f"::: tab {tag}\n{fence(tag, text)}\n:::\n"
    return result + "::::"

written = dict(invoice, froglet="import demo.prices as p ;\nprint ( p . subtotal ( 2 + 3 * 4 , 3 ) ) ;")
originals = {lang: fence(lang + " run", text) for lang, text in invoice.items()}
syntax = fence("fletx syntax", 'var label = <p>café 🐸</p>;') + "\n\n" + fence("moss syntax", "style label { color: #369 }")
nested = fence("calcul", cases["nested"][0])
fixture("README.md", "\n\n".join([*originals.values(), nested, syntax]))

# Only the two custom languages can represent this quoted text.
literal = fence("calcul", 'affiche "café"')
translated = tabs("calcul", literal, [("ledger", 'emit "café" ;')])
(work / "docs").mkdir()
hidden = "<!--\n" + literal + "\n-->"
fixture("docs/hidden.md", hidden)
# Four spaces introduce an indented code block. Its literal ~~~ opens no fence.
indent = "    ~~~\n\n"
fixture("docs/indent.md", indent + literal)
fixture("docs/visible.md", literal)

class Matrix(unittest.TestCase):
    def run_frog(self, *args, error=None):
        p = subprocess.run([frog, *args], cwd=work, env=env, capture_output=True, timeout=60)
        err = p.stderr.decode()
        if error is not None:
            self.assertEqual(p.stdout, b"", (args, p.returncode, err))
            self.assertEqual(p.returncode, 1, (args, err))
            for fragment in error:
                self.assertIn(fragment, err, args)
        else:
            self.assertEqual(p.returncode, 0, (args, err))
        return p.stdout.decode()

    def test_round_trips(self):
        for key, texts in cases.items():
            paths = [fixture(key + "." + lang, text) for lang, text in zip(("calcul", "ledger"), texts)]
            for i, target in enumerate(("ledger", "calcul")):
                with self.subTest(case=key, to=target):
                    self.assertEqual(self.run_frog("translate", paths[i], "--to", target + ".fgram"), texts[1-i])
            with self.subTest(case=key, check="lower"):
                lowered = self.run_frog("lower", paths[0])
                self.assertEqual(lowered, self.run_frog("lower", paths[1]))
                if key == "invoice":
                    self.assertEqual(lowered, "import demo.prices as p;\nprint(p.subtotal((2 + (3 * 4)), 3));")
                if key == "associativity":
                    self.assertEqual(lowered, "print(((20 - 9) - 5));\nprint((12 - (5 - 2)));")

    def test_crlf_maps(self):
        # Repeated values need the correct occurrence even after moving a library alias.
        for key, tokens in [
            ("invoice", [(26, "p"), (8, "demo.prices"), (49, "p"), (37, "subtotal"),
                         (56, "2"), (63, "3"), (70, "4"), (75, "3")]),
            ("unicode", [(1, " e\u0301 🐸"), (17, quoted), (52, "8"), (59, "8"), (63, " 終")]),
        ]:
            with self.subTest(case=key):
                original, expected = cases[key]
                source = original.replace("\n", "\r\n")
                name = fixture(key + "-crlf.calcul", source)
                args = ("translate", name, "--to", "ledger.fgram")
                self.assertEqual(self.run_frog(*args), expected)
                mapping = json.loads(self.run_frog(*args, "--map"))
                self.assertEqual(Path(mapping["source"]).name, name)
                self.assertEqual(mapping["generated"], "<translated>")
                src, dst = source.encode("utf-16-le"), expected.encode("utf-16-le")
                at, copies, operators = 0, [], []
                for s in mapping["segments"]:
                    self.assertEqual(s["generatedStart"], at)
                    start, size, length = s["sourceStart"], s["sourceLength"], s["generatedLength"]
                    self.assertTrue(0 <= start < start + size <= len(src) // 2 and length > 0, s)
                    before = src[2*start:2*(start+size)].decode("utf-16-le")
                    after = dst[2*at:2*(at+length)].decode("utf-16-le")
                    if s["verbatim"]:
                        self.assertEqual(before, after)
                        copies.append((start, after))
                    if after in ("+", "×", "//"):
                        self.assertEqual(before, {"+": "plus", "×": "fois", "//": "#"}[after])
                        operators.append(after)
                    at += length
                self.assertEqual(2*at, len(dst))
                self.assertEqual(copies, tokens)
                self.assertEqual(operators, ["+", "×"] if key == "invoice" else ["//", "×", "//"])

    def test_prefix_chains(self):
        # A writer may group the inner negation. Both spellings must give the same tree.
        signs = {
            "calcul": fixture("signs.calcul", "affiche négatif négatif 0.25 moins négatif 1"),
            "ledger": fixture("signs.ledger", "emit ~ ~ 0.25 - ~ 1 ;"),
        }
        for source, target in [("calcul", "ledger"), ("ledger", "calcul")]:
            with self.subTest(target=target):
                self.assertEqual(self.run_frog("lower", signs[source]), "print(((-(-0.25)) - (-1)));")
                result = self.run_frog("translate", signs[source], "--to", grammar(target))
                self.assertEqual(result, self.run_frog("translate", signs[target], "--to", grammar(target)))
                path = fixture("translated." + target, result)
                self.assertEqual(self.run_frog("lower", path), "print(((-(-0.25)) - (-1)));")

    def test_prefix_without_groups(self):
        # In Bare, consecutive signs are the only way to express a double negation.
        bare = fixture("bare.fgram", '''/// Accept consecutive prefix signs without brackets.
/// ```bare
/// emit ~ ~ 5 ;
/// ```
/// ```output
/// 5
/// ```
language bare { }
extends "ledger.fgram"
rules {
    /// Begin with a number.
    Atom = Number
}
''')
        page = json.loads(self.run_frog("doc", bare, "--check", "--json"))
        self.assertEqual((page["examplesCompiled"], page["outputsChecked"]), (1, 1))
        one = fixture("one.calcul", "affiche négatif 5")
        two = fixture("two.calcul", "affiche négatif négatif 5")
        self.assertEqual(self.run_frog("translate", one, "--to", bare), "emit ~ 5 ;")
        self.assertEqual(self.run_frog("lower", two), "print((-(-5)));")
        self.assertEqual(self.run_frog("translate", two, "--to", bare), "emit ~ ~ 5 ;")

    def test_refusals(self):
        for name, body, code, place, reason in [
            ("overflow.calcul", 'affiche "🐸" plus 9223372036854775808', "FLW1001", "2:19", "signed 64-bit"),
            ("quote.calcul", 'affiche "unfinished', "FLW1001", "2:9", "not a token"),
            ("indent.calcul", "si 1 égale 1\n    affiche 2\n  affiche 3", "FLW1001", "4:1", "inconsistent indentation"),
            ("comment.calcul", 'affiche "🐸" # inline', "FLW1202", "2:14", "separate comment"),
            ("alias.calcul", "importe demo.prices comme bind", "FLW1002", "2:27", "target 'ledger'"),
            ("alias.ledger", "bind affiche to demo.prices ;", "FLW1002", "2:6", "target 'calcul'"),
        ]:
            first, target = ("affiche 1", "ledger.fgram") if name.endswith(".calcul") else ("emit 1 ;", "calcul.fgram")
            fixture(name, first + "\r\n" + body)
            for flags in [(), ("--map",)]:
                with self.subTest(case=name, flags=flags):
                    self.run_frog("translate", name, "--to", target, *flags, error=(code, name + ":" + place, reason))

    def test_docs(self):
        order = {
            "calcul": [("négatif", "prefix"), ("fois", "left"), ("plus", "left"), ("moins", "left"), ("égale", "left")],
            "ledger": [("~", "prefix"), ("-", "right"), ("+", "left"), ("×", "left"), ("==", "left")],
        }
        for i, lang in enumerate(("calcul", "ledger")):
            with self.subTest(language=lang):
                page = json.loads(self.run_frog("doc", lang + ".fgram", "--json", "--check"))
                self.assertEqual((page["examplesCompiled"], page["outputsChecked"]), (1, 1))
                forms = {f["name"]: f for f in page["forms"]}
                self.assertEqual(forms["File"]["example"], cases["example"][i])
                self.assertEqual(forms["Use"]["calls"], ["core.library"])
                self.assertEqual(forms["Branch"]["calls"], ["core.branch"])
                self.assertEqual("INDENT" in forms["Branch"]["shape"], lang == "calcul")
                self.assertEqual([(json.loads(op["shape"]), op["fixity"]) for op in page["operators"]], order[lang])
                self.assertEqual([op["priority"] for op in page["operators"]], [5, 4, 3, 2, 1])

    def test_wrong_precedence(self):
        bad = fixture("verify.fgram", '''/// Check a second result after a correct one.
/// ```verify
/// emit 8 ;
/// emit 2 + 3 × 4 ;
/// ```
/// ```output
/// 8
/// 14
/// ```
language verify { }
extends "ledger.fgram"
''')
        self.run_frog("doc", bad, "--check", "--json", "-o", "failed.json",
                      error=("FLW1000", "verify.fgram:3:", "output mismatch", r'got "8\n20\n"'))
        self.assertFalse((work / "failed.json").exists())

    def test_bundled_docs(self):
        bundled = root / "Tools/FletSelfHost/Bundled/froglet.grammar"
        for lang in ("froglet", "fletx", "moss"):
            with self.subTest(language=lang):
                args = ("doc", bundled / (lang + ".fgram"), "--json")
                checked = json.loads(self.run_frog(*args, "--check"))
                static = json.loads(self.run_frog(*args, "--declarations"))
                self.assertTrue(static["declarationsOnly"])
                for key in ("examplesCompiled", "outputsChecked", "examplesSyntaxChecked"):
                    self.assertEqual(static[key], 0)
                self.assertEqual(checked["language"], lang)
                if lang == "froglet":
                    self.assertGreater(checked["examplesCompiled"], 0)
                    self.assertGreater(checked["outputsChecked"], 0)
                    self.assertEqual(checked["examplesSyntaxChecked"], 0)
                else:
                    self.assertEqual((checked["examplesCompiled"], checked["outputsChecked"]), (0, 0))
                    self.assertGreater(checked["examplesSyntaxChecked"], 0)
                for key in ("forms", "operators"):
                    definitions = [{k: v for k, v in item.items() if k != "example"} for item in checked[key]]
                    self.assertTrue(definitions)
                    self.assertEqual(static[key], definitions)

    def test_markdown(self):
        for source, raw in originals.items():
            path = fixture(source + ".md", raw)
            for target in invoice:
                if target == source:
                    continue
                with self.subTest(source=source, target=target):
                    actual = self.run_frog("translate", path, "--from", grammar(source), "--to", grammar(target))
                    self.assertEqual(actual, tabs(source, raw, [(target, written[target])]))
        raw = fence("flet run", invoice["froglet"]).replace("\n", "\r\n")
        path = fixture("alias.md", raw)
        actual = self.run_frog("translate", path, "--from", "froglet", "--to", "calcul.fgram")
        self.assertEqual(actual, tabs("froglet", raw, [("calcul", written["calcul"])]))
        for label, content in [("branch", nested), ("syntax", syntax), ("quote", fence("calcul", "affiche " + quoted))]:
            with self.subTest(incompatible=label):
                name = fixture(label + ".md", content)
                self.run_frog("translate", name, "--from", "calcul.fgram", "--to", "froglet", error=("FLW1202",))

    def test_markdown_boundaries(self):
        args = ("--from", "calcul.fgram", "--to", "ledger.fgram")
        for name, expected in [("visible.md", translated), ("hidden.md", None), ("indent.md", indent + translated)]:
            with self.subTest(page=name):
                if expected is None:
                    self.run_frog("translate", "docs/" + name, *args, error=("FLW1202",))
                else:
                    self.assertEqual(self.run_frog("translate", "docs/" + name, *args), expected)

    def test_package(self):
        self.run_frog("doc", ".", "--frogpkg", "-o", book)
        expected = []
        for source, raw in originals.items():
            targets = [(lang, written[lang]) for lang in ("froglet", "calcul", "ledger") if lang != source]
            expected.append(tabs(source, raw, targets))
        expected.append(tabs("calcul", nested, [("ledger", cases["nested"][1])]))
        expected.append(syntax)
        self.assertEqual((book / "index.md").read_bytes(), "\n\n".join(expected).encode())
        listed = [p["path"] for p in json.loads((book / "frogdoc.json").read_bytes())["pages"]]
        for lang in ("calcul", "ledger", "froglet", "fletx", "moss"):
            path = f"languages/{lang}.md"
            self.assertEqual(listed.count(path), 1)
            self.assertIn("Declarations only.", (book / path).read_text(encoding="utf-8"))
        for name, expected in [("visible.md", translated), ("hidden.md", hidden), ("indent.md", indent + translated)]:
            with self.subTest(page=name):
                self.assertEqual((book / name).read_bytes().decode(), expected)

    @classmethod
    def tearDownClass(cls):
        for name, data in inputs.items():
            if (work / name).read_bytes() != data:
                raise AssertionError(f"frog changed {name}")

if __name__ == "__main__":
    unittest.main(argv=[sys.argv[0]], verbosity=2)
PY
