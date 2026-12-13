using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;
using static Froglet.Tests.WorkerTestKit;

namespace Froglet.Tests;

/// <summary>
/// The `pool` syntax std.parallel ships (FROGLET_SPEC.md §10.6.1, §15.1): `pool for` and `pool together`, as
/// statements that wait (blocking in a sync function, awaiting in an async one) and as expressions that give a
/// Future, with options; `pool(x)` with no `for` or `together` after it stays a call, and a name `pool` stays a name;
/// what the compiler says about the user's code points at it; `syntax.deny = [std.parallel]` leaves the functions.
/// </summary>
public sealed class PoolSyntaxTests
{
    private const string Helpers = """
        fun square(n: Int): Int { return n * n; }
        fun left(): Int { return 1; }
        fun right(): Int { return 2; }

        """;

    private static (FletCompilationResult Compilation, FletExecutionResult? Execution, string Output) Compile(
        string source, string? manifest = null)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"froglet-pool-syntax-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "project.pad"),
                manifest ?? "project game {\n    include std\n}\n");
            string path = Path.Combine(directory, "main.flet");
            File.WriteAllText(path, source);
            StringWriter output = new();
            FletHost host = new FletHostBuilder()
                .AddModule(new StandardFletModule(output), exposeGlobally: true)
                .Build();
            FletCompilationResult compilation = FletCompilation.Create(source, path).Compile(host);
            if (!compilation.IsSuccess)
                return (compilation, null, "");
            using FletVirtualMachine vm = new(compilation.Module!, host);
            FletExecutionResult execution = vm.Execute(new FletExecutionOptions { InstructionBudget = Budget });
            return (compilation, execution, output.ToString().ReplaceLineEndings("\n"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static Task<string> Runs(string source, string? manifest = null) => Bounded(() =>
    {
        (FletCompilationResult compilation, FletExecutionResult? execution, string output) = Compile(source, manifest);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletExecutionResult run = execution!.Value;
        Assert.True(run.IsSuccess, run.Error + "\n--- output ---\n" + output);
        return output;
    });

    [Fact(Timeout = TestTimeout)]
    public async Task StatementsWaitInASyncFunctionAndExpressionsGiveAFuture()
    {
        string output = await Runs(Helpers + """
            fun blocking(): Int {
                List<Int> xs = [1, 2, 3, 4];
                pool for (x in xs) { var y = square(x) }
                pool(2, chunk: 1) for (i in 0..4) { var z = i }
                pool together {
                    var a = left()
                    const b: Int = right()
                }
                return a + b;
            }
            async fun awaiting() {
                List<Int> xs = [1, 2, 3, 4];
                pool for (x in xs) { var y = square(x) }
                var squares = await pool(sequential: false) for (x in xs) { square(x) };
                var rows = await pool(order: Order.Input) for (i in 1..4) {
                    var tens = i * 10
                    tens + 1
                };
                var both = pool together { left(); right() };
                print(squares, rows, await both);
            }
            print(blocking());
            awaiting().detach();
            """);

        Assert.Equal("3\n[1, 4, 9, 16] [11, 21, 31] [1, 2]\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task TheFirstFailureOfATogetherBlockIsRaisedAtItsEnd()
    {
        string output = await Runs(Helpers + """
            fun main() {
                try {
                    pool together {
                        var a = left()
                        throw Error("Second", "the second task")
                    }
                } catch (e) {
                    print(e.code);
                }
            }
            main();
            """);

        Assert.Equal("Second\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task ANamePoolStaysAName()
    {
        string output = await Runs("""
            class Jobs {
                var count: Int = 0;
                fun submit(n: Int) { this.count = this.count + n; }
            }
            fun pool(n: Int): Int { return n * 2; }
            fun main() {
                print(pool(3));
                var doubled = pool(4) + 1;
                print(doubled);
                Jobs jobs = Jobs();
                jobs.submit(2);
                print(jobs.count);
            }
            fun other() {
                Jobs pool = Jobs();
                pool.submit(5);
                pool = Jobs();
                print(pool.count);
            }
            main();
            other();
            """);

        Assert.Equal("6\n9\n2\n0\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public Task PoolForAwaitIsRefusedWhereItIsWritten() => Bounded(() =>
    {
        string source = "fun main() {\n    pool for await (x in [1]) { x }\n}\nmain();\n";
        (FletCompilationResult compilation, _, _) = Compile(source);

        Froglet.Diagnostics.Diagnostic error = Assert.Single(compilation.Diagnostics, d => d.Code == "FLET1752");
        Assert.Contains("for await", error.Message, StringComparison.Ordinal);
        Assert.Equal(source.IndexOf("await", StringComparison.Ordinal), error.Span.Start);
    });

    [Fact(Timeout = TestTimeout)]
    public Task ABodyThatChangesAnOuterVariableIsRefusedInsideTheConstruct() => Bounded(() =>
    {
        string source = "fun main() {\n    var total = 0;\n    pool for (x in [1, 2]) {\n        total = total + x\n    }\n}\nmain();\n";
        (FletCompilationResult compilation, _, _) = Compile(source);

        Froglet.Diagnostics.Diagnostic error = Assert.Single(compilation.Diagnostics, d => d.Code == "FLET1982");
        int construct = source.IndexOf("pool", StringComparison.Ordinal);
        Assert.InRange(error.Span.Start, construct, source.LastIndexOf('}', source.IndexOf("main();", StringComparison.Ordinal)));
    });

    [Fact(Timeout = TestTimeout)]
    public async Task UnderDenyTheSyntaxIsOffAndTheFunctionsRemain()
    {
        const string denied = "project game {\n    include std\n    syntax.deny = [std.parallel]\n}\n";
        (FletCompilationResult refused, _, _) = await Bounded(() =>
            Compile("fun main() {\n    pool for (x in [1]) { x }\n}\nmain();\n", denied));
        Assert.Contains(refused.Diagnostics, d => d.Code == "FLET1759");

        string output = await Runs("""
            include std.parallel as parallel;
            fun pool(n: Int): Int { return n + 1; }
            fun main() {
                print(parallel.mapBlocking([1, 2, 3], fun(x: Int): Int { return x * 2; }));
                print(pool(1));
            }
            main();
            """, denied);
        Assert.Equal("[2, 4, 6]\n2\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task TheExampleRuns()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Examples", "workers", "pool_syntax.flet");
        Assert.True(File.Exists(path), $"The example was not copied to the test output: {path}");
        string output = await Runs(File.ReadAllText(path));

        Assert.Equal("""
            primes below 100000: 9592
            steps: [111, 118, 178, 261]
            squares: [1, 4, 9, 16, 25]
            together failed: Late

            """.ReplaceLineEndings("\n"), output);
    }
}
