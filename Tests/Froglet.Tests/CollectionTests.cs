using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class CollectionTests
{
    [Fact]
    public void Parse_PreservesListMapAndIndexExpressions()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            List values = [1, 2, 3];
            Map scores = {frog: 4, "toad": 7};
            values[1] = scores["frog"];
            """);

        Assert.Empty(tree.Diagnostics);
        VariableDeclarationSyntax list = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[0]);
        VariableDeclarationSyntax map = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[1]);
        Assert.IsType<ListExpressionSyntax>(list.Initializer);
        MapExpressionSyntax mapExpression = Assert.IsType<MapExpressionSyntax>(map.Initializer);
        Assert.Equal("frog", Assert.IsType<LiteralExpressionSyntax>(mapExpression.Entries[0].Key).Value);
        ExpressionStatementSyntax assignment = Assert.IsType<ExpressionStatementSyntax>(tree.Root.Statements[2]);
        Assert.IsType<IndexAssignmentExpressionSyntax>(assignment.Expression);
    }

    [Fact]
    public void Parse_PreservesForInStatements()
    {
        SyntaxTree tree = SyntaxTree.Parse("for (value in values) { print(value); }");

        Assert.Empty(tree.Diagnostics);
        ForStatementSyntax statement = Assert.IsType<ForStatementSyntax>(tree.Root.Statements[0]);
        Assert.Equal("value", statement.Identifier.Text);
        Assert.Equal("values", Assert.IsType<NameExpressionSyntax>(statement.Collection).IdentifierToken.Text);
        Assert.Single(statement.Body.Statements);
    }

    [Fact]
    public void Execute_SupportsListAndOrderedMapOperations()
    {
        const string source = """
            List values = [1, 2, 3];
            values[1] = 7;
            values.add(9);
            var removed = values.removeAt(0);
            var found = values.contains(7);
            var listLength: Int = values.length;

            Map scores = {frog: 4, "toad": 7};
            scores["frog"] = 8;
            scores.set("newt", 3);
            var frog = scores["frog"];
            var fallback = scores.get("missing", 99);
            var hasToad = scores.containsKey("toad");
            var mapLength: Int = scores.length;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "collections.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "removed", FletValue.FromInteger(1));
        AssertGlobal(vm, "found", FletValue.True);
        AssertGlobal(vm, "listLength", FletValue.FromInteger(3));
        AssertGlobal(vm, "frog", FletValue.FromInteger(8));
        AssertGlobal(vm, "fallback", FletValue.FromInteger(99));
        AssertGlobal(vm, "hasToad", FletValue.True);
        AssertGlobal(vm, "mapLength", FletValue.FromInteger(3));
    }

    [Fact]
    public void Execute_UsesStableObjectIdentityForMapKeys()
    {
        const string source = """
            class Enemy {
                var health: Int = 100;
            }

            Enemy first = Enemy();
            Enemy alias = first;
            Enemy second = Enemy();
            Map targets = {};
            targets[first] = "boss";
            first.health = 50;
            var same = targets[alias];
            var other = targets.get(second, "none");
            List group = [];
            targets[group] = "party";
            group.add(first);
            var listKey = targets[group];
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "object-map.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "same", FletValue.FromString("boss"));
        AssertGlobal(vm, "other", FletValue.FromString("none"));
        AssertGlobal(vm, "listKey", FletValue.FromString("party"));
    }

    [Fact]
    public void Execute_IteratesListsAndMapKeysInOrder()
    {
        const string source = """
            fun sum(values) {
                var total = 0;
                for (value in values) {
                    total = total + value;
                }
                return total;
            }

            List names = ["frog", "toad"];
            for (name in names) {
                print("list", name);
            }
            Map scores = {frog: 4, toad: 7};
            for (key in scores) {
                print("map", key, scores[key]);
            }
            var total = sum([2, 3, 5]);
            """;
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "iteration.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal("list frog\nlist toad\nmap frog 4\nmap toad 7\n".ReplaceLineEndings(), output.ToString());
        AssertGlobal(vm, "total", FletValue.FromInteger(10));
    }

    [Theory]
    [InlineData("List values = [1, 2]; for (value in values) { values.clear(); }")]
    [InlineData("Map values = {frog: 1}; for (key in values) { values.set(key, 2); }")]
    public void Execute_RejectsCollectionMutationDuringIteration(string source)
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "mutation.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2504", execution.Error?.Code);
    }

    [Fact]
    public void Execute_ReportsDynamicNonIterableValues()
    {
        const string source = """
            fun visit(value) {
                for (item in value) { }
            }
            visit(42);
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "dynamic-iteration.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2503", execution.Error?.Code);
    }

    [Fact]
    public void Compile_RejectsStaticallyKnownNonIterableValues()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("for (item in 42) { }")
            .Compile(CreateHost());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1219", diagnostic.Code);
    }

    [Fact]
    public void Compile_AllowsPreallocatedCollectionIterationInRealTimeCallbacks()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            List values = [1, 2, 3];
            on game.update(dt) {
                for (value in values) {
                    var current = value;
                }
            }
            """).Compile(CreateHost());

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
    }

    [Theory]
    [InlineData("var values = [1]; var result = values[2];", "FLET2501")]
    [InlineData("var values = {}; var result = values[\"missing\"];", "FLET2502")]
    [InlineData("var value = 42; var result = value[0];", "FLET2503")]
    public void Execute_ReportsCollectionAccessErrors(string source, string expectedCode)
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "collection-error.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal(expectedCode, execution.Error?.Code);
    }

    [Fact]
    public void Compile_RejectsAllocatingCollectionOperationsInRealTimeCallbacks()
    {
        FletCompilationResult literals = FletCompilation.Create("""
            on game.update(dt) {
                var values = [1, 2];
                var scores = {frog: 1};
            }
            """).Compile(CreateHost());
        FletCompilationResult mutations = FletCompilation.Create("""
            var values = [1];
            var scores = {};
            on game.update(dt) {
                values.add(2);
                scores["frog"] = 1;
            }
            """).Compile(CreateHost());

        Assert.Equal(2, literals.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET5004"));
        Assert.Equal(2, mutations.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET5004"));
    }

    [Fact]
    public void Compile_UsesCollectionMemberInterfacesForArgumentDiagnostics()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            List values = [1];
            values.removeAt("wrong");
            """).Compile(CreateHost());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1216", diagnostic.Code);
        Assert.Contains("member parameter 'index'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Host_ExposesDocumentedCollectionMembers()
    {
        FletHost host = CreateHost();

        Assert.True(host.TryResolveMember(FletTypeFacts.Map, "get", out NativeMemberDescriptor? member));
        Assert.NotNull(member);
        Assert.Equal("Returns the value for key, an optional fallback, or null.", member.Summary);
        Assert.Equal("get(key: Any, fallback?: Any): Any", member.Signature);
        Assert.Equal(FletTypeFacts.Any, member.ReturnTypeName);
    }

    private static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    private static void AssertGlobal(FletVirtualMachine vm, string name, FletValue expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue actual));
        Assert.Equal(expected, actual);
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
