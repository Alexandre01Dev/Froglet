using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class TypeAnnotationTests
{
    [Fact]
    public void TypeFacts_KeepOptionalViewsCompatibleAndMutableGenericsInvariant()
    {
        Assert.True(FletTypeFacts.IsTypeAssignableTo("Int?", "Optional<Int>"));
        Assert.True(FletTypeFacts.IsTypeAssignableTo("Optional<Int>", "Int?"));
        Assert.True(FletTypeFacts.IsBuiltIn("Optional<Player>"));
        Assert.False(FletTypeFacts.IsTypeAssignableTo("List<Int>", "List<Any>"));
        Assert.False(FletTypeFacts.IsTypeAssignableTo("Map<String, Int>", "Map<Any, Any>"));
        Assert.True(FletTypeFacts.TryGetMapTypes(
            "Map<String, List<Int?>>",
            out string keyType,
            out string valueType));
        Assert.Equal("String", keyType);
        Assert.Equal("List<Int?>", valueType);
    }

    [Fact]
    public void Parse_PreservesTypeFirstVariableDeclarationForms()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            Sprite player = null;
            const Int maximum = 10;
            var Float speed = 2.5;
            var score: Int = 0;
            """);

        Assert.Empty(tree.Diagnostics);
        VariableDeclarationSyntax player = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[0]);
        VariableDeclarationSyntax maximum = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[1]);
        VariableDeclarationSyntax speed = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[2]);
        VariableDeclarationSyntax score = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[3]);
        Assert.Null(player.Keyword);
        Assert.True(player.IsTypeFirst);
        Assert.Equal("Sprite", player.Type?.Name);
        Assert.Equal("player", player.Identifier.Text);
        Assert.Equal(SyntaxKind.ConstKeyword, maximum.Keyword?.Kind);
        Assert.True(maximum.IsTypeFirst);
        Assert.Equal(SyntaxKind.VarKeyword, speed.Keyword?.Kind);
        Assert.True(speed.IsTypeFirst);
        Assert.False(score.IsTypeFirst);
        Assert.NotNull(score.ColonToken);
    }

    [Fact]
    public void Parse_PreservesNullableTypesAndDeclarationsWithoutInitializers()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            Int score;
            Int? missing;
            List<Int?>? values;
            """);

        Assert.Empty(tree.Diagnostics);
        VariableDeclarationSyntax score = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[0]);
        VariableDeclarationSyntax missing = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[1]);
        VariableDeclarationSyntax values = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[2]);
        Assert.Null(score.Initializer);
        Assert.Equal("Int", score.Type?.Name);
        Assert.True(missing.Type?.IsNullable);
        Assert.Equal("Int?", missing.Type?.Name);
        Assert.Equal("List<Int?>?", values.Type?.Name);
    }

    [Fact]
    public void CompileAndExecute_InitializesSafeDefaultsAndKeepsObjectCollectionsIndependent()
    {
        const string source = """
            class Inventory {
                var items: List<Int> = [];
            }

            class Profile {
                var name: String;

                init() {
                    this.name = "frog";
                }
            }

            Int score;
            Float speed;
            Bool enabled;
            Int? missing;
            List<Int> values;
            Inventory first;
            Inventory second;
            Profile profile;
            first.items.add(10);
            print(score, speed, enabled, missing == null, values.length, first.items.length, second.items.length, profile.name);
            """;
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "defaults.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"0 0 false true 0 1 0 frog{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Compile_RejectsUnsafeImplicitDefaultsAndImplicitNullForAny()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            String title;
            var unknown;
            const Int maximum;
            Any value = null;
            class Player {
                var name: String;
                init(name: String) { this.name = name; }
            }
            Player player;
            """).Compile(CreateHost());

        Assert.Equal(5, compilation.Diagnostics.Count(diagnostic => diagnostic.Code is "FLET1234" or "FLET1215"));
    }

    [Fact]
    public void CompileAndExecute_SupportsNullCoalescingAndNullCoalescingAssignment()
    {
        const string source = """
            Int? missing;
            Int fallback = missing ?? 7;
            missing ??= 11;
            missing ??= 99;
            Int assigned = missing ?? 0;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "coalescing.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("fallback", out FletValue fallback));
        Assert.True(vm.TryGetGlobal("assigned", out FletValue assigned));
        Assert.Equal(FletValue.FromInteger(7), fallback);
        Assert.Equal(FletValue.FromInteger(11), assigned);
    }

    [Fact]
    public void CompileAndExecute_SupportsExplicitOptionalPresenceOperations()
    {
        const string source = """
            Optional<Int> missing;
            Optional<Int> present = Optional<Int>(5);
            var inferred = Optional<Int>(9);
            Bool missingHasValue = missing.hasValue;
            Bool presentHasValue = present.hasValue;
            Int fallback = missing.orElse(7);
            Int value = present.value;
            Int? lightweight = present;
            Optional<Int> explicitAgain = lightweight;
            Int roundTrip = explicitAgain ?? 0;
            Int inferredValue = inferred.value;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "optional.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        AssertGlobal(vm, "missingHasValue", FletValue.False);
        AssertGlobal(vm, "presentHasValue", FletValue.True);
        AssertGlobal(vm, "fallback", FletValue.FromInteger(7));
        AssertGlobal(vm, "value", FletValue.FromInteger(5));
        AssertGlobal(vm, "roundTrip", FletValue.FromInteger(5));
        AssertGlobal(vm, "inferredValue", FletValue.FromInteger(9));
    }

    [Fact]
    public void Compile_RejectsRedundantOptionalFormsAndInvalidFallbacks()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            Optional<Int?> nested;
            Optional<Int>? redundant;
            Optional<Void> empty;
            Optional<Int> value;
            Int result = value.orElse("wrong");
            """).Compile(CreateHost());

        Assert.Equal(3, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1235"));
        Assert.Contains(compilation.Diagnostics, diagnostic =>
            diagnostic.Code == "FLET1215" && diagnostic.Message.Contains("Optional fallback", StringComparison.Ordinal));
    }

    [Fact]
    public void Compile_RejectsNullCoalescingForNonOptionalVariables()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            Int value = 1;
            value ??= 2;
            Int fallback = value ?? 3;
            """).Compile(CreateHost());

        Assert.Equal(2, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1236"));
    }

    [Fact]
    public void Compile_ReportsUnsupportedCoalescingTargetsWithoutLosingOtherErrors()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            List<Int> nums = [1];
            nums[0] ??= 2;
            class Box { var fixedValue: String = "a"; }
            Box box = Box();
            box.fixedValue ??= "value";
            Map<String, String> values = {};
            fun take(value: Int) {}
            take(values["key"]);
            """).Compile(CreateHost());

        Assert.Equal(2, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1236"));
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1216");
    }

    [Fact]
    public void Compile_RejectsNullableCollectionReadsWritesAndIteration()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            Map<String, String>? values = null;
            print(values["key"]);
            values["key"] = "value";
            for (key in values) { print(key); }
            """).Compile(CreateHost());

        Assert.Equal(2, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1245"));
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1219");
    }

    [Fact]
    public void CompileAndExecute_OptionalLoopsSkipNullAndEvaluateTheirSourceOnce()
    {
        const string source = """
            Int calls = 0;
            Int total = 0;
            fun source(): Map<String, Int>? {
                calls += 1;
                return {"one": 1, "two": 2};
            }
            Map<String, Int>? missing = null;
            for (key in missing?) { total += missing[key]; }
            for (key, value in source()?) { total += value; }
            Map<String, Int>? present = {"three": 3};
            for (key in present?) { total += present[key]; }
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("calls", out FletValue calls));
        Assert.True(vm.TryGetGlobal("total", out FletValue total));
        Assert.Equal(FletValue.FromInteger(1), calls);
        Assert.Equal(FletValue.FromInteger(6), total);
    }

    [Fact]
    public void Compile_AllowsCollectionAccessAfterNonNullCheck()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            Map<String, String>? values = null;
            if (values != null) {
                values["key"] = "value";
                for (key in values) { print(values[key]); }
            }
            """).Compile(CreateHost());

        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Code is "FLET1245" or "FLET1219");
    }

    [Fact]
    public void CompileAndExecute_SupportsTypeFirstVariablesAndConstants()
    {
        const string source = """
            Int score = 1;
            score = score + 2;
            var Float speed = 2;
            const String title = "Froglet";
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("score", out FletValue score));
        Assert.True(vm.TryGetGlobal("speed", out FletValue speed));
        Assert.True(vm.TryGetGlobal("title", out FletValue title));
        Assert.Equal(FletValue.FromInteger(3), score);
        Assert.Equal(FletValue.FromInteger(2), speed);
        Assert.Equal(FletValue.FromString("Froglet"), title);
    }

    [Fact]
    public void Compile_EnforcesTypeFirstContractsAndConstants()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            Int score = "wrong";
            const Int maximum = 10;
            maximum = 11;
            """).Compile(CreateHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1215");
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1206");
    }

    [Fact]
    public void Parse_PreservesTypeAnnotationTokensForLanguageTools()
    {
        SyntaxTree tree = SyntaxTree.Parse("fun move(sprite: Sprite, distance: Float): Void { return; }");

        Assert.Empty(tree.Diagnostics);
        FunctionDeclarationSyntax function = Assert.IsType<FunctionDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal("Sprite", function.Parameters[0].Type?.Name);
        Assert.Equal("Float", function.Parameters[1].Type?.Name);
        Assert.Equal("Void", function.ReturnType?.Name);
        Assert.Equal(SyntaxKind.ColonToken, function.Parameters[0].ColonToken?.Kind);
        Assert.Equal(SyntaxKind.ColonToken, function.ReturnTypeColonToken?.Kind);
    }

    [Fact]
    public void CompileAndExecute_SupportsAnnotatedParametersAndReturns()
    {
        const string source = """
            fun isEven(value: Int): Bool {
                if (value == 0) {
                    return true;
                }
                return isOdd(value - 1);
            }

            fun isOdd(value: Int): Bool {
                if (value == 0) {
                    return false;
                }
                return isEven(value - 1);
            }

            var result: Bool = isOdd(9);
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        BytecodeModule bytecode = Assert.IsType<BytecodeModule>(compilation.Module);
        FletVirtualMachine vm = new(bytecode, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.True, result);
        FletFunction function = bytecode.Functions[0];
        Assert.Equal("Int", Assert.Single(function.Parameters).TypeName);
        Assert.Equal("Bool", function.ReturnTypeName);
    }

    [Fact]
    public void Compile_ReportsKnownArgumentVariableAndReturnMismatches()
    {
        const string source = """
            fun decrement(value: Int): Int {
                return "wrong";
            }
            var score: Int = "high";
            decrement("one");
            """;
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(CreateHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1215");
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1216");
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1217");
    }

    [Fact]
    public void Compile_RejectsStaticallyKnownInvalidOperatorOperands()
    {
        const string source = """
            fun factorial(value: Int): Int {
                if (value <= 1) {
                    return 1;
                }
                return value * factorial(value - 1);
            }

            fun isOdd(value: Int): Bool {
                return value != 0;
            }

            print("must not run", factorial(6));
            isOdd(2 - true);
            "frog" + 1;
            -false;
            """;
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(CreateHost());

        Assert.False(compilation.IsSuccess);
        Assert.Null(compilation.Module);
        Assert.Equal(3, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1224"));
    }

    [Fact]
    public void Compile_AllowsValidNumericAndStringOperators()
    {
        const string source = """
            var integer = 4 - 1;
            var number = integer * 2.5;
            var comparison = number >= 1;
            var text = "Frog" + "let";
            """;
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(CreateHost());

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
    }

    [Fact]
    public void Compile_PreservesRuntimeOperatorChecksForAny()
    {
        const string source = """
            fun decrement(value) {
                return value - 1;
            }
            decrement(2);
            """;
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(CreateHost());

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
    }

    [Fact]
    public void Execute_ChecksAnnotatedParametersAtDynamicCallBoundaries()
    {
        const string source = """
            fun identity(value) {
                return value;
            }
            fun decrement(value: Int): Int {
                return value - 1;
            }
            decrement(identity("wrong"));
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "typed-call.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2005", execution.Error?.Code);
        Assert.Equal("Parameter 'value' expects 'Int', but received 'String'.", execution.Error?.Message);
    }

    [Fact]
    public void Execute_ChecksAnnotatedReturnsWhenStaticTypeIsUnknown()
    {
        const string source = """
            fun identity(value) {
                return value;
            }
            fun answer(): Int {
                return identity("wrong");
            }
            answer();
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "typed-return.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2006", execution.Error?.Code);
        Assert.Equal(
            "Function 'answer' expects return type 'Int', but returned 'String'.",
            execution.Error?.Message);
    }

    [Fact]
    public void Compile_AcceptsEveryPublishedBuiltInTypeName()
    {
        // BuiltInTypeNames is what editors offer as completion; each must be a name the checker accepts, in the
        // form it is offered: bare, nullable where the suffix is allowed, and with its type arguments.
        foreach (string name in FletTypeFacts.BuiltInTypeNames)
        {
            int arity = FletTypeFacts.GetTypeArgumentCount(name);
            string written = arity == 0 ? name : $"{name}<{string.Join(", ", Enumerable.Repeat("Int", arity))}>";
            string source = $"fun bare(value: {written}) {{ }}";
            if (arity == 0 && FletTypeFacts.AcceptsNullableSuffix(name))
                source += $"\nfun nullable(value: {name}?) {{ }}";

            FletCompilationResult compilation = FletCompilation.Create(source).Compile(CreateHost());

            Assert.DoesNotContain(compilation.Diagnostics, diagnostic =>
                diagnostic.Code is "FLET1214" or "FLET1225" or "FLET1235" or "FLET1258");
        }

        // Future became writable with A8 (a signature, a field or a Future.from executor names it), so it is now in
        // the published list and the loop above checks it in the form it is offered.
        Assert.Contains(FletTypeFacts.Future, FletTypeFacts.BuiltInTypeNames);
        FletCompilationResult future = FletCompilation
            .Create($"fun f(value: {FletTypeFacts.Future}<Int>): {FletTypeFacts.Future}<Int> {{ return value; }}")
            .Compile(CreateHost());
        Assert.True(future.IsSuccess, string.Join(Environment.NewLine, future.Diagnostics));

        // Left out because a source file cannot write them; if that changes, they belong in the list.
        foreach ((string name, string written) in new[]
                 {
                     (FletTypeFacts.Never, FletTypeFacts.Never),
                 })
        {
            Assert.DoesNotContain(name, FletTypeFacts.BuiltInTypeNames);
            FletCompilationResult compilation = FletCompilation
                .Create($"fun f(value: {written}) {{ }}")
                .Compile(CreateHost());
            Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1214");
        }
    }

    [Fact]
    public void Compile_ReportsUnknownTypes()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("fun identity(value: Missing): Missing { return value; }")
            .Compile(CreateHost());

        Assert.Equal(2, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1214"));
    }

    [Fact]
    public void Execute_SupportsNullAndVoidContracts()
    {
        const string source = """
            fun noValue(): Void {
                return null;
            }
            noValue();
            var missing: Null = null;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("missing", out FletValue missing));
        Assert.Equal(FletValue.Null, missing);
    }

    [Fact]
    public void Compile_UsesAnnotationsToRejectMembersFromAnotherType()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("var value: Int = 1; value.toUpper();")
            .Compile(CreateHost());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1218", diagnostic.Code);
        Assert.Equal("Type 'Int' has no method 'toUpper'.", diagnostic.Message);
    }

    [Fact]
    public void Execute_ChecksAnnotatedVariablesWhenStaticTypeIsUnknown()
    {
        const string source = """
            fun identity(value) {
                return value;
            }
            var score: Int = identity("wrong");
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2005", execution.Error?.Code);
        Assert.Equal("Expected a value of type 'Int', found 'String'.", execution.Error?.Message);
    }

    [Fact]
    public void InvokeEvent_ChecksAnnotatedEventParameters()
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation
            .Create("on game.update(dt: Float) { var elapsed: Float = dt; }")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        FletExecutionResult execution = vm.InvokeEvent(
            TestFletEventNames.GameUpdate,
            [FletValue.FromString("wrong")]);

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2005", execution.Error?.Code);
        Assert.Equal("Parameter 'dt' expects 'Float', but received 'String'.", execution.Error?.Message);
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

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
