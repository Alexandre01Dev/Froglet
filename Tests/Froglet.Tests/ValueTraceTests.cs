using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Debugging;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The trace of values a playground shows at the end of each line: the compiler's value points, read by
/// <see cref="FletValueTrace"/> as the program runs. Checked against the program's own output, which a trace must
/// leave untouched, as it must leave the instruction count.
/// </summary>
public sealed class ValueTraceTests
{
    private static (FletExecutionResult Result, string Output, IReadOnlyList<FletTracedValue> Values, FletValueTrace Trace, long Untraced)
        Run(string source, FletValueTraceLimits? limits = null, long budget = 10_000_000)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "main.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));

        StringWriter plainOutput = new();
        FletHost plainHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(plainOutput), exposeGlobally: true)
            .Build();
        using FletVirtualMachine plain = new(FletCompilation.Create(source, "main.flet").Compile(plainHost).Module!, plainHost);
        FletExecutionResult untraced = plain.Execute(new FletExecutionOptions { InstructionBudget = budget });

        using FletVirtualMachine machine = new(compilation.Module!, host);
        FletValueTrace trace = FletValueTrace.Start(machine, sourceIndex: 0, limits);
        FletExecutionResult result = machine.Execute(new FletExecutionOptions { InstructionBudget = budget });
        Assert.Equal(plainOutput.ToString(), output.ToString());
        Assert.Equal(untraced.IsSuccess, result.IsSuccess);
        return (result, output.ToString().ReplaceLineEndings("\n"), trace.Entries(), trace, untraced.ExecutedInstructionCount);
    }

    private static FletTracedValue At(IReadOnlyList<FletTracedValue> values, int line, string? name) =>
        Assert.Single(values, value => value.Line == line && value.Name == name);

    [Fact]
    public void Declarations_Assignments_AndLoops_ShowTheLastValueAndTheNumberOfPasses()
    {
        var (result, output, values, _, untraced) = Run("""
            var total = 0;
            for (i in 0..10) {
                total = total + i;
            }
            const name = "Lyon";
            print(total);
            """);
        Assert.True(result.IsSuccess);
        Assert.Equal("45\n", output);
        Assert.Equal(untraced, result.ExecutedInstructionCount);

        Assert.Equal("0", At(values, 1, "total").Last);
        FletTracedValue loop = At(values, 2, "i");
        Assert.Equal(10, loop.Count);
        Assert.Equal("9", loop.Last);
        Assert.Equal(Enumerable.Range(0, 10).Select(i => i.ToString()), loop.Values);
        FletTracedValue sum = At(values, 3, "total");
        Assert.Equal(10, sum.Count);
        Assert.Equal("45", sum.Last);
        Assert.Equal("\"Lyon\"", At(values, 5, "name").Last);
        // print returns nothing: the line shows what it printed.
        Assert.Equal("45", At(values, 6, null).Last);
    }

    [Fact]
    public void ALineThatAssignsNothing_ShowsWhatItsCallReturned_OrItsArgument()
    {
        var (_, output, values, _, _) = Run("""
            fun field(name: String, value: String): String {
                return "${name}=${value}";
            }
            print(field("city", "Lyon"));
            field("a", "b");
            """);
        Assert.Equal("city=Lyon\n", output);
        Assert.Equal("\"city=Lyon\"", At(values, 4, null).Last);
        Assert.Equal("\"a=b\"", At(values, 5, null).Last);
        Assert.DoesNotContain(values, value => value.Line == 2);
    }

    [Fact]
    public void FunctionsAreTracedInside_LocalsAndParametersByName()
    {
        var (_, _, values, _, _) = Run("""
            fun square(n: Int): Int {
                const result = n * n;
                return result;
            }
            var last = 0;
            for (k in 1..4) {
                last = square(k);
            }
            """);
        FletTracedValue inside = At(values, 2, "result");
        Assert.Equal(3, inside.Count);
        Assert.Equal(["1", "4", "9"], inside.Values);
        Assert.Equal("9", At(values, 7, "last").Last);
    }

    [Fact]
    public void LongValues_AreCut_StringsQuoted_ListsAndRecordsSummarised()
    {
        var (_, _, values, _, _) = Run("""
            record Point { x: Int, y: Int }
            const long = "abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyz";
            const numbers = [1, 2, 3];
            const point = Point(x: 1, y: 2);
            const quote = "say \"hi\"";
            """);
        string cut = At(values, 2, "long").Last;
        Assert.Equal(60, cut.Length);
        Assert.StartsWith("\"abcdef", cut);
        Assert.EndsWith("…", cut);
        Assert.Equal("[1, 2, 3]", At(values, 3, "numbers").Last);
        Assert.Contains("x: 1", At(values, 4, "point").Last);
        Assert.Equal("\"say \\\"hi\\\"\"", At(values, 5, "quote").Last);
    }

    [Fact]
    public void TheTraceIsBounded_InEntries_ValuesAndCharacters()
    {
        var (_, _, values, trace, _) = Run("""
            var x = 0;
            for (i in 0..100000) {
                x = i;
            }
            """, new FletValueTraceLimits(MaxEntries: 2, MaxValuesPerEntry: 5, MaxChars: 1024, ValueChars: 60));
        Assert.Equal(2, values.Count);
        Assert.True(trace.Truncated);
        FletTracedValue loop = At(values, 2, "i");
        Assert.Equal(100000, loop.Count);
        Assert.Equal(5, loop.Values.Count);
        Assert.True(loop.MoreValues);
        Assert.Equal("99999", loop.Last);

        var (_, _, many, manyTrace, _) = Run("""
            var s = "";
            for (i in 0..1000) {
                s = "0123456789012345678901234567890123456789";
            }
            """, new FletValueTraceLimits(MaxEntries: 10, MaxValuesPerEntry: 1000, MaxChars: 500, ValueChars: 60));
        Assert.False(manyTrace.Truncated);
        FletTracedValue capped = At(many, 3, "s");
        Assert.Equal(1000, capped.Count);
        Assert.InRange(capped.Values.Sum(value => value.Length), 1, 500 + 61);
        Assert.True(capped.MoreValues);
    }

    [Fact]
    public void AListChangedAfterItsLastKeptValue_ShowsItsStateAtTheLastPass()
    {
        var (_, _, values, _, _) = Run("""
            fun grow(list: List<Int>, i: Int): List<Int> {
                list.add(i);
                return list;
            }
            var items = [0];
            for (i in 0..4) {
                items = grow(items, i);
            }
            """, new FletValueTraceLimits(MaxValuesPerEntry: 1));
        FletTracedValue grown = At(values, 7, "items");
        Assert.Equal(["[0, 0]"], grown.Values);
        Assert.Equal("(5) [0, 0, 1, 2, 3]", grown.Last);
    }

    [Fact]
    public void ARuntimeError_KeepsWhatRanBefore_AndTheBudgetStillStopsALoop()
    {
        var (result, _, values, _, _) = Run("""
            const a = 1;
            const b = [1, 2][5];
            """);
        Assert.False(result.IsSuccess);
        Assert.Equal("1", At(values, 1, "a").Last);
        Assert.DoesNotContain(values, value => value.Line == 2);

        var (looped, _, loopValues, _, _) = Run("""
            var n = 0;
            while (true) {
                n = n + 1;
            }
            """, budget: 50_000);
        Assert.Equal("FLET5001", looped.Error!.Code);
        Assert.True(At(loopValues, 3, "n").Count > 1000);
    }

    [Fact]
    public void ValuePoints_LieInTheModule_AndNameOnlySourceVariables()
    {
        FletHost host = new FletHostBuilder().AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        BytecodeModule module = FletCompilation.Create("""
            var total = 0;
            for (i in 0..3) { total = total + i; }
            print(total);
            """, "main.flet").Compile(host).Module!;
        Assert.All(module.DebugInfo.ValuePoints, point => Assert.InRange(point.Instruction, 0, module.Instructions.Count - 1));
        Assert.All(module.DebugInfo.ValuePoints.Where(point => point.Name is not null),
            point => Assert.DoesNotContain("$", point.Name!));
        Assert.Equal(["i", "total"], module.DebugInfo.ValuePoints
            .Where(point => point.Kind == FletValuePointKind.Assignment)
            .Select(point => point.Name!)
            .Distinct()
            .Order());
        FletValuePoint argument = Assert.Single(module.DebugInfo.ValuePoints, point => point.Kind == FletValuePointKind.Argument);
        Assert.Equal(3, argument.Line);
        Assert.Equal(OpCode.Pop, module.Instructions[argument.ResultInstruction].OpCode);
    }

    /// <summary>
    /// The trace leaves only the instructions it watches to the reference loop: the fast path stays on, and it reports
    /// exactly what the reference loop alone reports.
    /// </summary>
    [Fact]
    public void TheFastPathStaysOn_AndReportsWhatTheReferenceLoopReports()
    {
        const string Source = """
            fun square(n: Int): Int {
                const result = n * n;
                return result;
            }
            var total = 0;
            var i = 0;
            while (i < 2000) {
                total = total + square(i % 7);
                i = i + 1;
            }
            for (k in 0..3) { print(square(k)); }
            """;
        (string Output, string Values, long Count) RunOnce(bool fast)
        {
            StringWriter output = new();
            FletHost host = new FletHostBuilder().AddStandardLoweringHandlers()
                .AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
            using FletVirtualMachine machine = new(FletCompilation.Create(Source, "main.flet").Compile(host).Module!, host);
            machine.IsFastPathEnabled = fast;
            FletValueTrace trace = FletValueTrace.Start(machine, 0);
            Assert.Equal(fast, machine.IsFastPathEnabled);
            FletExecutionResult result = machine.Execute(new FletExecutionOptions { InstructionBudget = 10_000_000 });
            Assert.True(result.IsSuccess);
            string values = string.Join("\n", trace.Entries().Select(value =>
                $"{value.Line} {value.Name} {value.Count} {value.Last} [{string.Join(",", value.Values)}] {value.MoreValues}"));
            return (output.ToString(), values, result.ExecutedInstructionCount);
        }
        var fast = RunOnce(fast: true);
        var reference = RunOnce(fast: false);
        Assert.Equal(reference, fast);
        Assert.Contains("8 total 2000", fast.Values);
        Assert.Contains("11  3 4 [0,1,4] False", fast.Values);
    }

    [Fact]
    public void ATraceForAnotherModule_OrASecondTrace_IsRefused()
    {
        FletHost host = new FletHostBuilder().AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        BytecodeModule first = FletCompilation.Create("const a = 1;", "a.flet").Compile(host).Module!;
        BytecodeModule second = FletCompilation.Create("const b = 2;", "b.flet").Compile(host).Module!;
        using FletVirtualMachine machine = new(first, host);
        Assert.Throws<ArgumentException>(() => machine.AttachValueTrace(new FletValueTrace(second, 0)));
        FletValueTrace.Start(machine, 0);
        Assert.Throws<InvalidOperationException>(() => FletValueTrace.Start(machine, 0));
    }
}
