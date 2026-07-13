using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class ClassTests
{
    [Fact]
    public void Parse_PreservesClassesFieldsMethodsAndMemberAssignments()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            class Counter {
                var value: Int = 0;
                fun add(amount: Int): Int {
                    this.value = this.value + amount;
                    return this.value;
                }
            }
            """);

        Assert.Empty(tree.Diagnostics);
        ClassDeclarationSyntax declaration = Assert.IsType<ClassDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal("Counter", declaration.Identifier.Text);
        Assert.IsType<VariableDeclarationSyntax>(declaration.Members[0]);
        FunctionDeclarationSyntax method = Assert.IsType<FunctionDeclarationSyntax>(declaration.Members[1]);
        ExpressionStatementSyntax statement = Assert.IsType<ExpressionStatementSyntax>(method.Body.Statements[0]);
        Assert.IsType<MemberAssignmentExpressionSyntax>(statement.Expression);
    }

    [Fact]
    public void CompileAndExecute_SupportsFieldsMethodsAndThis()
    {
        const string source = """
            class Counter {
                var value: Int = 0;

                fun add(amount: Int): Int {
                    this.value = this.value + amount;
                    return this.value;
                }
            }

            var counter: Counter = Counter();
            var first = counter.add(2);
            var second = counter.add(3);
            var result = counter.value;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "classes.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletClass classDefinition = Assert.Single(compilation.Module!.Classes);
        Assert.Equal("Counter", classDefinition.Name);
        Assert.Equal("value", Assert.Single(classDefinition.Fields).Name);
        Assert.Equal("add", Assert.Single(classDefinition.Methods).Name);

        FletVirtualMachine vm = new(compilation.Module, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("first", out FletValue first));
        Assert.True(vm.TryGetGlobal("second", out FletValue second));
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(2), first);
        Assert.Equal(FletValue.FromInteger(5), second);
        Assert.Equal(FletValue.FromInteger(5), result);
    }

    [Fact]
    public void Execute_UsesStableIdentityForObjectEqualityAndHashing()
    {
        const string source = """
            class Enemy {
                var health: Int = 100;
            }

            var first = Enemy();
            var alias = first;
            var second = Enemy();
            var same = first == alias;
            var different = first != second;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("first", out FletValue first));
        Assert.True(vm.TryGetGlobal("alias", out FletValue alias));
        Assert.True(vm.TryGetGlobal("second", out FletValue second));
        Assert.True(vm.TryGetGlobal("same", out FletValue same));
        Assert.True(vm.TryGetGlobal("different", out FletValue different));
        Assert.Equal(first, alias);
        Assert.Equal(first.GetHashCode(), alias.GetHashCode());
        Assert.NotEqual(first, second);
        Assert.Equal(FletValue.True, same);
        Assert.Equal(FletValue.True, different);
        Assert.StartsWith("<Enemy #", first.ToDisplayString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_RejectsConstantFieldMutationAndNonLiteralDefaults()
    {
        FletCompilationResult constantMutation = FletCompilation.Create("""
            class Config {
                const version: Int = 1;
                fun change(): Void { this.version = 2; }
            }
            """).Compile(CreateHost());
        FletCompilationResult nonLiteralDefault = FletCompilation.Create("""
            class Invalid {
                var value: Int = 1 + 2;
            }
            """).Compile(CreateHost());

        Assert.Contains(constantMutation.Diagnostics, diagnostic => diagnostic.Code == "FLET1404");
        Assert.Contains(nonLiteralDefault.Diagnostics, diagnostic => diagnostic.Code == "FLET1405");
    }

    [Fact]
    public void Compile_RejectsObjectCreationInsideRealTimeCallbacks()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            class Particle {
                var life: Float = 1.0;
            }

            on game.update(dt: Float) {
                var particle = Particle();
            }
            """).Compile(CreateHost());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET5004", diagnostic.Code);
        Assert.Contains("allocates", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_ValidatesRealTimeSafetyTransitivelyAcrossMethods()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            class Worker {
                fun outer(): Void { this.inner(); }
                fun inner(): Void { "unsafe".substring(0); }
            }

            var worker: Worker = Worker();
            on game.update(dt: Float) {
                worker.outer();
            }
            """).Compile(CreateHost());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET5004", diagnostic.Code);
        Assert.Contains("String.substring", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_EnforcesTypedFieldsAtDynamicBoundaries()
    {
        const string source = """
            fun dynamic(value) { return value; }

            class Score {
                var value: Int = 0;
                fun set(next): Void { this.value = dynamic(next); }
            }

            var score = Score();
            score.set("wrong");
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "field-type.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2403", execution.Error?.Code);
        Assert.Contains("expects 'Int'", execution.Error?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_RejectsAClassChangedBehindAnInferredType()
    {
        const string source = """
            class First {
                var value: Int = 1;
            }
            class Second {
                var other: Int = 2;
            }

            var item = First();
            item = Second();
            var result = item.value;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "dynamic-class.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2401", execution.Error?.Code);
        Assert.Equal("dynamic-class.flet", execution.Error?.FilePath);
    }

    private static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
