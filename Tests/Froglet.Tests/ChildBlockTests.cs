using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class ChildBlockTests
{
    [Fact]
    public void BasicBlockPassesNamedChildren() => Assert.Equal("[1, 2]\n", Run("""
        fun column(children: List): List { return children; }
        print(column() { 1; 2; });
        """));

    [Fact]
    public void LocalsAreScopedAndInitializersAreNotChildren() => Assert.Equal("[7, 8]\n", Run("""
        fun column(children: List): List { return children; }
        print(column() { const n = 7; var m = n + 1; n; m; });
        """));

    [Fact]
    public void ConditionalAndNullAreIgnoredWhenEmpty() => Assert.Equal("[2]\n", Run("""
        fun column(children: List): List { return children; }
        print(column() { if (false) { 1; }; null; if (true) { 2; } });
        """));

    [Fact]
    public void ForLoopsAndNestedListsAreRecursivelyFlattened() => Assert.Equal("[0, 10, 1, 11, 2, 12, 4, 5]\n", Run("""
        fun column(children: List): List { return children; }
        print(column() { for (i in 0..3) { [i, [i + 10, null]]; }; [4, [5]]; });
        """));

    [Fact]
    public void StringsAndMapsRemainScalar() => Assert.Equal("[hello, {x: 1}]\n", Run("""
        fun column(children: List): List { return children; }
        print(column() { "hello"; ({x: 1}); });
        """));

    [Fact]
    public void NestedBuildersHaveSeparateAccumulators() => Assert.Equal("[1, 2, 3]\n", Run("""
        fun column(children: List): List { return children; }
        print(column() { 1; column() { 2; }; 3; });
        """));

    [Fact]
    public void OriginalArgumentsAndChildrenEvaluateOnceInSourceOrder() => Assert.Equal("[1, 2, 3, 4]\n", Run("""
        var trace = [];
        fun mark(n: Int): Int { trace.add(n); return n; }
        fun column(a: Int, children: List, b: Int): List { return children; }
        column(b: mark(1), a: mark(2)) { mark(3); mark(4); };
        print(trace);
        """));

    [Fact]
    public void ReorderedRefArgumentRemainsAnAlias()
    {
        Assert.Equal("9\n", Run("""
            fun build(ref value: Int, children: List, b: Int): Void { value = b; }
            var x = 1;
            build(b: 9, value: ref x) { 2; };
            print(x);
            """));
    }

    [Fact]
    public void ConstructorsAndMethodsAcceptBlocksAndKeepArgumentOrder()
    {
        Assert.Equal("[1, 2, 3, 4, 5, 6]\n", Run("""
            var trace = [];
            fun mark(n: Int): Int { trace.add(n); return n; }
            class Box {
                init(a: Int, children: List, b: Int) { }
                fun build(a: Int, children: List, b: Int): List { return children; }
            }
            var box = Box(b: mark(1), a: mark(2)) { mark(3); };
            box.build(b: mark(4), a: mark(5)) { mark(6); };
            print(trace);
            """));
    }

    [Fact]
    public void SharedListsAreSplicedEachTimeAndCyclesFailGracefully()
    {
        Assert.Equal("[1, 1]\n", Run("""
            fun column(children: List): List { return children; }
            var shared = [1];
            print(column() { [shared, shared]; });
            """));
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun column(children: List): List { return children; }
            var cycle = [];
            cycle.add(cycle);
            column() { cycle; };
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletExecutionResult result = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.False(result.IsSuccess);
        Assert.Equal("FLET2027", result.Error?.Code);
    }

    [Fact]
    public void TypedListChildrenAcceptCompatibleValues()
    {
        Assert.Equal("[1, 2]\n", Run("""
            fun column(children: List<Int>): List<Int> { return children; }
            print(column() { 1; [2]; });
            """));
    }

    [Fact]
    public void StructChildrenAreCopiedAtCollectionBoundary()
    {
        Assert.Equal("1 1\n", Run("""
            struct Point { var x: Int = 0; }
            fun column(children: List): List { return children; }
            var p = Point();
            p.x = 1;
            var source = [p];
            var children = column() { p; source; };
            p.x = 2;
            source[0].x = 3;
            var first: Point = children[0];
            var second: Point = children[1];
            print(first.x, second.x);
            """));
    }

    [Fact]
    public void MissingChildrenParameterIsAnError() => Assert.Contains(Compile("""
        fun f(x: Int): Int { return x; }
        f(1) { 2; };
        """).Diagnostics, d => d.Code == "FLET1290" && d.Message.Contains("children"));

    [Fact]
    public void DuplicateChildrenIsAnError() => Assert.Contains(Compile("""
        fun f(children: List): List { return children; }
        f(children: []) { 2; };
        """).Diagnostics, d => d.Code == "FLET1291");

    [Fact]
    public void NativeAndDynamicCallsAreDiagnosed()
    {
        Assert.Contains(Compile("print() { 1; };").Diagnostics, d => d.Code == "FLET1294");
        Assert.Contains(Compile("var x = []; x.add() { 1; };").Diagnostics, d => d.Code == "FLET1297");
        Assert.Contains(Compile("(1)() { 1; };").Diagnostics, d => d.Code == "FLET1203");
    }

    [Fact]
    public void IfWhileForOnAndFunctionBodiesAreNotChildBlocks()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            fun pred(): Bool { return true; }
            if (pred()) { 1; }
            while (pred()) { 2; }
            for (i in values()) { 3; }
            on game.start() { 4; }
            """);
        Assert.Empty(tree.Diagnostics);
        Assert.Empty(tree.Root.DescendantsAndSelf().OfType<ChildBlockSyntax>());
    }

    [Fact]
    public void NextLineBraceIsASeparateStatement()
    {
        SyntaxTree tree = SyntaxTree.Parse("f()\n{ 1; }");
        Assert.Empty(tree.Diagnostics);
        Assert.Equal(2, tree.Root.Statements.Count);
        Assert.Empty(tree.Root.DescendantsAndSelf().OfType<ChildBlockSyntax>());
    }

    [Theory]
    [InlineData("return 1;")]
    [InlineData("while (false) { 1; }")]
    [InlineData("var x: Int;")]
    [InlineData("if (true) { break; }")]
    [InlineData("for (x in []) { continue; }")]
    public void InvalidStatementsAreDiagnosed(string item)
    {
        SyntaxTree tree = SyntaxTree.Parse($"f() {{ {item} }};");
        Assert.Contains(tree.Diagnostics, d => d.Code == "FLET1110");
    }

    [Fact]
    public void CommentsAndPhysicalLineBoundariesControlAttachment()
    {
        SyntaxTree same = SyntaxTree.Parse("f() /* comment */ { 1; }");
        Assert.Empty(same.Diagnostics);
        Assert.Single(same.Root.DescendantsAndSelf().OfType<ChildBlockSyntax>());
        SyntaxTree different = SyntaxTree.Parse("f() /* comment\ncontinued */ { 1; }");
        Assert.Empty(different.Root.DescendantsAndSelf().OfType<ChildBlockSyntax>());
        SyntaxTree lineComment = SyntaxTree.Parse("f() // comment\n{ 1; }");
        Assert.Empty(lineComment.Root.DescendantsAndSelf().OfType<ChildBlockSyntax>());
    }

    [Fact]
    public void IlBackendMatchesVmForBuilders()
    {
        const string source = """
            fun mark(n: Int): Int { print(n); return n; }
            fun column(a: Int, children: List, b: Int): List { return children; }
            print(column(b: mark(1), a: mark(2)) { for (i in 0..2) { [i, [i + 2, null]]; } });
            """;
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule module = il.Module!;
        module.Initialize();
        Assert.Equal(Run(source), output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ParenthesesAreMandatory()
    {
        SyntaxTree tree = SyntaxTree.Parse("column { 1; }");
        Assert.Empty(tree.Root.DescendantsAndSelf().OfType<ChildBlockSyntax>());
        Assert.NotEmpty(tree.Diagnostics);
    }

    private static string Run(string source)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletExecutionResult result = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return output.ToString().ReplaceLineEndings("\n");
    }

    private static FletCompilationResult Compile(string source) =>
        FletCompilation.Create(source).Compile(CreateHost(TextWriter.Null));

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();
}
