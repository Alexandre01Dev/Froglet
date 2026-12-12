using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Dom;
using Froglet.StandardLibrary.Dom.Server;
using Xunit;

namespace Froglet.Tests.FletVm;

/// <summary>
/// Tools/FletVm/PageDom.flet: a page script's logic (std.dom) run from its .fletbc by the machine written in Froglet,
/// whose std.dom calls go to the runner's own std.dom (StandardLibrary/PageDomModule.flet, generated from DomApi). Run
/// here on the C# machine with the server document as the page; a fake std.dom keeps the listeners the server ignores,
/// to call them as a host dispatches an event. Opening the next version and starting it again is how FrogLight's
/// --watch reloads a page script's logic.
/// </summary>
public sealed class FletVmPageDomTests
{
    private const string DriverSource = """
        include std.dom;
        import PageDom.{open, start};

        fun pageOpen(path: String): String { return open(path); }
        fun pageStart() { start(); }
        """;

    private const string CounterPage = """
        include std.dom;

        var clicks = 0;

        export fun start() {
            Element made = document.createElement("p");
            made.id = "count";
            document.body.append(made);
            Element? count = document.getElementById("count");
            if (count != null) {
                count.textContent = "Clicks: 0";
                count.classList.add("counter");
                List<Element> all = document.querySelectorAll("p");
                count.setAttribute("data-found", str(all.length));
                var dropped = fun(e: Event) { clicks = clicks + 100; };
                count.addEventListener("click", dropped);
                count.removeEventListener("click", dropped);
                count.addEventListener("click", fun(e: Event) {
                    clicks = clicks + 1;
                    count.textContent = "Clicks: " + str(clicks);
                });
            }
            console.log("started");
        }
        """;

    private static readonly FletExecutionOptions Unlimited = new() { InstructionBudget = long.MaxValue };

    [Fact]
    public void TheModuleFollowsDomApi()
    {
        string path = Path.Combine(RepositoryRoot(), PageDomModuleSource.RelativePath);
        string rendered = PageDomModuleSource.Render();
        if (Environment.GetEnvironmentVariable(PageDomModuleSource.WriteVariable) == "1")
            File.WriteAllText(path, rendered);
        Assert.True(File.Exists(path), $"{path} is missing: run this test with {PageDomModuleSource.WriteVariable}=1.");
        Assert.True(File.ReadAllText(path).ReplaceLineEndings("\n") == rendered,
            $"{PageDomModuleSource.RelativePath} does not follow DomApi: run this test with {PageDomModuleSource.WriteVariable}=1.");
    }

    [Fact]
    public void ThePageDrivesItsDocumentAndItsListenerThroughTheRunner()
    {
        string bytecode = WriteBytecode(CounterPage);
        try
        {
            Page page = new();
            Assert.Equal("", page.Open(bytecode));
            page.Start();
            Assert.Equal("<body><p id=\"count\" class=\"counter\" data-found=\"1\">Clicks: 0</p></body>", page.Html());
            // The listener removed was the one added: one listener stays.
            Assert.Single(page.Listeners);
            page.Click();
            page.Click();
            Assert.Contains(">Clicks: 2</p>", page.Html(), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(bytecode);
        }
    }

    [Fact]
    public void OpeningTheNextVersionReloadsTheLogic()
    {
        string first = WriteBytecode(CounterPage);
        string second = WriteBytecode(CounterPage.Replace("\"Clicks: \"", "\"Taps: \"", StringComparison.Ordinal));
        try
        {
            Page page = new();
            Assert.Equal("", page.Open(first));
            page.Start();
            page.Click();
            Assert.Contains(">Clicks: 1</p>", page.Html(), StringComparison.Ordinal);

            // The host reloads the page: a new document, the next version of the logic, its state from the start.
            page.Reload();
            Assert.Equal("", page.Open(second));
            page.Start();
            page.Click();
            Assert.Contains(">Taps: 1</p>", page.Html(), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }

    [Fact]
    public void APageCallTheHostRefusesFailsStartWithItsCode()
    {
        const string refused = """
            include std.dom;
            export fun start() {
                Element script = document.createElement("script");
                document.body.append(script);
            }
            """;
        string bytecode = WriteBytecode(refused);
        try
        {
            Page page = new();
            Assert.Contains("cannot read", page.Open(bytecode + ".missing"), StringComparison.Ordinal);
            Assert.Equal("FLETVM05", page.StartFailure().Code);
            Assert.Equal("", page.Open(bytecode));
            FletRuntimeError failure = page.StartFailure();
            Assert.Equal(DomApi.RefusedCode, failure.Code);
            Assert.Equal("<body></body>", page.Html());
        }
        finally
        {
            File.Delete(bytecode);
        }
    }

    private static string WriteBytecode(string source)
    {
        string path = Path.Combine(Path.GetTempPath(), "fletvm-page-dom.flet");
        FletHost host = FletServerPage.CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, path).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        byte[] bytes = FletBytecodeFile.Write(compilation.Module!, host,
            new FletBytecodeWriteOptions { SourceRoot = Path.GetDirectoryName(path) });
        string bytecode = Path.Combine(Path.GetTempPath(), $"fletvm-page-dom-{Guid.NewGuid():N}.fletbc");
        File.WriteAllBytes(bytecode, bytes);
        return bytecode;
    }

    /// <summary>
    /// PageDom.flet compiled with a driver of its exports and run on the C# machine, over a server document; the
    /// listeners the page adds are kept, as a host keeps them, to be called with an event.
    /// </summary>
    private sealed class Page
    {
        private readonly FletVirtualMachine _machine;
        private FletServerDom _document = new(new Dictionary<string, FletServerNode>());
        private FletValue _event = FletValue.Null;

        public List<FletValue> Listeners { get; } = [];

        public Page()
        {
            FletHost host = new FletHostBuilder()
                .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
                .AddModule(new StandardDomModule(Implementation))
                .AllowNativeLibraries()
                .Build();
            string driver = Path.Combine(RepositoryRoot(), "Tools", "FletVm", "page_dom_driver.flet");
            FletCompilationResult compilation = FletCompilation.Create(DriverSource, driver).Compile(host);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            _machine = new FletVirtualMachine(compilation.Module!, host);
            FletExecutionResult initialization = _machine.Execute(Unlimited);
            Assert.True(initialization.IsSuccess, initialization.Error?.ToString());
        }

        private FletNativeFunction? Implementation(DomMember member)
        {
            if (member.Name == "addEventListener")
            {
                return (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                {
                    // The event the host would dispatch: a handle of the type the listener takes.
                    if (_event.Kind == FletValueKind.Null)
                        _event = FletValue.FromNativeObject("Event", 1);
                    if (!Listeners.Contains(arguments[2]))
                        Listeners.Add(arguments[2]);
                    return FletCallResult.Success(FletValue.Null);
                };
            }
            if (member.Name == "removeEventListener")
            {
                return (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                {
                    Listeners.Remove(arguments[2]);
                    return FletCallResult.Success(FletValue.Null);
                };
            }
            return FletServerDom.Implementation(member);
        }

        public string Open(string path)
        {
            using IDisposable scope = _document.Enter();
            FletExecutionResult call = _machine.InvokeFunction("pageOpen", [FletValue.FromString(path)], Unlimited);
            Assert.True(call.IsSuccess, call.Error?.ToString());
            return call.Value.AsString();
        }

        public void Start()
        {
            using IDisposable scope = _document.Enter();
            FletExecutionResult call = _machine.InvokeFunction("pageStart", [], Unlimited);
            Assert.True(call.IsSuccess, call.Error?.ToString());
        }

        public FletRuntimeError StartFailure()
        {
            using IDisposable scope = _document.Enter();
            FletExecutionResult call = _machine.InvokeFunction("pageStart", [], Unlimited);
            Assert.False(call.IsSuccess, "start did not fail");
            return call.Error!;
        }

        /// <summary>A click on the page: each listener called with the event, as a host dispatches it.</summary>
        public void Click()
        {
            using IDisposable scope = _document.Enter();
            foreach (FletValue listener in Listeners.ToArray())
            {
                FletExecutionResult call = _machine.InvokeFunctionValue(listener, [_event], Unlimited);
                Assert.True(call.IsSuccess, call.Error?.ToString());
            }
        }

        /// <summary>The host loads the page again: a new document, without the listeners of the one before.</summary>
        public void Reload()
        {
            _document = new FletServerDom(new Dictionary<string, FletServerNode>());
            Listeners.Clear();
        }

        public string Html() => _document.Body.ToHtml();
    }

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
