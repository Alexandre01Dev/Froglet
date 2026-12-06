using System.Reflection;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Trace;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// std.trace on the virtual machine and on typed IL: marks, measures and reports reach the sink the host installs,
/// a measure ends on every way out of its block (its end, an early return, a failure caught or not), and nothing
/// happens without a sink.
/// </summary>
public sealed class TraceModuleTests
{
    private sealed class RecordingSink(bool reportAnswer = true, bool throws = false) : IFletTraceSink
    {
        public List<string> Events { get; } = [];

        public void Mark(string name, string detail) => Add($"mark {name}|{detail}");

        public void BeginMeasure(string name) => Add($"begin {name}");

        public void EndMeasure() => Add("end");

        public bool Report(string reason)
        {
            Add($"report {reason}");
            return reportAnswer;
        }

        public void Plot(string name, double value) =>
            Add($"plot {name}|{value.ToString(System.Globalization.CultureInfo.InvariantCulture)}");

        public void Frame(string name) => Add($"frame {name}");

        private void Add(string text)
        {
            Events.Add(text);
            if (throws)
                throw new InvalidOperationException("the sink failed");
        }
    }

    private static FletHost CreateHost(TextWriter output, IFletTraceSink? sink) => new FletHostBuilder()
        .AddStandardLoweringHandlers()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddModule(new StandardTraceModule(sink))
        .Build();

    private static FletCompilationResult Compile(string source, FletHost host)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, "trace.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        return compilation;
    }

    private static (string Output, string? Error, List<string> Events) RunOnVm(string source, bool reportAnswer = true)
    {
        RecordingSink sink = new(reportAnswer);
        StringWriter output = new();
        FletHost host = CreateHost(output, sink);
        using FletVirtualMachine vm = new(Compile(source, host).Module!, host);
        FletExecutionResult result = vm.Execute();
        return (output.ToString().ReplaceLineEndings("\n"), result.Error?.Code, sink.Events);
    }

    private static (string Output, string? Error, List<string> Events) RunOnIl(string source)
    {
        RecordingSink sink = new();
        StringWriter output = new();
        FletHost host = CreateHost(output, sink);
        FletIlModuleCompilationResult il = new FletIlCompiler(Compile(source, host).Module!, host).CompileModule();
        Assert.True(il.IsSuccess, $"The typed IL tier fell back: {il.Reason}");
        using FletIlCompiledModule module = il.Module!;
        string? error = null;
        try
        {
            module.Initialize();
        }
        catch (Exception exception)
        {
            Exception root = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
            error = root.Message.Contains("FLET", StringComparison.Ordinal)
                ? root.Message[root.Message.IndexOf("FLET", StringComparison.Ordinal)..][..8]
                : root.ToString();
        }
        return (output.ToString().ReplaceLineEndings("\n"), error, sink.Events);
    }

    private static void AssertOnVmAndIl(string source, string output, string? error, params string[] events)
    {
        (string vmOutput, string? vmError, List<string> vmEvents) = RunOnVm(source);
        Assert.Equal(output.ReplaceLineEndings("\n"), vmOutput);
        Assert.Equal(error, vmError);
        Assert.Equal(events, vmEvents);

        (string ilOutput, string? ilError, List<string> ilEvents) = RunOnIl(source);
        Assert.Equal(vmOutput, ilOutput);
        Assert.Equal(vmError, ilError);
        Assert.Equal(events, ilEvents);
    }

    /// <summary>A sink written before plot and frame existed: it has neither, and nothing fails.</summary>
    private sealed class OldSink : IFletTraceSink
    {
        public int Calls { get; private set; }

        public void Mark(string name, string detail) => Calls++;

        public void BeginMeasure(string name) => Calls++;

        public void EndMeasure() => Calls++;

        public bool Report(string reason) => false;
    }

    [Fact]
    public void PlotsAndFramesReachTheSink_AnIntPlottedAsItsValue()
    {
        AssertOnVmAndIl("""
            include std.trace as trace;
            trace.plot("speed", 2.5);
            trace.plot("count", 3);
            trace.frame();
            trace.frame("physics");
            print("done");
            """,
            "done\n", null,
            "plot speed|2.5", "plot count|3", "frame ", "frame physics");
    }

    [Fact]
    public void PlotsAndFrames_DoNothingOnASinkThatHasNeitherAndWithoutASink()
    {
        const string source = """
            include std.trace as trace;
            trace.plot("speed", 2.5);
            trace.frame();
            trace.mark("after");
            print("done");
            """;
        OldSink old = new();
        foreach (IFletTraceSink? sink in (IFletTraceSink?[])[old, null])
        {
            StringWriter output = new();
            FletHost host = CreateHost(output, sink);
            using FletVirtualMachine vm = new(Compile(source, host).Module!, host);
            Assert.Null(vm.Execute().Error);
            Assert.Equal("done\n", output.ToString().ReplaceLineEndings("\n"));
        }
        Assert.Equal(1, old.Calls);
    }

    [Fact]
    public void MarksMeasuresAndReportsReachTheSinkInOrder()
    {
        AssertOnVmAndIl("""
            include std.trace as trace;
            trace.mark("start");
            trace.mark("loaded", "42 rows");
            var total = 0;
            trace.measure("sum", fun() {
                for (i in 0..4) { total += i; }
                trace.mark("inside");
                trace.measure("nested", fun() { total += 10; });
            });
            print(total);
            print(trace.report("asked by the test"));
            """,
            "16\ntrue\n", null,
            "mark start|", "mark loaded|42 rows", "begin sum", "mark inside|", "begin nested", "end", "end",
            "report asked by the test");
    }

    [Fact]
    public void AMeasureEndsOnAnEarlyReturn()
    {
        AssertOnVmAndIl("""
            include std.trace as trace;
            fun work(skip: Bool) {
                trace.measure("work", fun() {
                    if (skip) { return; }
                    trace.mark("worked");
                });
                trace.mark("after");
            }
            work(true);
            work(false);
            """,
            "", null,
            "begin work", "end", "mark after|", "begin work", "mark worked|", "end", "mark after|");
    }

    [Fact]
    public void AMeasureEndsWhenItsBlockThrowsAndTheErrorIsCaught()
    {
        AssertOnVmAndIl("""
            include std.trace as trace;
            try {
                trace.measure("outer", fun() {
                    trace.measure("inner", fun() { throw Error("Boom", "inner failed"); });
                    trace.mark("never");
                });
            }
            catch (error) {
                print(error.message);
            }
            trace.mark("after");
            """,
            "inner failed\n", null,
            "begin outer", "begin inner", "end", "end", "mark after|");
    }

    [Fact]
    public void AMeasureEndsWhenARuntimeErrorStopsTheProgram()
    {
        (string _, string? error, List<string> events) = RunOnVm("""
            include std.trace as trace;
            var items: List<Int> = [];
            trace.measure("index", fun() { print(items[3]); });
            """);

        Assert.NotNull(error);
        Assert.Equal(["begin index", "end"], events);
    }

    [Fact]
    public void ABareIncludeReachesTheSameFunctions()
    {
        AssertOnVmAndIl("""
            include std.trace;
            measure("bare", fun() { mark("in"); });
            print(report("why"));
            """,
            "true\n", null,
            "begin bare", "mark in|", "end", "report why");
    }

    [Fact]
    public void ReportAnswersWhatTheSinkAnswers()
    {
        (string output, string? error, List<string> events) = RunOnVm("""
            include std.trace as trace;
            print(trace.report("no black box"));
            """, reportAnswer: false);

        Assert.Null(error);
        Assert.Equal("false\n", output);
        Assert.Equal(["report no black box"], events);
    }

    [Fact]
    public void WithoutASinkNothingHappensAndReportAnswersFalse()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output, sink: null);
        using FletVirtualMachine vm = new(Compile("""
            include std.trace as trace;
            trace.mark("a", "b");
            var ran = false;
            trace.measure("m", fun() { ran = true; });
            print(ran, trace.report("r"));
            """, host).Module!, host);

        FletExecutionResult result = vm.Execute();

        Assert.Null(result.Error);
        Assert.Equal("true false\n", output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ASinkThatThrowsNeverFailsTheProgram()
    {
        RecordingSink sink = new(reportAnswer: true, throws: true);
        StringWriter output = new();
        FletHost host = CreateHost(output, sink);
        using FletVirtualMachine vm = new(Compile("""
            include std.trace as trace;
            trace.mark("a");
            trace.measure("m", fun() { print("body"); });
            print(trace.report("r"));
            """, host).Module!, host);

        FletExecutionResult result = vm.Execute();

        Assert.Null(result.Error);
        // The report's answer is lost with the exception: false.
        Assert.Equal("body\nfalse\n", output.ToString().ReplaceLineEndings("\n"));
        Assert.Equal(["mark a|", "begin m", "end", "report r"], sink.Events);
    }

    [Fact]
    public void AHostInstallsItsSinkAfterBuildingTheModule()
    {
        StandardTraceModule trace = new();
        RecordingSink sink = new();
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(trace)
            .Build();
        FletCompilationResult compilation = Compile("include std.trace as trace;\ntrace.mark(\"late\");", host);
        trace.Sink = sink;
        using FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.Null(vm.Execute().Error);
        Assert.Equal(["mark late|"], sink.Events);
    }

    [Fact]
    public void MeasureTakesANameAndABlock()
    {
        FletHost host = CreateHost(TextWriter.Null, null);
        FletCompilationResult compilation = FletCompilation.Create("""
            include std.trace as trace;
            trace.measure("only a name");
            """, "trace.flet").Compile(host);

        Assert.False(compilation.IsSuccess);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1205");
    }
}
