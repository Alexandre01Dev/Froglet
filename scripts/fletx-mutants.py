#!/usr/bin/env python3
"""Hand-made mutants of the .fletx work (Docs/froglet/fletx.md): each mutant changes one decision of the markup
scanner, of what the compiler picks for a hole, of std.ui's runtime, of the state lowering or of the page writer; the
.fletx tests must fail on it ("killed"). A mutant the tests do not notice ("survived") is a missing test. The markup
scanner reads untrusted text and decides what a component may hold (rule 6b, class B).

The mutants run in a detached copy of the repository (under FROG_BUILD_ROOT, ~/build by default), so the working tree
is never touched. Usage, from the repository root:

    python3 -I scripts/fletx-mutants.py [--only N[,N...]] [--keep]

Prints one line per mutant and a summary; exits 1 when a mutant survived or the copy does not build.
"""

import os
import shutil
import subprocess
import sys
import time

TESTS = "Tests/Froglet.Js.Tests/Froglet.Js.Tests.csproj"
FILTER = ("FullyQualifiedName~Froglet.Js.Tests.FletxTests|FullyQualifiedName~Froglet.Js.Tests.MossModuleTests|"
          "FullyQualifiedName~Froglet.Js.Tests.FletxExampleTests")

SCAN = "Froglet/Lexing/Lexer.Markup.cs"
FACTS = "Froglet/Lexing/FletMarkupFacts.cs"
PICK = "Froglet/Compilation/BytecodeCompiler.Ui.cs"
UI = "Froglet/StandardLibrary/Ui/StandardUiSource.cs"
STATES = "Froglet/Parsing/Parser.States.cs"
PAGE = "Froglet/Compilation/FletPage.cs"
FORMS = "Froglet/Compilation/FletFormVariants.cs"
COMPILER = "Froglet/Compilation/BytecodeCompiler.cs"
CEXPORTS = "Froglet/Compilation/C/FletCLibraryExports.cs"
MOSS = "Froglet.Moss/MossSourceModuleProvider.cs"

# (file, text, replacement, what it breaks). Each text occurs exactly once in its file.
MUTANTS = [
    (SCAN, "return _previousKind is not (SyntaxKind.IdentifierToken or SyntaxKind.NumberToken",
     "return _previousKind is not (SyntaxKind.NumberToken or SyntaxKind.NumberToken", "a comparison after a name is markup"),
    (SCAN, "if (Markup!.Depth >= MaxMarkupDepth)\n        {\n            ReportMarkup(\"FLET1911\"",
     "if (false)\n        {\n            ReportMarkup(\"FLET1911\"", "no bound on nesting"),
    (SCAN, 'if (FletMarkupFacts.IsRefusedElement(lower) && !(template.InSvg && known && lower is "title"))',
     "if (false)", "no element is refused"),
    (SCAN, "if (FletMarkupFacts.IsUrlAttribute(attribute) && FletMarkupFacts.IsScriptUrl(value))", "if (false)",
     "a javascript: address is taken"),
    (SCAN, 'if (attribute == "style" && FletMarkupFacts.IsUnsafeStyle(value))', "if (false)", "a style with url() is taken"),
    (SCAN, 'bool isEvent = name.Length > 2 && name.StartsWith("on", StringComparison.Ordinal) && char.IsAsciiLetterUpper(name[2]);',
     "bool isEvent = false;", "no attribute is an event"),
    (SCAN, "onHole(holeStart, value, children == 0 && ClosingTagFollows(), isFor);", "onHole(holeStart, value, true, isFor);",
     "every hole is its parent's only child"),
    (SCAN, 'template.Html.Insert(markAt, " data-fx");', "", "an element with a hole is not marked"),
    (SCAN, "text => template.Html.Append(FletMarkupFacts.EscapeText(text)),", "text => template.Html.Append(text),",
     "text is written in the template as markup"),
    (SCAN, '.Append(FletMarkupFacts.EscapeAttribute(value)).Append(\'"\');', '.Append(value).Append(\'"\');',
     "an attribute's value is not escaped"),
    (SCAN, "bool isComponent = char.IsAsciiLetterUpper(name[0]) || name.Contains('.');", "bool isComponent = false;",
     "no tag is a component"),
    (SCAN, "if (!string.Equals(closing, name, StringComparison.Ordinal))", "if (false)", "any closing tag closes"),
    (SCAN, "if (!seen.Add(name))\n            ReportMarkup(\"FLET1917\", $\"The attribute '{name}' is written twice.\"",
     "if (false)\n            ReportMarkup(\"FLET1917\", $\"The attribute '{name}' is written twice.\"", "an attribute twice is taken"),
    (SCAN, "else if (!FletMarkupFacts.IsKnownAttribute(tag, attribute, template.InSvg))", "else if (false)",
     "any attribute is taken"),
    (SCAN, '"state" when !afterExport => LexState(start, next, FletStateMarker.State, tokens),',
     '"state" when !afterExport => LexState(start, next, FletStateMarker.Derived, tokens),', "a state is a derived value"),
    (SCAN, '") {\\nif (" + variable + " == value) {\\nreturn;\\n}\\n" + variable + " = value;\\n"',
     '") {\\n" + variable + " = value;\\n"', "a store's field set to its own value runs its readers"),
    (SCAN, "if (kids.Count > 0)\n        {\n            if (seen.Contains(\"children\"))", "if (false)\n        {\n            if (seen.Contains(\"children\"))",
     "a component's content is dropped"),
    (FACTS, "if (character is '\\t' or '\\n' or '\\r')\n                continue;", "", "a tab hides javascript:"),
    (FACTS, "if (line.Length == 0)\n                continue;", "", "an empty line of text is a space"),
    (FACTS, 'return text.Contains("url(", StringComparison.Ordinal) ||', 'return false && text.Contains("url(", StringComparison.Ordinal) ||',
     "url() in a style is safe"),
    (FACTS, "if (inSvg)\n            return !attribute.StartsWith(\"on\", StringComparison.OrdinalIgnoreCase);",
     "if (inSvg)\n            return true;", "an on… attribute is taken inside svg"),
    (PICK, '"Int" => "I",', '"Int" => "S",', "an Int is shown as a String"),
    (PICK, "if (UiReactive.TryGetValue(name, out string? reactive) && UiMayReadState(value))",
     "if (UiReactive.TryGetValue(name, out string? reactive) && false)", "no hole follows a state"),
    (PICK, "if (!follows)\n            return false;", "if (true)\n            return false;", "no for follows a state"),
    (PICK, 'if (callee is "sg_t" or "sg_d")\n                        reads = true;', 'if (callee is "sg_d")\n                        reads = true;',
     "a function that reads a store's field is not known to"),
    (PICK, "if (letters is null || Array.IndexOf(accepts.Split(' '), letters) < 0)", "if (letters is null)",
     "any type is taken where only some are"),
    (STATES, 'UiCall(token, marker == FletStateMarker.Derived ? "sg_d" : "sg_t"),', 'UiCall(token, "sg_t"),',
     "a derived value is never computed again"),
    (STATES, '[statement, new ExpressionStatementSyntax(UiCall(at, "sg_w"))],', "[statement],", "a write tells no reader"),
    (STATES, "if (_stateScopes is not null && TryGetState(identifier.Text, out _))", "if (false)", "a state may be hidden"),
    (STATES, "if (marker == FletStateMarker.Derived)\n        {\n            Diagnostics.Report(\"FLET1932\"",
     "if (false)\n        {\n            Diagnostics.Report(\"FLET1932\"", "a derived value may be assigned"),
    (UI, "if (sole) { h[i].append(v); } else { h[i].replaceWith(document.createTextNode(v)); }",
     "if (!sole) { h[i].append(v); } else { h[i].replaceWith(document.createTextNode(v)); }", "a text goes to the wrong place"),
    (UI, "setTimeout(fun() { flush(); }, 0);", "", "a write is never flushed"),
    (UI, "for (child in owned) { sg_dispose(child); }", "", "an effect's own effects outlive it"),
    (UI, 'if (name.startsWith("aria-") || name.startsWith("data-")) {', "if (false) {", "aria-selected is an empty attribute"),
    (UI, 'if (before != null && (marks.get(key) ?? "") == mark) {', "if (false) {", "every item is rendered again"),
    (UI, "if (!given.containsKey(key)) {", "if (false) {", "a gone item stays"),
    (UI, "if (!stay[index]) { fx_place(at, sole, node, after); }", "", "an item out of order stays where it was"),
    (UI, "if (v == null) {\n                h[i].removeAttribute(name);\n                return h;\n            }", "",
     "a null attribute is written"),
    (UI, 'throw Error("FLET3307", "The page has no template \'" + id + "\': build the page with its .fletx files (frog build).");',
     "return [];", "a missing template is silent"),
    (PAGE, 'if (!IsApplication(tree) || FindFunction(tree, "start") is not null)', "if (!IsApplication(tree))",
     "an application's own start is doubled"),
    (PAGE, "if (start >= 0 && end >= 0)\n            return html[..start] + block + html[(end + TemplatesEnd.Length)..];", "",
     "a page built twice holds its templates twice"),
    (PAGE, 'int script = html.IndexOf("application/froglet", StringComparison.OrdinalIgnoreCase);', "int script = -1;",
     "the templates come after the script that clones them"),
    (FORMS, "if (expected != actual)", "if (false)", "a variant may break the contract"),
    (FORMS, "target.Exports.ContainsKey(name + Suffix) ? name + Suffix : name;", "name;", "no variant is ever picked"),
    (FORMS, "if (!exports.TryGetValue(name, out FunctionDeclarationSyntax? original))", "if (false)",
     "a variant may export what its file does not"),
    (COMPILER, "IsConstantInitializer(moduleVariable.Initializer) == constants)\n                    {\n                        CompileStatement(moduleVariable);",
     "IsConstantInitializer(moduleVariable.Initializer) == constants)\n                    {", "an imported module's variables are not set"),
    (COMPILER, "foreach (bool constants in new[] { true, false })", "foreach (bool constants in new[] { false, true })",
     "an imported module's constant variables are set after the calls (their types are lost on the web)"),
    (COMPILER, "bool isState = variable.Keyword?.Value is FletStateMarker.State or FletStateMarker.Derived &&",
     "bool isState = false &&", "a state keeps no Int type: {count} is not shown"),
    (PICK, "_typingMarkup > 0 ? symbol?.MarkupType : null", "null", "markup does not see a constant's Int"),
    (PICK, 'bare is "Style" or UiAlias + ".Style"', 'bare is "Style"', "std.ui's Style under its alias is refused"),
    (UI, "sg_owner = holder;", "sg_owner = listing;", "a kept item's effects end when the list is listed again"),
    (UI, "export fun fx_fillL(out: List<Node>, v: List<Node>) { for (node in v) { out.add(node); } }",
     "export fun fx_fillL(out: List<Node>, v: List<Node>) { }", "a list hole that follows a state shows nothing"),
    (SCAN, "if (token.Position < last)", "if (false)", "lowered tokens may go back: a span runs backwards"),
    (CEXPORTS, "if (FletPage.SynthesizeStart(tree) is { } start)", "if (FletPage.SynthesizeStart(tree) is { } start && false)",
     "an application's start is not exported: the page shows nothing"),
    (MOSS, 'return term.Negated ? "!(" + test + ")" : test;', "return test;", "when not x gives the classes when x"),
    (MOSS, "HasPageSection(request.Text) ? description.Css : description.FullCss", "description.FullCss",
     "a sheet with its own page rules gets LilyFrame's page base too"),
]


def run(arguments, cwd, timeout):
    started = time.time()
    try:
        result = subprocess.run(arguments, cwd=cwd, capture_output=True, text=True, timeout=timeout)
        return result.returncode, result.stdout + result.stderr, time.time() - started
    except subprocess.TimeoutExpired:
        return -1, "timeout", time.time() - started


def main():
    keep = "--keep" in sys.argv
    only = None
    if "--only" in sys.argv:
        only = {int(value) for value in sys.argv[sys.argv.index("--only") + 1].split(",")}
    source = os.getcwd()
    if not os.path.exists(os.path.join(source, "Froglet.sln")):
        print("run from the repository root (Froglet.sln)")
        return 2
    root = os.environ.get("FROG_BUILD_ROOT", os.path.expanduser("~/build"))
    copy = os.path.join(root, "fletx-mutants")
    if os.path.exists(copy):
        shutil.rmtree(copy)
    shutil.copytree(source, copy, ignore=shutil.ignore_patterns("bin", "obj", ".git", "node_modules", "TestResults"))

    build = ["nice", "-n", "10", "dotnet", "build", TESTS, "-c", "Debug", "-m:2", "-nologo", "-v", "q"]
    test = ["nice", "-n", "10", "dotnet", "test", TESTS, "--no-build", "--filter", FILTER]
    code, output, _ = run(build, copy, 1800)
    if code != 0:
        print("the copy does not build:\n" + output[-3000:])
        return 1
    code, output, _ = run(test, copy, 900)
    if code != 0:
        print("the .fletx tests fail before any mutant:\n" + output[-3000:])
        return 1

    survived = 0
    for number, (path, text, replacement, what) in enumerate(MUTANTS, start=1):
        if only is not None and number not in only:
            continue
        file = os.path.join(copy, path)
        with open(file, encoding="utf-8") as handle:
            original = handle.read()
        if original.count(text) != 1:
            print(f"{number:2} MISSING  {path}: {what} (the text occurs {original.count(text)} times)")
            survived += 1
            continue
        with open(file, "w", encoding="utf-8") as handle:
            handle.write(original.replace(text, replacement, 1))
        try:
            code, output, seconds = run(build, copy, 1800)
            if code != 0:
                verdict = "unviable"
            else:
                code, output, more = run(test, copy, 900)
                seconds += more
                verdict = "killed" if code != 0 else "SURVIVED"
                if code == 0:
                    survived += 1
            print(f"{number:2} {verdict:8} {seconds:5.0f} s  {path.split('/')[-1]}: {what}", flush=True)
        finally:
            with open(file, "w", encoding="utf-8") as handle:
                handle.write(original)
    if not keep:
        shutil.rmtree(copy, ignore_errors=True)
    print(f"{len(MUTANTS) if only is None else len(only)} mutants, {survived} survived")
    return 1 if survived else 0


if __name__ == "__main__":
    sys.exit(main())
