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
    public void Compile_InfersHomogeneousAndPromotedListElementTypes()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            List integers = [10, 20, 30];
            List decimals = [10, 2.5];
            List mixed = [10, "twenty"];
            var integer = integers[0] - 1;
            var decimal = decimals[0] / 2;
            """).Compile(CreateHost());

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
    }

    [Fact]
    public void Compile_RetainsInferredTypesForLaterListMutations()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            List integers = [10, 20, 30];
            List decimals = [10, 2.5];
            List mixed = [10, "twenty"];
            integers.add(2.5);
            decimals.add("wrong");
            mixed.add(false);
            """).Compile(CreateHost());

        var diagnostics = compilation.Diagnostics
            .Where(diagnostic => diagnostic.Code == "FLET1226")
            .ToArray();
        Assert.Equal(2, diagnostics.Length);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("'Int'", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Message.Contains("'Float'", StringComparison.Ordinal));
    }

    [Fact]
    public void Parse_PreservesExplicitListElementTypes()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            List<Int> scores = [1, 2];
            var values: List<Any> = [1, 2];
            """);

        Assert.Empty(tree.Diagnostics);
        VariableDeclarationSyntax scores = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[0]);
        VariableDeclarationSyntax values = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[1]);
        Assert.Equal("List<Int>", scores.Type?.Name);
        Assert.Equal("List<Any>", values.Type?.Name);
        Assert.Equal("Int", Assert.Single(scores.Type!.TypeArguments).Name);
    }

    [Fact]
    public void Compile_EnforcesTypedListMutationButAllowsExplicitAny()
    {
        FletCompilationResult typed = FletCompilation.Create("""
            List<Int> scores = [10, 20];
            scores.add("wrong");
            scores[0] = false;
            """).Compile(CreateHost());
        FletCompilationResult dynamic = FletCompilation.Create("""
            List<Any> values = [10, 20];
            values.add("allowed");
            values[0] = false;
            """).Compile(CreateHost());

        Assert.Equal(2, typed.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1226"));
        Assert.True(dynamic.IsSuccess, FormatDiagnostics(dynamic));
    }

    /// <summary>
    /// A list of optional elements takes them through add (the native's <c>value: Any</c> refused an <c>Int?</c>
    /// before), and a list of plain elements still refuses one.
    /// </summary>
    [Fact]
    public void CompileAndExecute_AddsOptionalElementsToAListOfThem()
    {
        FletHost host = CreateHost();
        FletCompilationResult optional = FletCompilation.Create("""
            fun maybe(value: Int, present: Bool): Int? {
                if (present) { return value; }
                return null;
            }
            List<Int?> values = [];
            values.add(maybe(1, true));
            values.add(maybe(2, false));
            """).Compile(host);
        FletCompilationResult plain = FletCompilation.Create("""
            fun maybe(value: Int, present: Bool): Int? {
                if (present) { return value; }
                return null;
            }
            List<Int> values = [];
            values.add(maybe(1, true));
            """).Compile(host);

        Assert.True(optional.IsSuccess, FormatDiagnostics(optional));
        FletVirtualMachine vm = new(optional.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        AssertList(vm, "values", "[1, null]");
        Assert.Single(plain.Diagnostics, diagnostic => diagnostic.Code == "FLET1226");
    }

    [Fact]
    public void CompileAndExecute_InfersAndEnforcesTypedMaps()
    {
        const string source = """
            Map<String, Int> scores = {frog: 4, toad: 7};
            scores.set("newt", 9);
            Int frog = scores["frog"];
            Int? missing = scores.get("missing");
            Int fallback = scores.get("missing", 11);
            String firstKey = "";
            for (key in scores) {
                firstKey = key;
                break;
            }
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "typed-map.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        AssertGlobal(vm, "frog", FletValue.FromInteger(4));
        AssertGlobal(vm, "missing", FletValue.Null);
        AssertGlobal(vm, "fallback", FletValue.FromInteger(11));
        AssertGlobal(vm, "firstKey", FletValue.FromString("frog"));
    }

    [Fact]
    public void Compile_EnforcesInvariantMutableCollectionsAndTypedMapOperations()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            List<Int> integers = [1, 2];
            List<Any> values = integers;
            Map<String, Int> scores = {frog: 4};
            Map<Any, Any> dynamicScores = scores;
            scores[1] = 2;
            scores["toad"] = "wrong";
            scores.set(false, 3);
            scores.set("newt", "wrong");
            """).Compile(CreateHost());

        Assert.Equal(6, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1215"));
    }

    [Fact]
    public void CompileAndExecute_DefaultConstructsTypedMaps()
    {
        const string source = """
            Map<String, Int> scores;
            Map<String, Int> explicitScores = Map<String, Int>();
            scores["frog"] = 3;
            explicitScores.set("toad", 4);
            Int total = scores["frog"] + explicitScores["toad"];
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "map-defaults.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        AssertGlobal(vm, "total", FletValue.FromInteger(7));
    }

    [Fact]
    public void Compile_PropagatesListElementTypesThroughForAndRemoveAt()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            List<Int> scores = [10, 20, 30];
            var removed = scores.removeAt(-1) - 1;
            for (score in scores) {
                var previous = score - 1;
            }
            """).Compile(CreateHost());

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
    }

    [Fact]
    public void Execute_SupportsNegativeListIndexesForReadsWritesAndRemoval()
    {
        const string source = """
            List<Int> values = [10, 20, 30];
            var last = values[-1];
            values[-2] = 25;
            var removed = values.removeAt(-1);
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        AssertGlobal(vm, "last", FletValue.FromInteger(30));
        AssertGlobal(vm, "removed", FletValue.FromInteger(30));
        Assert.True(vm.TryGetGlobal("values", out FletValue values));
        Assert.Equal("[10, 25]", values.ToDisplayString());
    }

    [Fact]
    public void Execute_SupportsPythonStyleListSlices()
    {
        const string source = """
            List<Int> values = [10, 20, 30, 40, 50, 60];
            var withoutLast = values[:-1];
            var withoutTwo = values[:-2];
            var lastThree = values[-3:];
            var middle = values[-4:-1];
            var reversed = values[::-1];
            var everySecondReversed = values[::-2];
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        AssertList(vm, "withoutLast", "[10, 20, 30, 40, 50]");
        AssertList(vm, "withoutTwo", "[10, 20, 30, 40]");
        AssertList(vm, "lastThree", "[40, 50, 60]");
        AssertList(vm, "middle", "[30, 40, 50]");
        AssertList(vm, "reversed", "[60, 50, 40, 30, 20, 10]");
        AssertList(vm, "everySecondReversed", "[60, 40, 20]");
    }

    [Fact]
    public void Execute_RejectsZeroSliceStep()
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create("var values = [1, 2, 3][::0];").Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));

        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2506", execution.Error?.Code);
    }

    [Fact]
    public void Compile_RejectsListSlicesInRealTimeCallbacks()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            List<Int> values = [1, 2, 3];
            on game.update(dt) {
                var copy = values[::-1];
            }
            """).Compile(CreateHost());

        Assert.Contains(compilation.Diagnostics, diagnostic =>
            diagnostic.Code == "FLET5004" && diagnostic.Message.Contains("slicing", StringComparison.Ordinal));
    }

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
    [InlineData("var values = [1]; var result = values[-2];", "FLET2501")]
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
        .AddModule(new TestGameFletModule())
        .Build();

    private static void AssertGlobal(FletVirtualMachine vm, string name, FletValue expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue actual));
        Assert.Equal(expected, actual);
    }

    private static void AssertList(FletVirtualMachine vm, string name, string expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue actual));
        Assert.Equal(expected, actual.ToDisplayString());
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
