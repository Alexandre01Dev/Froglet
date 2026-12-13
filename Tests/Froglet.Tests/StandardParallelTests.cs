using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary.Parallel;
using Xunit;
using static Froglet.Tests.WorkerTestKit;

namespace Froglet.Tests;

/// <summary>
/// std.parallel (FROGLET_SPEC.md §10.6.1): map, forEach, range, sum and all on the shared pool and on a dedicated one,
/// results in input order, the error of the smallest failing index, collected outcomes, cancel and timeout, a call
/// nested in a pool worker run in sequence, and the pool's workers ending with the program.
/// </summary>
public sealed class StandardParallelTests
{
    private const string Prelude = """
        include std.parallel as parallel;
        fun square(n: Int): Int { return n * n; }
        fun countPrimes(n: Int): Int {
            if (n < 2) { return 0; }
            var d = 2;
            while (d * d <= n) {
                if (n % d == 0) { return 0; }
                d = d + 1;
            }
            return 1;
        }
        fun nested(n: Int): Int { return parallel.sumBlocking(100, fun(i: Int): Int { return i; }, sequential: false) + n; }

        """;

    [Fact]
    public void TheHostServesTheModule()
    {
        FletHost host = CreateHost(TextWriter.Null);

        Assert.IsType<StandardParallelModule>(host.GeneratedModuleProviders[StandardParallelModule.Name]);
        Assert.Contains("export async fun map<T, R>", StandardParallelModule.Text, StringComparison.Ordinal);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task EveryCallGivesItsResultsInTheOrderOfItsInput()
    {
        string output = await Run(Prelude + """
            async fun main() {
                print(await parallel.map([1, 2, 3, 4, 5], square, sequential: false, chunk: 1));
                print(await parallel.range(8, fun(i: Int): Int { return i * 10; }, from: 4, sequential: false));
                print(await parallel.sum(10000, countPrimes));
                print(await parallel.all([fun(): Int { return 1; }, fun(): Int { return 2; }, fun(): Int { return 3; }]));
                await parallel.forEach([1, 2, 3], square, sequential: false);
                print(parallel.mapBlocking([1, 2, 3, 4], nested, sequential: false));
                print(parallel.sumBlocking(10000, countPrimes, sequential: false));
                const pool = parallel.pool(2);
                print(parallel.rangeBlocking(6, square, on: pool, sequential: false));
                parallel.shutdown(pool);
                print(parallel.rangeBlocking(3, square, on: pool, sequential: false, limit: 1));
            }
            main().detach();
            """);

        Assert.Equal(
            "[1, 4, 9, 16, 25]\n[40, 50, 60, 70]\n1229\n[1, 2, 3]\n[4951, 4952, 4953, 4954]\n1229\n" +
            "[0, 1, 4, 9, 16, 25]\n[0, 1, 4]\n",
            output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task FailuresRaiseTheSmallestIndexOrAreCollected()
    {
        string output = await Run(Prelude + """
            fun main() {
                try {
                    var never = parallel.mapBlocking([1, 2, 0, 4], fun(n: Int): Int {
                        if (n == 0) { throw Error("Zero", "index 2"); }
                        if (n == 4) { throw Error("Four", "index 3"); }
                        return n;
                    }, sequential: false, chunk: 1);
                } catch (e) {
                    print(e.code);
                }
                print(parallel.mapResultsBlocking([6, 0, 3], fun(n: Int): Int { return 12 / n; }, sequential: false));
                try {
                    var mutable = parallel.mapBlocking([1, 2], fun(n: Int): List<Int> { return [n]; }, sequential: false);
                } catch (e) {
                    print(e.code);
                }
            }
            main();
            """);

        Assert.Equal("Zero\n[Ok(2), Err(Error(FLET2002): Division by zero.), Ok(4)]\nFLET2040\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task ACancelledOrTimedOutCallStopsBetweenElements()
    {
        string output = await Run(Prelude + """
            fun main() {
                const token = parallel.cancelToken();
                parallel.cancel(token);
                try {
                    var never = parallel.rangeBlocking(1000, countPrimes, cancel: token, sequential: false);
                } catch (e) {
                    print(e.code, parallel.isCancelled(token));
                }
                try {
                    var late = parallel.sumBlocking(5000000, countPrimes, timeout: 1ms, sequential: false);
                } catch (e) {
                    print(e.code);
                }
            }
            main();
            """);

        Assert.Equal("Cancelled true\nTimeout\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task TheExampleRuns()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Examples", "workers", "parallel_map.flet");
        Assert.True(File.Exists(path), $"The example was not copied to the test output: {path}");
        string output = await Bounded(() =>
        {
            StringWriter writer = new();
            FletHost host = CreateHost(writer);
            FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(path), path).Compile(host);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            using FletVirtualMachine vm = new(compilation.Module!, host);
            FletExecutionResult execution = vm.Execute(new FletExecutionOptions { InstructionBudget = long.MaxValue });
            Assert.True(execution.IsSuccess, execution.Error?.ToString());
            return writer.ToString().ReplaceLineEndings("\n");
        });

        Assert.Equal("""
            longest Collatz run below 2001 starts at 1161 with 181 steps
            primes below 100000: 9592
            range: [12, 15, 18, 21]
            all: [111, 118]
            failed: FLET2002
            results: [Ok(2), Err(Error(FLET2002): Division by zero.), Ok(4)]

            """.ReplaceLineEndings("\n"), output);
    }
}
