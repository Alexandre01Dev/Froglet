using System.Collections.Concurrent;
using Froglet.Compilation;
using Froglet.Debugging;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class DebuggerTests
{
    private static readonly string SourcePath = Path.Combine(Path.GetTempPath(), "froglet-debugger-tests", "main.flet");

    // Line numbers matter: the tests set breakpoints on them.
    private const string Program = """
        record Point { x: Float, y: Float }
        class Counter {
            var value: Int = 0;
            fun add(amount: Int): Int {
                this.value = this.value + amount;
                return this.value;
            }
        }
        fun area(width: Int, height: Int): Int {
            var product = width * height;
            return product;
        }
        var origin = Point(x: 1.5, y: -2.0);
        List<Int> numbers = [10, 20, 30];
        Map scores = { ada: 3, bob: 5 };
        var counter = Counter();
        var total = area(3, 4);
        counter.add(total);

        print(total);
        """;

    [Fact]
    public void Breakpoint_StopsAtTheLineWithTheCallStackAndTypedParameters()
    {
        using DebugHarness harness = DebugHarness.Start(Program, debugger =>
            Assert.True(debugger.SetBreakpoints(SourcePath, [new FletBreakpointRequest(10)])[0].Verified));

        FletDebugStop stop = harness.NextStop();
        Assert.Equal(FletStopReason.Breakpoint, stop.Reason);
        Assert.Equal(["area", "(module)"], stop.Frames.Select(frame => frame.FunctionName));
        Assert.Equal([10, 17], stop.Frames.Select(frame => frame.Line));
        Assert.Equal(SourcePath, stop.Frames[0].SourcePath);

        IReadOnlyList<FletDebugVariable> locals = stop.Frames[0].GetLocals();
        // `product` is declared by the statement about to run, so it is not in scope yet.
        Assert.Equal(["width", "height"], locals.Select(local => local.Name));
        Assert.Equal(["3", "4"], locals.Select(local => local.Value));
        Assert.All(locals, local => Assert.Equal("Int", local.TypeName));

        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);
        Assert.Equal("12\n", harness.Output);
    }

    [Fact]
    public void StepOver_StepIn_And_StepOut_FollowStatements()
    {
        using DebugHarness harness = DebugHarness.Start(Program, debugger =>
            debugger.SetBreakpoints(SourcePath, [new FletBreakpointRequest(10)]));

        Assert.Equal(10, harness.NextStop().Frames[0].Line);
        harness.Debugger.StepOver();
        FletDebugStop afterDeclaration = harness.NextStop();
        Assert.Equal(FletStopReason.Step, afterDeclaration.Reason);
        Assert.Equal(11, afterDeclaration.Frames[0].Line);
        FletDebugVariable product = Assert.Single(afterDeclaration.Frames[0].GetLocals(), local => local.Name == "product");
        Assert.Equal("12", product.Value);

        harness.Debugger.StepOut();
        FletDebugStop inCaller = harness.NextStop();
        Assert.Equal("(module)", inCaller.Frames[0].FunctionName);
        Assert.Equal(18, inCaller.Frames[0].Line);

        harness.Debugger.StepIn();
        FletDebugStop inMethod = harness.NextStop();
        Assert.Equal(["Counter.add", "(module)"], inMethod.Frames.Select(frame => frame.FunctionName));
        Assert.Equal(5, inMethod.Frames[0].Line);
        IReadOnlyList<FletDebugVariable> locals = inMethod.Frames[0].GetLocals();
        Assert.Equal(["this", "amount"], locals.Select(local => local.Name));
        FletDebugVariable self = locals[0];
        Assert.Equal("Counter", self.TypeName);
        Assert.True(self.HasChildren);
        FletDebugVariable value = Assert.Single(self.GetChildren());
        Assert.Equal(("value", "0", "Int", "this.value"), (value.Name, value.Value, value.TypeName, value.EvaluateName));

        harness.Debugger.StepOver();
        Assert.Equal(6, harness.NextStop().Frames[0].Line);
        // Stepping over the return lands on the caller's next statement.
        harness.Debugger.StepOver();
        FletDebugStop backInModule = harness.NextStop();
        Assert.Equal(("(module)", 20), (backInModule.Frames[0].FunctionName, backInModule.Frames[0].Line));

        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);
    }

    [Fact]
    public void Globals_ExpandRecordsListsMapsAndObjects()
    {
        using DebugHarness harness = DebugHarness.Start(Program, debugger =>
            debugger.SetBreakpoints(SourcePath, [new FletBreakpointRequest(18)]));

        FletDebugFrame module = harness.NextStop().Frames[0];
        Dictionary<string, FletDebugVariable> globals = module.GetGlobals().ToDictionary(global => global.Name);
        Assert.Equal(["origin", "numbers", "scores", "counter", "total"], globals.Keys);

        FletDebugVariable origin = globals["origin"];
        Assert.Equal(("Point", "Point(x: 1.5, y: -2.0)"), (origin.TypeName, origin.Value));
        Assert.Equal(["x = 1.5 : Float", "y = -2.0 : Float"],
            origin.GetChildren().Select(field => $"{field.Name} = {field.Value} : {field.TypeName}"));

        FletDebugVariable numbers = globals["numbers"];
        Assert.Equal(("List<Int>", "[10, 20, 30]", 3), (numbers.TypeName, numbers.Value, numbers.ChildCount));
        Assert.True(numbers.IsIndexed);
        Assert.Equal(["[0]=10:Int:numbers[0]", "[1]=20:Int:numbers[1]", "[2]=30:Int:numbers[2]"],
            numbers.GetChildren().Select(item => $"{item.Name}={item.Value}:{item.TypeName}:{item.EvaluateName}"));
        Assert.Equal(["[1]"], numbers.GetChildren(1, 1).Select(item => item.Name));

        FletDebugVariable scores = globals["scores"];
        Assert.Equal(["\"ada\"=3", "\"bob\"=5"], scores.GetChildren().Select(entry => $"{entry.Name}={entry.Value}"));

        Assert.Equal("Counter {value: 0}", globals["counter"].Value);
        Assert.Equal("12", globals["total"].Value);

        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);
    }

    [Fact]
    public void ModuleFrame_HidesGlobalsTheModuleHasNotDeclaredYet()
    {
        using DebugHarness harness = DebugHarness.Start(Program, debugger =>
            debugger.SetBreakpoints(SourcePath, [new FletBreakpointRequest(15)]));

        Assert.Equal(["origin", "numbers"], harness.NextStop().Frames[0].GetGlobals().Select(global => global.Name));
        harness.Debugger.Continue();
        harness.Finish();
    }

    [Fact]
    public void Evaluate_ReadsStateAndRefusesCallsAndAssignments()
    {
        using DebugHarness harness = DebugHarness.Start(Program, debugger =>
            debugger.SetBreakpoints(SourcePath, [new FletBreakpointRequest(11)]));

        FletDebugStop stop = harness.NextStop();
        FletDebugFrame area = stop.Frames[0];
        FletDebugFrame module = stop.Frames[1];
        Assert.Equal("13", Value(area.Evaluate("product + 1")));
        Assert.Equal("true", Value(area.Evaluate("width < height && product == 12")));
        Assert.Equal("2.5", Value(module.Evaluate("origin.x + 1")));
        Assert.Equal("40", Value(module.Evaluate("numbers[1] * 2")));
        Assert.Equal("30", Value(module.Evaluate("numbers[-1]")));
        Assert.Equal("3", Value(module.Evaluate("numbers.length")));
        Assert.Equal("5", Value(module.Evaluate("scores[\"bob\"]")));
        Assert.Equal("\"w=3\"", Value(area.Evaluate("\"w=${width}\"")));
        Assert.Equal("0", Value(module.Evaluate("counter.value")));

        FletDebugEvaluation call = module.Evaluate("area(1, 2)");
        Assert.False(call.IsSuccess);
        Assert.Contains("Calls are not allowed", call.Error);
        Assert.Contains("Assignments are not allowed", module.Evaluate("total = 3").Error);
        Assert.Contains("not allowed", module.Evaluate("counter.add(1)").Error);
        Assert.Contains("does not exist", area.Evaluate("missing").Error);
        Assert.Contains("outside the list", module.Evaluate("numbers[7]").Error);

        // Nothing above ran: the program finishes with the state it would have had anyway.
        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);
        Assert.Equal("12\n", harness.Output);
    }

    [Fact]
    public void UncaughtRuntimeError_StopsWithTheErrorWhereItWasRaised()
    {
        const string source = """
            fun pick(items: List<Int>, index: Int): Int {
                return items[index];
            }
            var values = [1, 2];
            print(pick(values, 5));
            """;
        using DebugHarness harness = DebugHarness.Start(source, _ => { });

        FletDebugStop stop = harness.NextStop();
        Assert.Equal(FletStopReason.Error, stop.Reason);
        Assert.NotNull(stop.Error);
        Assert.StartsWith("FLET2", stop.Error!.Code);
        Assert.Equal(["pick", "(module)"], stop.Frames.Select(frame => frame.FunctionName));
        Assert.Equal(2, stop.Frames[0].Line);
        Assert.Equal(["items", "index"], stop.Frames[0].GetLocals().Select(local => local.Name));

        harness.Debugger.Continue();
        FletExecutionResult result = harness.Finish();
        Assert.False(result.IsSuccess);
        Assert.Equal(stop.Error.Code, result.Error!.Code);
    }

    [Fact]
    public void CaughtErrors_StopOnlyWhenAsked()
    {
        const string source = """
            try {
                throw Error("boom");
            } catch (e: Error) {
                print("caught");
            }
            """;
        using (DebugHarness quiet = DebugHarness.Start(source, _ => { }))
        {
            Assert.True(quiet.Finish().IsSuccess);
            Assert.Equal("caught\n", quiet.Output);
        }

        using DebugHarness harness = DebugHarness.Start(source, debugger => debugger.BreakOnCaughtErrors = true);
        FletDebugStop stop = harness.NextStop();
        Assert.Equal(FletStopReason.Error, stop.Reason);
        Assert.Equal(2, stop.Frames[0].Line);
        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);
        Assert.Equal("caught\n", harness.Output);
    }

    [Fact]
    public void Pause_StopsARunningLoop_And_Terminate_AbortsIt()
    {
        const string source = """
            var spins = 0;
            while (true) {
                spins = spins + 1;
            }
            """;
        using DebugHarness harness = DebugHarness.Start(source, _ => { });
        Thread.Sleep(50);
        harness.Debugger.Pause();
        FletDebugStop stop = harness.NextStop();
        Assert.Equal(FletStopReason.Pause, stop.Reason);
        Assert.Contains(stop.Frames[0].Line, new[] { 2, 3 });
        Assert.True(long.Parse(stop.Frames[0].Evaluate("spins").Value!.Value) > 0);

        harness.Debugger.Terminate();
        Assert.IsType<FletDebugTerminatedException>(harness.FinishWithException());
    }

    [Fact]
    public void ConditionalBreakpoint_HitCount_And_LogPoint()
    {
        const string source = """
            var sum = 0;
            for (i in 0..10) {
                sum = sum + i;
            }
            print(sum);
            """;
        using DebugHarness harness = DebugHarness.Start(source, debugger =>
            debugger.SetBreakpoints(SourcePath,
            [
                new FletBreakpointRequest(3, Condition: "i == 7"),
                new FletBreakpointRequest(5, LogMessage: "sum = {sum}")
            ]));

        FletDebugStop stop = harness.NextStop();
        Assert.Equal("7", stop.Frames[0].Evaluate("i").Value!.Value);
        Assert.Equal("21", stop.Frames[0].Evaluate("sum").Value!.Value);
        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);
        Assert.Equal(["sum = 45\n"], harness.DebuggerOutput);

        using DebugHarness counted = DebugHarness.Start(source, debugger =>
            debugger.SetBreakpoints(SourcePath, [new FletBreakpointRequest(3, HitCondition: ">= 9")]));
        Assert.Equal("8", counted.NextStop().Frames[0].Evaluate("i").Value!.Value);
        counted.Debugger.Continue();
        Assert.Equal("9", counted.NextStop().Frames[0].Evaluate("i").Value!.Value);
        counted.Debugger.Continue();
        Assert.True(counted.Finish().IsSuccess);
    }

    [Theory]
    [InlineData("struct")]
    [InlineData("class")]
    public void ConditionalBreakpoint_ReadsAFieldOfALocal(string kind)
    {
        string source = $$"""
            {{kind}} Cart {
                Float total = 0.0;
            }
            fun run(): Void {
                var c = Cart();
                for (i in 0..4) {
                    c.total = c.total + 40.0;
                    print(c.total);
                }
            }
            run();
            """;
        using DebugHarness harness = DebugHarness.Start(source, debugger =>
            Assert.True(debugger.SetBreakpoints(SourcePath,
                [new FletBreakpointRequest(8, Condition: "c.total > 150.0")])[0].Verified));

        FletDebugStop stop = harness.NextStop();
        Assert.Equal(8, stop.Frames[0].Line);
        Assert.Equal("3", Value(stop.Frames[0].Evaluate("i")));
        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);
        Assert.Empty(harness.DebuggerOutput);
    }

    [Fact]
    public void ConditionalBreakpoint_ReadsAFieldThroughARefParameter()
    {
        const string source = """
            struct Cart {
                Float total = 0.0;
            }
            fun report(ref c: Cart, i: Int): Void {
                print(i);
            }
            fun run(): Void {
                Cart c = Cart();
                for (i in 0..4) {
                    c.total = c.total + 40.0;
                    report(ref c, i);
                }
            }
            run();
            """;
        List<FletBreakpointResult> changed = [];
        using DebugHarness harness = DebugHarness.Start(source, debugger =>
        {
            debugger.BreakpointChanged += changed.Add;
            Assert.True(debugger.SetBreakpoints(SourcePath,
                [new FletBreakpointRequest(5, Condition: "c.total > 150.0")])[0].Verified);
        });

        FletDebugStop stop = harness.NextStop();
        Assert.Equal("3", Value(stop.Frames[0].Evaluate("i")));
        Assert.Equal("160.0", Value(stop.Frames[0].Evaluate("c.total")));
        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);
        Assert.Empty(changed);
    }

    [Theory]
    [InlineData("c.total >", true)]
    [InlineData("nope > 1", false)]
    [InlineData("c.missing > 1.0", false)]
    [InlineData("c.total > \"text\"", false)]
    public void ConditionalBreakpoint_ThatCannotBeEvaluated_IsReportedAndDoesNotStop(string condition, bool syntax)
    {
        const string source = """
            class Cart {
                Float total = 0.0;
            }
            fun run(): Void {
                var c = Cart();
                for (i in 0..3) {
                    c.total = c.total + 40.0;
                    print(c.total);
                }
            }
            run();
            """;
        IReadOnlyList<FletBreakpointResult> results = [];
        ConcurrentQueue<FletBreakpointResult> changed = new();
        using DebugHarness harness = DebugHarness.Start(source, debugger =>
        {
            debugger.BreakpointChanged += changed.Enqueue;
            results = debugger.SetBreakpoints(SourcePath, [new FletBreakpointRequest(8, Condition: condition)]);
        });

        // Never stops: Finish asserts that no stop is pending.
        Assert.True(harness.Finish().IsSuccess);
        Assert.Equal("40\n80\n120\n", harness.Output);
        if (syntax)
        {
            Assert.False(results[0].Verified);
            Assert.Equal(8, results[0].Line);
            Assert.Contains("condition", results[0].Message, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(changed);
        }
        else
        {
            Assert.True(results[0].Verified);
            // Reported once, not once per hit: the breakpoint becomes unverified with the reason.
            FletBreakpointResult update = Assert.Single(changed);
            Assert.Equal(results[0].Id, update.Id);
            Assert.False(update.Verified);
            Assert.Contains("condition", update.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ConditionalBreakpoint_ReadsANestedField()
    {
        const string source = """
            class Leaf {
                Int c = 0;
            }
            class Branch {
                Leaf b;
                init() { this.b = Leaf(); }
            }
            fun run(): Void {
                var a = Branch();
                for (i in 0..5) {
                    a.b.c = a.b.c + 1;
                    print(a.b.c);
                }
            }
            run();
            """;
        using DebugHarness harness = DebugHarness.Start(source, debugger =>
            Assert.True(debugger.SetBreakpoints(SourcePath,
                [new FletBreakpointRequest(12, Condition: "a.b.c == 4")])[0].Verified));

        FletDebugStop stop = harness.NextStop();
        Assert.Equal("3", Value(stop.Frames[0].Evaluate("i")));
        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);
        Assert.Empty(harness.DebuggerOutput);
    }

    [Fact]
    public void Breakpoints_MoveToTheNextStatement_AndRefuseLinesPastTheEnd()
    {
        IReadOnlyList<FletBreakpointResult> results = [];
        using DebugHarness harness = DebugHarness.Start(Program, debugger =>
            results = debugger.SetBreakpoints(SourcePath,
            [
                new FletBreakpointRequest(9),
                new FletBreakpointRequest(19),
                new FletBreakpointRequest(40)
            ]));

        Assert.Equal([(true, 10), (true, 20)], results.Take(2).Select(result => (result.Verified, result.Line ?? 0)));
        Assert.False(results[2].Verified);
        Assert.Equal(10, harness.NextStop().Frames[0].Line);
        harness.Debugger.Continue();
        Assert.Equal(20, harness.NextStop().Frames[0].Line);
        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);

        FletDebugger other = new(harness.Debugger.Module);
        Assert.False(other.SetBreakpoints("/elsewhere/other.flet", [new FletBreakpointRequest(1)])[0].Verified);
    }

    [Fact]
    public void LoopBreakpoint_HitsEveryIteration_AndRecursionShowsEveryFrame()
    {
        const string source = """
            fun factorial(n: Int): Int {
                if (n <= 1) {
                    return 1;
                }
                return n * factorial(n - 1);
            }
            print(factorial(3));
            """;
        using DebugHarness harness = DebugHarness.Start(source, debugger =>
            debugger.SetBreakpoints(SourcePath, [new FletBreakpointRequest(2)]));

        for (int depth = 1; depth <= 3; depth++)
        {
            FletDebugStop stop = harness.NextStop();
            Assert.Equal(depth + 1, stop.Frames.Count);
            Assert.Equal((4 - depth).ToString(), stop.Frames[0].GetLocals().Single().Value);
            if (depth > 1)
                Assert.Equal(5, stop.Frames[1].Line);
            harness.Debugger.Continue();
        }

        Assert.True(harness.Finish().IsSuccess);
        Assert.Equal("6\n", harness.Output);
    }

    [Fact]
    public void Closures_ShowCapturedVariables()
    {
        const string source = """
            fun makeAdder(step: Int): fun(Int): Int {
                var bonus = 1;
                return fun(value: Int): Int {
                    return value + step + bonus;
                };
            }
            var addTwo = makeAdder(2);
            print(addTwo(10));
            """;
        using DebugHarness harness = DebugHarness.Start(source, debugger =>
            debugger.SetBreakpoints(SourcePath, [new FletBreakpointRequest(4)]));

        FletDebugStop stop = harness.NextStop();
        Assert.Equal("anonymous function", stop.Frames[0].FunctionName);
        Assert.Equal(["value=10", "step=2", "bonus=1"],
            stop.Frames[0].GetLocals().Select(local => $"{local.Name}={local.Value}"));
        Assert.Equal("13", stop.Frames[0].Evaluate("value + step + bonus").Value!.Value);

        FletDebugVariable adder = stop.Frames[1].GetGlobals().Single(global => global.Name == "addTwo");
        Assert.StartsWith("fun(value: Int)", adder.Value);
        Assert.Equal(["step", "bonus"], adder.GetChildren().Select(child => child.Name));

        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);
    }

    [Fact]
    public void StopOnEntry_StopsAtTheFirstStatement()
    {
        using DebugHarness harness = DebugHarness.Start(Program, debugger => debugger.StopOnEntry());
        FletDebugStop stop = harness.NextStop();
        Assert.Equal((FletStopReason.Entry, 13), (stop.Reason, stop.Frames[0].Line));
        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);
    }

    [Fact]
    public void ResumedFrames_RefuseToBeRead()
    {
        using DebugHarness harness = DebugHarness.Start(Program, debugger =>
            debugger.SetBreakpoints(SourcePath, [new FletBreakpointRequest(10), new FletBreakpointRequest(18)]));
        FletDebugFrame stale = harness.NextStop().Frames[0];
        harness.Debugger.Continue();
        harness.NextStop();
        Assert.Throws<InvalidOperationException>(() => stale.GetLocals());
        harness.Debugger.Continue();
        Assert.True(harness.Finish().IsSuccess);
    }

    [Fact]
    public void DebugInfo_NamesLocalsAndStatementStarts()
    {
        FletHost host = DebugHarness.CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(Program, SourcePath).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Bytecode.BytecodeModule module = compilation.Module!;
        int area = module.Functions.Select((function, index) => (function, index)).Single(pair => pair.function.Name == "area").index;
        Assert.Equal(["width", "height", "product"], module.DebugInfo.GetLocals(area).Select(local => local.Name));
        Assert.Equal([true, true, false], module.DebugInfo.GetLocals(area).Select(local => local.IsParameter));
        Assert.Contains(module.DebugInfo.SequencePoints, point => point.Line == 10);
        Assert.DoesNotContain(module.DebugInfo.SequencePoints, point => point.Line is 1 or 2 or 9 or 19);
    }

    private static string Value(FletDebugEvaluation evaluation)
    {
        Assert.True(evaluation.IsSuccess, evaluation.Error);
        return evaluation.Value!.Value;
    }

    private sealed class DebugHarness : IDisposable
    {
        private readonly BlockingCollection<FletDebugStop> _stops = [];
        private readonly ConcurrentQueue<string> _debuggerOutput = new();
        private readonly StringWriter _output = new();
        private Task<FletExecutionResult>? _run;

        private DebugHarness()
        {
        }

        public FletDebugger Debugger { get; private set; } = null!;

        public string Output => _output.ToString().ReplaceLineEndings("\n");

        public IReadOnlyList<string> DebuggerOutput => _debuggerOutput.ToArray();

        public static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();

        public static DebugHarness Start(string source, Action<FletDebugger> configure)
        {
            DebugHarness harness = new();
            FletHost host = CreateHost(TextWriter.Synchronized(harness._output));
            FletCompilationResult compilation = FletCompilation.Create(source, SourcePath).Compile(host);
            Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
            FletVirtualMachine machine = new(compilation.Module!, host);
            FletDebugger debugger = new(compilation.Module!);
            debugger.Stopped += harness._stops.Add;
            debugger.Output += harness._debuggerOutput.Enqueue;
            machine.AttachDebugger(debugger);
            harness.Debugger = debugger;
            configure(debugger);
            harness._run = Task.Factory.StartNew(
                () => machine.Execute(new FletExecutionOptions { InstructionBudget = long.MaxValue }),
                TaskCreationOptions.LongRunning);
            return harness;
        }

        public FletDebugStop NextStop()
        {
            Task<FletExecutionResult> run = _run!;
            while (true)
            {
                if (_stops.TryTake(out FletDebugStop? stop, 50))
                    return stop;
                if (run.IsCompleted)
                {
                    Assert.Fail(run.IsFaulted
                        ? $"The program failed instead of stopping: {run.Exception}"
                        : $"The program ended instead of stopping: {run.Result.Error}");
                }
            }
        }

        public FletExecutionResult Finish()
        {
            Assert.True(_run!.Wait(TimeSpan.FromSeconds(10)), "The program did not finish.");
            Assert.Empty(_stops);
            return _run.Result;
        }

        public Exception FinishWithException()
        {
            AggregateException failure = Assert.Throws<AggregateException>(() => _run!.Wait(TimeSpan.FromSeconds(10)));
            return failure.InnerException!;
        }

        public void Dispose()
        {
            if (_run is { IsCompleted: false })
            {
                Debugger.Terminate();
                try
                {
                    _run.Wait(TimeSpan.FromSeconds(5));
                }
                catch (AggregateException)
                {
                    // Terminated on purpose.
                }
            }
        }
    }
}
