# Copies of today's sources that note what the lexer decides about markup: awk -f notes.awk <file>, for Lexing/Lexer.flet,
# Parsing/Parser.flet, Syntax/SyntaxToken.flet and froglet_grammar/Kinds.flet (called by fletx_grammar.sh, on assembled copies only).
#   Lexer.notes  "kind start end" for each element, component, attribute, text, hole, state, effect and store
#   token.made   true for a token that is not in the file: the lexer or the parser wrote it
# A line below that the sources no longer have, or have twice, stops the test: the copy must follow them.
function after(line, text) { added[line] = text; seen[line] = 0 }
function before(line, text) { put[line] = text; seen[line] = 0 }
function instead(line, text) { other[line] = text; seen[line] = 0 }
function note(kind, start, end) { return "Lexer.note(" kind ", " start ", " end ");" }
FNR == 1 {
    name = FILENAME; sub(/.*\//, "", name)
    if (name == "SyntaxToken.flet") {
        after("var value: Any? = null;", "var made: Bool = false;")
    } else if (name == "Kinds.flet") {
        after("export class Listing {", "static var before: List<fun(SyntaxNode, Listing): Bool> = [];")
        after("export fun listSyntax(node: SyntaxNode, out: Listing) {", "for (before in Listing.before) { if (before(node, out)) { return; } }")
    } else if (name == "Parser.flet") {
        instead("return SyntaxToken(kind, if (p < 0) 0 else p, text);", "return Lexer.made(SyntaxToken(kind, if (p < 0) 0 else p, text));")
    } else if (name == "Lexer.flet") {
        after("static var markupTemplates: Map<String, String> = {};", "static var notes: List<String> = [];\n" \
            "static fun note(kind: String, start: Int, end: Int) { Lexer.notes.add(kind + \" \" + str(start) + \" \" + str(end)); }\n" \
            "static fun made(token: SyntaxToken): SyntaxToken { token.made = true; return token; }")
        instead("out.add(SyntaxToken(t.kind, at, t.text, t.value));", "out.add(Lexer.made(SyntaxToken(t.kind, at, t.text, t.value)));")
        instead("this.pending.add(SyntaxToken(t.kind, last, t.text, t.value));", "SyntaxToken moved = SyntaxToken(t.kind, last, t.text, t.value); moved.made = t.made; this.pending.add(moved);")
        # What stands around markup ends where the markup does.
        after("this.element(null, tokens);", "tokens[tokens.length - 1].position = this.position - 1;")
        after("this.component(name, start, call);", note("\"component\"", "start", "this.position"))
        after("this.htmlElement(template, name, start);", note("\"element\"", "start", "this.position"))
        after("this.operation(t, mark, start, \"fx_on\", \"\", tokens);", note("\"listener\"", "start", "this.position"))
        after("if (this.current() != 61) {", note("\"flag\"", "start", "start + name.length"))
        after("t.html += \" \" + attr + \"=\\\"\" + MarkupFacts.escape(value).replace(\"\\\"\", \"&quot;\") + \"\\\"\";", note("\"fixed\"", "start", "this.position"))
        after("this.operation(t, mark, start, \"fx_on\", name.substring(2).toLower(), expr);", note("\"event\"", "start", "this.position"))
        after("this.operation(t, mark, start, \"fx_style\", \"\", expr);", note("\"bound\"", "start", "this.position"))
        after("this.operation(t, mark, start, \"fx_value\", \"\", expr);", note("\"bound\"", "start", "this.position"))
        after("this.operation(t, mark, start, \"fx_a\", attr, expr);", note("\"bound\"", "start", "this.position"))
        after("if (text.length > 0) {", note("\"text\"", "at", "this.position"))
        after("Int form = this.hole(next, value);", note("if (form == 0) \"empty\" else \"hole\"", "next", "this.position"))
        after("Bool loop = first.kind == SyntaxKind.ForKeyword;", note("if (loop) \"for\" else \"if\"", "at", "at"))
        after("if (word == \"key\" && this.current() == 40) {", note("\"key\"", "at", "at"))
        before("if (this.current() != 61) { this.glue(out, at, \"true\"); continue; }", "if (this.current() != 61) { " note("\"flag\"", "at", "at + attr.length") " }")
        after("out.add(SyntaxToken(SyntaxKind.StringToken, begin, this.source.getText(TextSpan.fromBounds(begin, this.position)), value));", note("\"fixed\"", "at", "this.position"))
        after("for (token in tokens) { out.add(token); }", note("\"bound\"", "at", "this.position"))
        after("this.glue(out, start, \"const \" + name + \"__s = __ui.sg_new();\");", note("word", "start", "at + name.length"))
        before("if (ok) { this.glue(tokens, this.position - 1, \"})\"); }", "if (ok) { " note("\"effect\"", "start", "this.position") " }")
        after("ok = this.uiStore(start, tokens);", note("\"store\"", "start", "this.position"))
        after("String capital = name.substring(0, 1).toUpper() + name.substring(1);", note("\"field\"", "at", "at + name.length"))
    }
}
{
    line = $0; sub(/^ +/, "", line)
    if (line in seen) { seen[line] += 1 }
    if (line in put) { print put[line] }
    print (line in other) ? other[line] : $0
    if (line in added) { print added[line] }
}
END {
    for (line in seen) {
        if (seen[line] != 1) { print "notes.awk: " name " has this line " seen[line] " times, not once: " line > "/dev/stderr"; wrong = 1 }
    }
    exit wrong
}
