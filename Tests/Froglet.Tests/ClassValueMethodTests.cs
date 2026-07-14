using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class ClassValueMethodTests
{
    [Fact]
    public void Execute_UsesClassValueMethodsForEqualityMapsListsAndPrint()
    {
        const string source = """
            class PlayerKey {
                readonly id: Int = 0;

                init(id: Int) {
                    this.id = id;
                }

                fun toString(): String {
                    return "player-key";
                }

                fun equals(other: PlayerKey): Bool {
                    return this.id == other.id;
                }

                fun hashCode(): Int {
                    return this.id;
                }
            }

            PlayerKey first = PlayerKey(7);
            PlayerKey equivalent = PlayerKey(7);
            PlayerKey different = PlayerKey(8);
            Map values = {};
            values[first] = "frog";
            values[equivalent] = "toad";
            List<PlayerKey> keys = [first];
            var same = first == equivalent;
            var other = first != different;
            var value = values[equivalent];
            var count = values.length;
            var contains = keys.contains(equivalent);
            print(first);
            """;
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "same", FletValue.True);
        AssertGlobal(vm, "other", FletValue.True);
        AssertGlobal(vm, "value", FletValue.FromString("toad"));
        AssertGlobal(vm, "count", FletValue.FromInteger(1));
        AssertGlobal(vm, "contains", FletValue.True);
        Assert.Equal($"player-key{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Execute_KeepsIdentitySemanticsWithoutValueMethods()
    {
        const string source = """
            class Enemy {
                var health: Int = 100;
            }

            Enemy first = Enemy();
            Enemy second = Enemy();
            var same = first == second;
            Map values = {};
            values[first] = 1;
            values[second] = 2;
            var count = values.length;
            """;
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "same", FletValue.False);
        AssertGlobal(vm, "count", FletValue.FromInteger(2));
    }

    [Fact]
    public void Compile_ValidatesValueMethodSignaturesAndEqualityPair()
    {
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult invalidSignature = FletCompilation.Create("""
            class Broken {
                fun toString(): Int { return 1; }
            }
            """).Compile(host);
        FletCompilationResult missingHashCode = FletCompilation.Create("""
            class Broken {
                fun equals(other: Broken): Bool { return true; }
            }
            """).Compile(host);

        Assert.Contains(invalidSignature.Diagnostics, diagnostic => diagnostic.Code == "FLET1409");
        Assert.Contains(missingHashCode.Diagnostics, diagnostic => diagnostic.Code == "FLET1410");
    }

    [Fact]
    public void Execute_ValueMethodsShareTheCallingInstructionBudget()
    {
        const string source = """
            class LoopKey {
                fun equals(other: LoopKey): Bool {
                    while (true) {
                    }
                    return false;
                }

                fun hashCode(): Int {
                    return 1;
                }
            }

            LoopKey first = LoopKey();
            LoopKey second = LoopKey();
            var same = first == second;
            """;
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        FletExecutionResult execution = vm.Execute(new FletExecutionOptions { InstructionBudget = 200 });

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET5001", execution.Error?.Code);
        Assert.Equal(200, execution.ExecutedInstructionCount);
    }

    private static void AssertGlobal(FletVirtualMachine vm, string name, FletValue expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue actual));
        Assert.Equal(expected, actual);
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
