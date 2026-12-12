using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests.FletVm;

/// <summary>
/// Tools/FletVm/PageLogic.flet: a page's logic run from its .fletbc by the machine written in Froglet, behind the
/// contract a host (LilyFrame's FrogLight) calls a page's native library by. The counter page's logic
/// (Froglet.Js.Tests/Web/counter) answers through it what the C# machine answers running the same code, and opening a
/// second version replaces the first, which is how FrogLight's --watch reloads a page's logic.
/// </summary>
public sealed class FletVmPageLogicTests
{
    private const string DriverSource = """
        import PageLogic.{open, has, start, handle, handleEvent, timer, message};

        fun pageOpen(path: String): String { return open(path); }
        fun pageHas(name: String): Bool { return has(name); }
        fun pageStart(): String { return start(); }
        fun pageHandle(kind: String, action: String, target: String): String { return handle(kind, action, target); }
        fun pageHandleEvent(kind: String, action: String, target: String, detail: String): String {
            return handleEvent(kind, action, target, detail);
        }
        fun pageTimer(id: Int): String { return timer(id); }
        fun pageMessage(channel: String, payload: String): String { return message(channel, payload); }
        """;

    private static readonly FletExecutionOptions Unlimited = new() { InstructionBudget = long.MaxValue };

    [Fact]
    public void TheCounterPageAnswersAsOnTheCSharpMachine()
    {
        string logic = File.ReadAllText(CounterLogicPath());
        string bytecode = WriteBytecode(logic, CounterLogicPath());
        try
        {
            Runner runner = new();
            Assert.Equal("", runner.Call("pageOpen", Text(bytecode)));
            Direct direct = new(logic, CounterLogicPath());

            Assert.Equal(direct.Call("start"), runner.Call("pageStart"));
            Assert.Equal(direct.Call("handle", Text("click"), Text("increment"), Text("inc")),
                runner.Call("pageHandle", Text("click"), Text("increment"), Text("inc")));
            // The page has no handleEvent: the runner gives the event to its handle.
            Assert.Equal(direct.Call("handle", Text("click"), Text("increment"), Text("inc")),
                runner.Call("pageHandleEvent", Text("click"), Text("increment"), Text("inc"), Text("1\t2\t0\t")));
            Assert.Equal(direct.Call("timer", FletValue.FromInteger(1)), runner.Call("pageTimer", FletValue.FromInteger(1)));
            Assert.Equal(direct.Call("message", Text("reset"), Text("now")),
                runner.Call("pageMessage", Text("reset"), Text("now")));
            string counted = runner.Call("pageHandle", Text("click"), Text("increment"), Text("inc"));
            Assert.Contains("text\tcount\tCount: 1\n", counted, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(bytecode);
        }
    }

    [Fact]
    public void OpeningTheNextVersionReplacesThePage()
    {
        string logic = File.ReadAllText(CounterLogicPath());
        string first = WriteBytecode(logic, CounterLogicPath());
        string second = WriteBytecode(logic.Replace("\"Count: \"", "\"Total: \"", StringComparison.Ordinal),
            CounterLogicPath());
        try
        {
            Runner runner = new();
            Assert.Equal("", runner.Call("pageOpen", Text(first)));
            runner.Call("pageStart");
            Assert.Contains("Count: 2", Twice(runner), StringComparison.Ordinal);

            Assert.Equal("", runner.Call("pageOpen", Text(second)));
            Assert.Contains("text\tcount\tTotal: 0\n", runner.Call("pageStart"), StringComparison.Ordinal);
            Assert.Contains("Total: 2", Twice(runner), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }

        static string Twice(Runner runner)
        {
            runner.Call("pageHandle", Text("click"), Text("increment"), Text("inc"));
            return runner.Call("pageHandle", Text("click"), Text("increment"), Text("inc"));
        }
    }

    [Fact]
    public void AFailureOfThePageIsALogLineAndAMissingFileIsSaid()
    {
        const string logic = """
            export fun start(): String { return "log\tready\n"; }
            export fun handle(kind: String, action: String, target: String): String {
                List<Int> empty = [];
                return "text\tx\t" + str(empty[3]) + "\n";
            }
            """;
        string path = Path.Combine(Path.GetTempPath(), "fletvm-page-failing.flet");
        string bytecode = WriteBytecode(logic, path);
        try
        {
            Runner runner = new();
            Assert.Contains("cannot read", runner.Call("pageOpen", Text(bytecode + ".missing")), StringComparison.Ordinal);
            Assert.StartsWith("log\tfletvm: no page logic is open", runner.Call("pageStart"), StringComparison.Ordinal);
            Assert.Equal("", runner.Call("pageOpen", Text(bytecode)));
            Assert.Equal("log\tready\n", runner.Call("pageStart"));
            string failed = runner.Call("pageHandle", Text("click"), Text("x"), Text(""));
            Assert.StartsWith("log\tfletvm: handle: ", failed, StringComparison.Ordinal);
            Assert.Equal("", runner.Call("pageTimer", FletValue.FromInteger(1)));
            Assert.Equal("log\tready\n", runner.Call("pageStart"));
        }
        finally
        {
            File.Delete(bytecode);
        }
    }

    private static FletValue Text(string text) => FletValue.FromString(text);

    private static string WriteBytecode(string source, string path)
    {
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create(source, path).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        byte[] bytes = FletBytecodeFile.Write(compilation.Module!, host,
            new FletBytecodeWriteOptions { SourceRoot = Path.GetDirectoryName(path) });
        string bytecode = Path.Combine(Path.GetTempPath(), $"fletvm-page-{Guid.NewGuid():N}.fletbc");
        File.WriteAllBytes(bytecode, bytes);
        return bytecode;
    }

    /// <summary>PageLogic.flet compiled with a driver of its exports and run on the C# machine.</summary>
    private sealed class Runner
    {
        private readonly FletVirtualMachine _machine;

        public Runner()
        {
            FletHost host = new FletHostBuilder()
                .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
                .AllowNativeLibraries()
                .Build();
            string driver = Path.Combine(RepositoryRoot(), "Tools", "FletVm", "page_driver.flet");
            FletCompilationResult compilation = FletCompilation.Create(DriverSource, driver).Compile(host);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            _machine = new FletVirtualMachine(compilation.Module!, host);
            FletExecutionResult initialization = _machine.Execute(Unlimited);
            Assert.True(initialization.IsSuccess, initialization.Error?.ToString());
        }

        public string Call(string name, params FletValue[] arguments)
        {
            FletExecutionResult call = _machine.InvokeFunction(name, arguments, Unlimited);
            Assert.True(call.IsSuccess, call.Error?.ToString());
            return call.Value.Kind == FletValueKind.Bool ? call.Value.ToDisplayString() : call.Value.AsString();
        }
    }

    /// <summary>The same logic compiled and run by the C# machine itself.</summary>
    private sealed class Direct
    {
        private readonly FletVirtualMachine _machine;

        public Direct(string source, string path)
        {
            FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
            FletCompilationResult compilation = FletCompilation.Create(source, path).Compile(host);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            _machine = new FletVirtualMachine(compilation.Module!, host);
            Assert.True(_machine.Execute(Unlimited).IsSuccess);
        }

        public string Call(string name, params FletValue[] arguments)
        {
            FletExecutionResult call = _machine.InvokeFunction(name, arguments, Unlimited);
            Assert.True(call.IsSuccess, call.Error?.ToString());
            return call.Value.AsString();
        }
    }

    private static string CounterLogicPath() =>
        Path.Combine(RepositoryRoot(), "Tests", "Froglet.Js.Tests", "Web", "counter", "logic.flet");

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
        }

        throw new InvalidOperationException("The repository root was not found above the test assembly.");
    }
}
