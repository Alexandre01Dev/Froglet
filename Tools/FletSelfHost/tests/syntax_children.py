# Writes, in each syntax node class that overrides properties(), an override of getChildren() that lists the same
# child nodes, in the same order, as SyntaxNodeChildren.of(node) finds in properties(), without building the
# properties (every tree walk called properties() on every node: about a tenth of a self-compilation, and the garbage
# it made set off the cycle collector). Run it after changing a node's properties() or adding a node class; --check
# (bundled_lowering.sh style) fails when the file is not what the script writes.
#   python3 Tools/FletSelfHost/tests/syntax_children.py Tools/FletSelfHost/Syntax/SyntaxNodes.flet [--check|--report]
#   python3 Tools/FletSelfHost/tests/syntax_children.py Tools/FletSelfHost/Compilation/AsyncLowerer.flet [--check]
import re, sys

path = sys.argv[1]
report = "--report" in sys.argv
check = "--check" in sys.argv
original = open(path, encoding="utf-8", newline="").read()
nl = "\r\n" if "\r\n" in original[:5000] else "\n"
MARK = "/// The nodes of properties(), in its order, without building it (SyntaxNodeChildren.of's answer)."
FALLBACK = "    return SyntaxNodeChildren.of(this);"

def strip_generated(text):
    # Removes what an earlier run wrote: each marked getChildren with the blank line before it, and each fallback.
    out = []
    lines = text.split(nl)
    i = 0
    while i < len(lines):
        line = lines[i]
        if line.strip() == MARK:
            if out and out[-1].strip() == "":
                out.pop()
            depth = 0
            i += 1
            while True:
                depth += lines[i].count("{") - lines[i].count("}")
                i += 1
                if depth == 0:
                    break
            continue
        if line.strip() == "override fun getChildren(): List<SyntaxNode> {" and i + 2 < len(lines) and \
                lines[i + 1].strip() == FALLBACK.strip() and lines[i + 2].strip() == "}":
            i += 3
            continue
        out.append(line)
        i += 1
    return nl.join(out)

src = strip_generated(original)

TOKENISH = {"SyntaxToken", "SyntaxToken?", "List<SyntaxToken>", "List<SyntaxToken?>", "String", "String?", "Bool",
            "Int", "Int?", "List<String>", "SyntaxKind", "Float", "Float?", "List<Int>", "Bool?", "TextSpan"}

def split_top(s):
    out, depth, cur, quote = [], 0, "", False
    i = 0
    while i < len(s):
        c = s[i]
        if quote:
            cur += c
            if c == "\\":
                cur += s[i + 1]; i += 2; continue
            if c == '"':
                quote = False
        elif c == '"':
            quote = True; cur += c
        elif c in "([{<" and not (c == "<" and depth == 0 and False):
            if c != "<":
                depth += 1
            cur += c
        elif c in ")]}":
            depth -= 1; cur += c
        elif c == "," and depth == 0:
            out.append(cur.strip()); cur = ""
        else:
            cur += c
        i += 1
    if cur.strip():
        out.append(cur.strip())
    return out

def class_spans(text):
    # (name, start, end) of each top-level class, by brace matching from its opening brace.
    spans = []
    for m in re.finditer(r"^(?:export )?(?:abstract )?class (\w+)[^{\n]*\{", text, re.M):
        i = m.end()
        depth = 1
        quote = False
        while depth > 0:
            c = text[i]
            if quote:
                if c == "\\":
                    i += 2; continue
                if c == '"':
                    quote = False
            elif c == '"':
                quote = True
            elif c == "/" and text[i + 1] == "/":
                i = text.index("\n", i); continue
            elif c == "{":
                depth += 1
            elif c == "}":
                depth -= 1
            i += 1
        spans.append((m.group(1), m.start(), i))
    return spans

stats = {"classes": 0, "skipped": 0, "field": 0, "list": 0, "generic": 0}
generics = []
fallback = []
edits = []
for name, start, end in class_spans(src):
    body = src[start:end]
    pm = re.search(r"\n(\s*)override fun properties\(\): List<SyntaxProperty> \{\s*return \[(.*?)\];\s*\}", body, re.S)
    if not pm:
        om = re.search(r"\n(\s*)override fun properties\(\): List<SyntaxProperty> \{", body)
        if om:
            # A properties() this script cannot read: its children stay SyntaxNodeChildren.of's, also when a
            # superclass gets a generated getChildren.
            ind = om.group(1).replace("\r", "").replace("\n", "")
            fallback.append(name)
            edits.append((start + om.start(), nl + ind + "override fun getChildren(): List<SyntaxNode> {" + nl + ind + "    return SyntaxNodeChildren.of(this);" + nl + ind + "}" + nl))
        continue
    if "override fun getChildren" in body:
        sys.exit("%s has a getChildren this script did not write" % name)
    indent = pm.group(1).replace("\r", "").replace("\n", "")
    fields = dict(re.findall(r"^\s*(?:private )?var (\w+): ([^=;\n]+?)\s*(?:=.*)?;?\s*$", body, re.M))
    methods = dict(re.findall(r"^\s*(?:override )?fun (\w+)\(\): ([^{\n]+?)\s*\{", body, re.M))
    entries = split_top(pm.group(2))
    lines = [indent + MARK,
             indent + "override fun getChildren(): List<SyntaxNode> {",
             indent + "    List<SyntaxNode> children = [];"]
    k = 0
    for e in entries:
        m = re.fullmatch(r'property\("(\w+)",\s*(.*)\)', e, re.S) or re.fullmatch(r'SyntaxProperty\(name: "(\w+)",\s*value:\s*(.*)\)', e, re.S)
        if not m:
            sys.exit("%s: cannot read %r" % (name, e))
        expr = m.group(2).strip()
        t = None
        fm = re.fullmatch(r"this\.(\w+)", expr)
        mm = re.fullmatch(r"this\.(\w+)\(\)", expr)
        if fm and fm.group(1) in fields:
            t = fields[fm.group(1)].strip()
        elif mm and mm.group(1) in methods:
            t = methods[mm.group(1)].strip()
        if t is not None and t in TOKENISH:
            stats["skipped"] += 1
            continue
        k += 1
        lm = re.fullmatch(r"List<(\w+Syntax)\??>", t or "")
        if t is not None and fm and re.fullmatch(r"\w+Syntax\??", t) and t.rstrip("?") not in ("SyntaxToken",):
            stats["field"] += 1
            lines += [indent + "    Any? value%d = %s;" % (k, expr),
                      indent + "    if (value%d is SyntaxNode node%d) {" % (k, k),
                      indent + "        children.add(node%d);" % k,
                      indent + "    }"]
        elif lm and fm:
            stats["list"] += 1
            lines += [indent + "    for (item%d in %s) {" % (k, expr),
                      indent + "        Any? element%d = item%d;" % (k, k),
                      indent + "        if (element%d is SyntaxNode node%d) {" % (k, k),
                      indent + "            children.add(node%d);" % k,
                      indent + "        }",
                      indent + "    }"]
        else:
            stats["generic"] += 1
            generics.append("%s.%s: %s (%s)" % (name, m.group(1), expr, t))
            lines += [indent + "    Any? value%d = %s;" % (k, expr),
                      indent + "    if (value%d is SyntaxNode node%d) {" % (k, k),
                      indent + "        children.add(node%d);" % k,
                      indent + "    } else if (value%d is List items%d) {" % (k, k),
                      indent + "        for (item%d in items%d) {" % (k, k),
                      indent + "            if (item%d is SyntaxNode itemNode%d) {" % (k, k),
                      indent + "                children.add(itemNode%d);" % k,
                      indent + "            }",
                      indent + "        }",
                      indent + "    }"]
    lines += [indent + "    return children;", indent + "}"]
    stats["classes"] += 1
    insert_at = start + pm.end()
    edits.append((insert_at, nl + nl + nl.join(lines)))

for at, text in sorted(edits, reverse=True):
    src = src[:at] + text + src[at:]
if report:
    print(stats, "fallback", fallback)
    print("\n".join(generics))
elif check:
    if src != original:
        print("%s: getChildren is not what syntax_children.py writes; run it without --check" % path)
        sys.exit(1)
    print("%s: getChildren of %d classes as properties() lists them" % (path, stats["classes"]))
else:
    open(path, "w", encoding="utf-8", newline="").write(src)
    print(stats)
