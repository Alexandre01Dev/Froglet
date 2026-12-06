using Froglet.Bytecode;
using Froglet.Compilation.C;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// What the C backend refused in the self-hosted compiler (Tools/FletSelfHost), one construct a test, each in a few
/// lines: the program must compile as C and give the virtual machine's answers.
/// </summary>
public sealed partial class CBackendTests
{
    /// <summary>
    /// A <c>List&lt;UInt8&gt;?</c> indexed after a null test (<c>if (bytes == null) return …; bytes[0]</c>), as the
    /// self-hosted compiler's readAllText does: FLETC1510 "indexing into 'List&lt;UInt8&gt;?'" before.
    /// </summary>
    [Fact]
    public void ANullableListIndexedAfterANullTestCompilesAsC()
    {
        const string source = """
            fun bytesOf(empty: Bool): List<UInt8>? {
                if (empty) {
                    return null;
                }
                List<UInt8> all = [];
                all.add(7);
                all.add(239);
                return all;
            }
            fun first(empty: Bool): Int {
                List<UInt8>? bytes = bytesOf(empty);
                if (bytes == null) {
                    return -1;
                }
                return bytes[0] + bytes[bytes.length - 1];
            }
            print(first(false), first(true));
            """;

        Assert.Equal("""
            246 -1
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// A class field holding a payload-less enum, set in init and matched, as the self-hosted compiler's
    /// Diagnostic.severity: FLETC1501 "no representation for 'FletDiagnosticSeverity'" before.
    /// </summary>
    [Fact]
    public void AnEnumFieldOfAClassCompilesAsC()
    {
        const string source = """
            enum Severity { Error, Warning, Hint }
            class Note {
                Severity severity;
                String text;
                init(severity: Severity, text: String) {
                    this.severity = severity;
                    this.text = text;
                }
            }
            fun rank(note: Note): Int {
                return match (note.severity) {
                    Severity.Error => 2,
                    Severity.Warning => 1,
                    Severity.Hint => 0,
                };
            }
            Note warning = Note(Severity.Warning, "w");
            Note error = Note(Severity.Error, "e");
            error.severity = Severity.Hint;
            print(rank(warning), rank(error), warning.severity == Severity.Warning);
            """;

        Assert.Equal("""
            1 0 true
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// A struct held in a class field, as the self-hosted compiler's Diagnostic.span: set in init, read, copied
    /// out, written through (<c>note.span.start = 10</c> changes the object's struct, a copy stays apart) and
    /// replaced. FLETC1511 "a struct held in a class field" before.
    /// </summary>
    [Fact]
    public void AStructHeldInAClassFieldCompilesAsC()
    {
        const string source = """
            struct Span {
                Int start;
                Int length;
                init(start: Int, length: Int) {
                    this.start = start;
                    this.length = length;
                }
            }
            class Note {
                Span span;
                init(span: Span) {
                    this.span = span;
                }
            }
            fun end(note: Note): Int {
                return note.span.start + note.span.length;
            }
            fun run() {
                Span s = Span(3, 4);
                Note note = Note(s);
                s.start = 100;
                Span copy = note.span;
                note.span.start = 10;
                copy.length = 50;
                print(end(note), copy.start, copy.length, s.start, note.span.length);
                note.span = Span(1, 1);
                print(end(note));
            }
            run();
            """;

        Assert.Equal("""
            14 3 50 100 4
            2
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// Methods of one name with different arities and C signatures across classes, as the self-hosted compiler's
    /// StringBuilder.append, SourceText.append, GenericTypeNames.append and RefPath.append: FLETC1511 "a call to
    /// 'append', which classes declare with different arities" and "over methods of different C signatures" before.
    /// </summary>
    [Fact]
    public void MethodsOfOneNameWithDifferentSignaturesCompileAsC()
    {
        const string source = """
            class Builder {
                List<String> parts = [];
                fun append(text: String): Builder {
                    this.parts.add(text);
                    return this;
                }
            }
            class Text {
                String value;
                init(value: String) {
                    this.value = value;
                }
                fun append(suffix: String): Text {
                    return Text(this.value + suffix);
                }
            }
            class Names {
                fun append(builder: List<String>) {
                    builder.add("names");
                }
            }
            class Pair {
                fun append(left: Int, right: Int): Int {
                    return left + right;
                }
            }
            fun run() {
                Builder builder = Builder();
                builder.append("a");
                builder.append("b").append("c");
                Text text = Text("x").append("y");
                List<String> into = [];
                Names().append(into);
                print(builder.parts.length, text.value, into[0], Pair().append(2, 3));
            }
            run();
            """;

        Assert.Equal("""
            3 xy names 5
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// A list of an enum held as a tagged struct in locals, in a nullable class field, joined with <c>??</c> and
    /// checked against <c>List&lt;Scalar&gt;</c>, iterated, matched and written, as the self-hosted compiler's
    /// FletExternType.recordFields: FLETC1501 "'List&lt;Scalar&gt;' (runtime type check)" and FLETC1510 "a runtime
    /// check against 'List&lt;Scalar&gt;'" before.
    /// </summary>
    [Fact]
    public void AListOfEnumsInANullableFieldCompilesAsC()
    {
        const string source = """
            enum Scalar { Bool, Int32, Float64 }
            class Extern {
                var fields: List<Scalar>? = null;
                fun count(): Int {
                    List<Scalar> none = [];
                    return (this.fields ?? none).length;
                }
            }
            fun width(scalar: Scalar): Int {
                return match (scalar) {
                    Scalar.Bool => 1,
                    Scalar.Int32 => 4,
                    Scalar.Float64 => 8,
                };
            }
            fun run() {
                Extern e = Extern();
                print(e.count());
                List<Scalar> copy = [];
                copy.add(Scalar.Int32);
                copy.add(Scalar.Float64);
                copy.add(Scalar.Bool);
                e.fields = copy;
                List<Scalar> got = e.fields ?? copy;
                var total = 0;
                for (scalar in got) {
                    total += width(scalar);
                }
                got[0] = Scalar.Float64;
                print(e.count(), got[1] == Scalar.Float64, total, width(got[0]));
            }
            run();
            """;

        Assert.Equal("""
            0
            3 true 13 8
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// A map whose values (and keys) are an enum held as a tagged struct in locals, in a class field, as the
    /// self-hosted compiler's SourceModuleGraphBuilder.visitStates: FLETC1501 "'Map&lt;String, VisitState&gt;'"
    /// before.
    /// </summary>
    [Fact]
    public void AMapOfEnumsCompilesAsC()
    {
        const string source = """
            enum VisitState { Visiting, Visited }
            class Graph {
                var visitStates: Map<String, VisitState> = {};
                fun visit(key: String) {
                    this.visitStates[key] = VisitState.Visiting;
                    this.visitStates[key + "!"] = VisitState.Visited;
                }
                fun cycle(key: String): Bool {
                    return this.visitStates.get(key) == VisitState.Visiting;
                }
            }
            fun run() {
                Graph graph = Graph();
                graph.visit("a");
                graph.visitStates["a"] = VisitState.Visited;
                graph.visit("b");
                Map<VisitState, Int> counts = {};
                counts[VisitState.Visited] = 0;
                for (key in ["a", "a!", "b", "b!"]) {
                    VisitState state = graph.visitStates[key];
                    Int seen = counts.get(state) ?? 0;
                    counts[state] = seen + 1;
                }
                print(graph.cycle("a"), graph.cycle("b"), graph.cycle("zz"), graph.visitStates.length,
                    counts[VisitState.Visited], counts.get(VisitState.Visiting) ?? -1);
            }
            run();
            """;

        Assert.Equal("""
            false true false 4 3 1
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// A struct of scalars held where a dynamic value goes — a list, a nullable field, an Any, a map key — as the
    /// self-hosted compiler holds its TextSpan: boxed into an object cell of its class, compared, hashed and
    /// displayed by its fields as the virtual machine does. FLETC1501 "no representation for 'List&lt;Span&gt;'"
    /// before.
    /// </summary>
    [Fact]
    public void AStructHeldAsADynamicValueCompilesAsC()
    {
        const string source = """
            struct Span {
                Int start;
                Int end;
                init(start: Int, end: Int) {
                    this.start = start;
                    this.end = end;
                }
            }
            class Token {
                Span? span;
                init(span: Span?) {
                    this.span = span;
                }
            }
            fun widest(spans: List<Span>): Int {
                Int best = 0;
                for (s in spans) {
                    if (s.end - s.start > best) {
                        best = s.end - s.start;
                    }
                }
                return best;
            }
            fun run() {
                List<Span> spans = [];
                spans.add(Span(1, 4));
                spans.add(Span(2, 9));
                Span first = spans[0];
                first.end = 40;
                print(widest(spans), first.end, spans[0].end, spans.length);
                Token t = Token(Span(3, 5));
                Span? held = t.span;
                if (held != null) {
                    print(held.start);
                }
                Any a = Span(1, 4);
                print(a == spans[0], a != spans[1], a);
                print(spans);
                Map<Span, Int> counts = {};
                counts[Span(1, 4)] = 7;
                print(counts.get(spans[0]) ?? 0, counts.get(spans[1]) ?? 0);
            }
            run();
            """;

        Assert.Equal("""
            7 40 4 2
            3
            true true Span(1, 4)
            [Span(1, 4), Span(2, 9)]
            7 0
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// A method call on `this` in a method whose closure captures `this`, while another class has a method of
    /// that name with another C signature, as the self-hosted compiler's Lexer.lexString: `this` read from its
    /// cell had no class, so every class's `current` was a candidate. FLETC1511 "a dynamic call to 'current'
    /// over methods of different C signatures" before.
    /// </summary>
    [Fact]
    public void ACapturedThisKeepsItsClassInC()
    {
        const string source = """
            class Lexer {
                Int position;
                init() {
                    this.position = 0;
                }
                fun current(): Int {
                    return this.position;
                }
                fun run(): Int {
                    var bump = fun() {
                        this.position += this.current() + 1;
                    };
                    bump();
                    bump();
                    return this.current();
                }
            }
            class Other {
                init() {
                }
                fun current(): String {
                    return "o";
                }
            }
            fun run() {
                Lexer lexer = Lexer();
                Other other = Other();
                print(lexer.run(), other.current());
            }
            run();
            """;

        Assert.Equal("""
            3 o
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// A field assigned `value ?? this.field`, as the self-hosted compiler's ImportDeclarationSyntax.init: the
    /// target is a field reference below the jumps of `??`, which the label after them takes up. FLETC1511
    /// "a field reference held across a jump" before.
    /// </summary>
    [Fact]
    public void AFieldAssignedACoalescedValueCompilesAsC()
    {
        const string source = """
            class Import {
                List<String> names;
                String alias;
                Int count;
                init(names: List<String>?, alias: String?, count: Int?) {
                    this.names = ["all"];
                    this.alias = "none";
                    this.count = 1;
                    this.names = names ?? this.names;
                    this.alias = alias ?? this.alias;
                    this.count = count ?? this.count + 10;
                }
            }
            fun run() {
                Import a = Import(null, null, null);
                Import b = Import(["x", "y"], "m", 5);
                print(a.names, a.alias, a.count, b.names, b.alias, b.count);
            }
            run();
            """;

        Assert.Equal("""
            [all] none 11 [x, y] m 5
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// A <c>List&lt;T&gt;?</c> iterated after a null test, as the self-hosted compiler's
    /// Parser.tryParseExtensionStatement; and null passed to a <c>List&lt;String&gt;?</c> parameter of a
    /// constructor, whose check table said the list could not be null. FLETC1510 "iterating over
    /// 'List&lt;Item&gt;?'" and, natively, FLET2005 "Parameter 'names' expects 'List&lt;String&gt;?'" before.
    /// </summary>
    [Fact]
    public void ANullableListIteratedAfterANullTestCompilesAsC()
    {
        const string source = """
            class Item {
                String name;
                init(name: String) {
                    this.name = name;
                }
            }
            class Holder {
                List<String> names;
                init(names: List<String>?) {
                    this.names = ["all"];
                    if (names != null) {
                        this.names = names;
                    }
                }
            }
            fun candidates(empty: Bool): List<Item>? {
                if (empty) {
                    return null;
                }
                return [Item("a"), Item("bc")];
            }
            fun total(empty: Bool): Int {
                List<Item>? items = candidates(empty);
                if (items == null) {
                    return -1;
                }
                Int sum = 0;
                for (item in items) {
                    sum += item.name.length;
                }
                return sum;
            }
            print(total(false), total(true), Holder(null).names, Holder(["x"]).names);
            """;

        Assert.Equal("""
            3 -1 [all] [x]
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// A dynamic value cast to <c>List&lt;Any?&gt;</c>, as the self-hosted compiler's TreeDump.writeValue does with
    /// a node's list field, whatever its element type: FLETC1501 "no representation for 'List&lt;Any?&gt;' (cast)"
    /// before.
    /// </summary>
    [Fact]
    public void ACastToAGradualListCompilesAsC()
    {
        const string source = """
            class Node {
                String name;
                init(name: String) {
                    this.name = name;
                }
            }
            fun size(value: Any?): Int {
                Any present = value ?? 0;
                if (typeOf(present) == "List") {
                    List<Any?> items = present as List<Any?>;
                    return items.length;
                }
                return -1;
            }
            List<Node> nodes = [Node("a"), Node("b")];
            List<String> names = ["x", "y", "z"];
            print(size(nodes), size(names), size(null), size("s"));
            """;

        Assert.Equal("""
            2 3 -1 -1
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// List.join, which the self-hosted compiler's StringBuilder builds its dumps with: one block for the whole
    /// result, a piece shared when it is alone, the separator only between pieces, a wide piece or separator
    /// widening the result, a List&lt;Any&gt; of Strings joined after a check of each.
    /// </summary>
    [Fact]
    public void AListOfStringsJoinsOnEveryTier()
    {
        const string source = """
            List<String> parts = [];
            for (i in 0..5) { parts.add("p${i}"); }
            List<String> empty = [];
            List<String> one = ["only"];
            List<Any> dynamic = ["a", "b"];
            print(parts.join(), parts.join(", "), "[" + empty.join("-") + "]", one.join("-"));
            print(["é", "x"].join("🐸"), ["a", "🐸"].join(), dynamic.join("+"));
            String joined = parts.join("/");
            print(joined.length);
            """;

        Assert.Equal("""
            p0p1p2p3p4 p0, p1, p2, p3, p4 [] only
            é🐸x a🐸 a+b
            14
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// toUtf8 and utf8Length of narrow Strings, which the self-hosted compiler writes its dumps through: one copy
    /// when ASCII, two bytes for each unit above 0x7F when Latin-1, the general encoder when wide.
    /// </summary>
    [Fact]
    public void NarrowAndWideStringsEncodeAsUtf8OnEveryTier()
    {
        const string source = """
            List<String> parts = [];
            for (i in 0..300) { parts.add("ab"); }
            String ascii = parts.join();
            List<String> texts = [ascii, "", "é", "aÿb${ascii}", "x🐸é"];
            for (text in texts) {
                List<UInt8> bytes = toUtf8(text);
                List<UInt8> head = if (bytes.length >= 3) bytes[0:3] else bytes;
                print(text.length, text.utf8Length, bytes.length, head, fromUtf8(bytes) == text);
            }
            """;

        Assert.Equal("""
            600 600 600 [97, 98, 97] true
            0 0 0 [] true
            1 2 2 [195, 169] true
            603 604 604 [97, 195, 191] true
            4 7 7 [120, 240, 159] true
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>A value that is not a String fails the join with FLET3002 on every tier.</summary>
    [Fact]
    public void JoiningAValueThatIsNotAStringFailsOnEveryTier()
    {
        const string source = """
            List<Any> mixed = ["a", 1];
            print(mixed.join(","));
            """;

        Assert.Equal("status FLET3002", RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }

    /// <summary>
    /// A record field of an enum type, as the self-hosted compiler's UnitLiteralTokenValue.dimension: checked
    /// against the enum's variant table (FROGLET_CHECK_ENUM). FLETC1509 "Record field
    /// 'Unit.dimension' has the contract 'Dimension', which the native runtime cannot check" before.
    /// </summary>
    [Fact]
    public void ARecordFieldOfAnEnumTypeCompilesAsC()
    {
        const string source = """
            enum Dimension { Length, Duration, Angle }
            record Unit {
                name: String,
                dimension: Dimension
            }
            fun describe(unit: Unit): String {
                if (unit.dimension == Dimension.Duration) {
                    return unit.name + " is a duration";
                }
                return unit.name;
            }
            Unit seconds = Unit(name: "s", dimension: Dimension.Duration);
            Unit metres = Unit(name: "m", dimension: Dimension.Length);
            print(describe(seconds), describe(metres), seconds == Unit(name: "s", dimension: Dimension.Duration));
            """;

        Assert.Equal("""
            s is a duration m true
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }
}
