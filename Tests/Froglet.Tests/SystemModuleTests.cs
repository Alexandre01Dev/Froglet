using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.SystemInfo;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// std.system on the virtual machine: every function asks the host's reader one verb and decodes its JSON answer into
/// the module's records; pid lists are written as the host reads them; without a reader, or when it refuses, every
/// call fails with FLET3006 and the reason, and <c>available()</c> says so beforehand. A web build has no reader.
/// </summary>
public sealed class SystemModuleTests : IDisposable
{
    /// <summary>A project that requests the capability, as an application using std.system does.</summary>
    private readonly string _root = Directory.CreateTempSubdirectory("froglet-system-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>The entry file of a project whose manifest says <paramref name="manifest"/>.</summary>
    private string Entry(string manifest = "include std\nplatforms windows macos linux\ncapability system\n")
    {
        File.WriteAllText(Path.Combine(_root, "froglet.fletproj"), manifest);
        return Path.Combine(_root, "main.flet");
    }

    /// <summary>A reader that answers from a table and records what it was asked.</summary>
    private sealed class FakeSystem(Dictionary<string, string> answers, string? refusal = null, bool throws = false)
        : IFletSystemHost
    {
        public List<string> Asked { get; } = [];

        public bool TryAsk(string verb, string argument, out string answer)
        {
            Asked.Add(argument.Length == 0 ? verb : verb + " " + argument);
            if (throws)
                throw new InvalidOperationException("the reader failed");
            if (refusal is not null)
            {
                answer = refusal;
                return false;
            }
            if (answers.TryGetValue(verb, out string? found))
            {
                answer = found;
                return true;
            }
            answer = "std.system: no verb '" + verb + "'";
            return false;
        }
    }

    private static readonly Dictionary<string, string> Machine = new(StringComparer.Ordinal)
    {
        ["available"] = "true",
        ["self"] = "4242",
        ["processes"] = """
            [{"pid":1,"ppid":0,"started":1577836800000,"cpuNs":3000000000,"rss":4096,"privateBytes":null,"threads":1,
              "name":"init","executable":"/sbin/init","command":"[init]"},
             {"pid":100,"ppid":1,"started":null,"cpuNs":null,"rss":2097152,"privateBytes":8192,"threads":3,
              "name":"app","executable":"/usr/bin/app","command":"/usr/bin/app --flag \"quoted\"","privateWorkingSet":4096}]
            """,
        ["environments"] = """[{"pid":100,"name":"FROGLIGHT_STATS","value":"/tmp/stats"}]""",
        ["footprints"] = """
            [{"pid":100,"name":"app","categories":[{"category":"heap","dirty":8192,"clean":0,"regions":2},
              {"category":"code","dirty":0,"clean":4096,"regions":1}]}]
            """,
        ["memory"] = """[{"pid":1,"footprint":4096,"gpu":null},{"pid":100,"footprint":8192,"gpu":1024,"resident":2048}]""",
        ["counters"] = """[{"pid":100,"cpuNs":5,"threads":3,"diskRead":null,"diskWritten":7,"gpuNs":null}]""",
        ["bridge"] = """[{"pid":100,"path":"/opt/lily/liblilyframe_jsbridge.so"}]""",
        ["machine"] = """{"cpu":"Test CPU","cores":8,"memory":17179869184,"gpus":["GPU A","GPU B"]}""",
        ["stats"] = """{"100-1.json":{"heap":{"used":1}},"100-window.json":{"what":"froglight"}}""",
        ["running"] = "true",
        ["clock"] = """{"epochMs":1577836800000,"offsetMinutes":60}""",
        ["settings.get"] = "{\"theme\":\"dark\"}",
        ["settings.put"] = "true",
    };

    private static FletHost CreateHost(TextWriter output, IFletSystemHost? reader, bool registerOwn = true)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule());
        if (registerOwn)
            builder.AddModule(new NativeSystemModule(reader));
        return builder.Build();
    }

    private (string Output, string? Code, string? Message) Run(string source, IFletSystemHost? reader,
        bool registerOwn = true)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output, reader, registerOwn);
        string entry = Entry();
        File.WriteAllText(entry, source);
        FletCompilationResult compilation = FletCompilation.Create(source, entry).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        return (output.ToString().ReplaceLineEndings("\n"), result.Error?.Code, result.Error?.Message);
    }

    [Fact]
    public void EveryFunctionDecodesItsVerbsAnswer()
    {
        FakeSystem reader = new(Machine);
        (string output, string? code, string? message) = Run("""
            include std.system as system;

            print(system.available());
            print(system.pid());
            const all = system.processes();
            print(all.length);
            print("${all[0].name} ${all[0].started ?? -1} ${all[0].privateBytes ?? -1} ${all[0].command}");
            print("${all[1].name} ${all[1].started ?? -1} ${all[1].cpuNs ?? -1} ${all[1].privateBytes ?? -1} ${all[1].command}");
            print("${all[0].privateWorkingSet ?? -1} ${all[1].privateWorkingSet ?? -1}");
            print(system.environments([100])[0].value);
            const f = system.footprints([100, 555])[0];
            print("${f.name} ${f.categories.length} ${f.categories[0].category} ${f.categories[0].dirty} ${f.categories[1].clean}");
            for (m in system.memory([1, 100], [100])) { print("${m.pid} ${m.footprint} ${m.gpu ?? -1} ${m.resident ?? -1}"); }
            const c = system.counters([100])[0];
            print("${c.cpuNs ?? -1} ${c.diskRead ?? -1} ${c.diskWritten ?? -1} ${c.gpuNs ?? -1}");
            print(system.bridges([100])[0].path);
            const machine = system.machine();
            print("${machine.cpu ?? "?"} ${machine.cores ?? -1} ${machine.memory ?? -1} ${machine.gpus.length}");
            print(system.stats("/tmp/stats").length);
            print(system.running(100));
            const clock = system.clock();
            print("${clock.epochMs} ${clock.offsetMinutes}");
            print(system.setting("theme"));
            system.keep("theme", "light");
            """, reader);
        Assert.Null(code ?? message);
        Assert.Equal("""
            true
            4242
            2
            init 1577836800000 -1 [init]
            app -1 -1 8192 /usr/bin/app --flag "quoted"
            -1 4096
            /tmp/stats
            app 2 heap 8192 4096
            1 4096 -1 -1
            100 8192 1024 2048
            5 -1 7 -1
            /opt/lily/liblilyframe_jsbridge.so
            Test CPU 8 17179869184 2
            2
            true
            1577836800000 60
            {"theme":"dark"}
            """.ReplaceLineEndings("\n") + "\n", output);
        // Pid lists as the host reads them: decimal, commas, the GPU's after a semicolon; a setting after a line end.
        Assert.Equal(
        [
            "available", "self", "processes", "environments 100", "footprints 100,555", "memory 1,100;100",
            "counters 100", "bridge 100", "machine", "stats /tmp/stats", "running 100", "clock",
            "settings.get theme", "settings.put theme\nlight"
        ], reader.Asked);
    }

    [Fact]
    public void AReadAskedLaterIsAnsweredThroughSettleInItsOwnTurn()
    {
        // The host answers `later` with a ticket at once; its answer comes as a message on "std.system" ("<ticket>",
        // 1 or 0, the text, a line each), which settle hands to the read's done, once; other messages are left alone.
        Dictionary<string, string> answers = new(Machine, StringComparer.Ordinal) { ["later"] = "7" };
        FakeSystem reader = new(answers);
        (string output, string? code, string? message) = Run("""
            include std.system as system;
            import std.system.{Process};

            system.processesLater(fun(table: List<Process>?, why: String): Void {
                if (table == null) { print("refused: " + why); } else { const t: List<Process> = table; print("listed ${t.length}"); }
            });
            print(system.pending());
            system.settle("other", "7\n1\n[]");
            system.settle("std.system", "8\n1\n[]");
            print(system.pending());
            system.settle("std.system", "7\n1\n[{\"pid\":1,\"ppid\":0,\"name\":\"a\",\"executable\":\"\",\"command\":\"\"}]");
            print(system.pending());
            system.settle("std.system", "7\n1\n[]");
            system.later("machine", "", fun(ok: Bool, text: String): Void { print("${ok} ${text}"); });
            system.settle("std.system", "7\n0\nstd.system: no");
            """, reader);
        Assert.True(code is null, code + ": " + message);
        Assert.Equal("true\ntrue\nlisted 1\nfalse\nfalse std.system: no\n", output);
        Assert.Equal(["later processes\n", "later machine\n"], reader.Asked);
    }

    [Fact]
    public void WithoutAReaderEveryCallIsRefusedAndAvailableSaysSo()
    {
        foreach (bool registerOwn in new[] { true, false })
        {
            // (Registered by the test without a reader, or by std itself: both refuse.)
            (string output, string? code, string? message) = Run("""
                include std.system as system;

                print(system.available());
                print(system.processes().length);
                """, reader: null, registerOwn);
            Assert.Equal("false\n", output);
            Assert.Equal(SystemApi.RefusedCode, code);
            Assert.Contains("not granted the system", message);
        }
    }

    [Fact]
    public void AHostsRefusalIsTheFailuresMessageAndCanBeCaught()
    {
        FakeSystem refusing = new(Machine, refusal: "std.system: this page is not granted `system`");
        (string output, string? code, _) = Run("""
            include std.system as system;

            print(system.available());
            const none: List<Int> = [];
            try {
                system.memory([1], none);
            } catch (error: Error) {
                print("${error.code}: ${error.message}");
            }
            """, refusing);
        Assert.Null(code);
        Assert.Equal("false\nFLET3006: std.system: this page is not granted `system`\n", output);
        Assert.Equal(["available", "memory 1;"], refusing.Asked);

        FakeSystem throwing = new(Machine, throws: true);
        (output, code, string? message) = Run("""
            include std.system as system;

            print(system.available());
            system.clock();
            """, throwing);
        Assert.Equal("false\n", output);
        Assert.Equal(SystemApi.RefusedCode, code);
        Assert.Equal("std.system: the reader failed", message);
    }

    [Fact]
    public void AnAnswerOfAnotherShapeFailsAsJsonDecodingDoes()
    {
        Dictionary<string, string> wrong = new(Machine, StringComparer.Ordinal)
        {
            ["processes"] = """[{"pid":"one"}]""",
            ["clock"] = "not json",
        };
        (_, string? code, string? message) = Run("""
            include std.system as system;
            system.processes();
            """, new FakeSystem(wrong));
        Assert.Equal("FLET2010", code);
        Assert.Contains("$[0].pid", message);
        (_, code, _) = Run("""
            include std.system as system;
            system.clock();
            """, new FakeSystem(wrong));
        Assert.NotNull(code);
    }

    [Fact]
    public void TheWebBuildsModuleHasNoReaderAndNeverAsksOne()
    {
        string web = StandardSystemModule.TextFor(FletBuildTarget.Web);
        Assert.DoesNotContain(SystemApi.NativeHostModule, web);
        Assert.Contains("throw Error(\"FLET3006\"", web);
        Assert.Contains("export fun available(): Bool { return false; }", web);
        string native = StandardSystemModule.TextFor(FletBuildTarget.Native);
        Assert.StartsWith("include nativesystem as host;", native);
        // The verbs it asks are the host's reading ones (at once, or `later` on the host's thread) and its own settings:
        // none starts, stops or signals.
        string[] asked = System.Text.RegularExpressions.Regex.Matches(native, "ask\\(\"([a-z.]+)\"")
            .Select(match => match.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(
        [
            "bridge", "clock", "counters", "environments", "footprints", "later", "machine", "memory", "processes", "running",
            "self", "settings.get", "settings.put", "stats"
        ], asked);
    }

    /// <summary>
    /// An application that uses std.system without requesting the capability is refused where it includes the module,
    /// not inside the module the compiler wrote; with the line it compiles.
    /// </summary>
    [Fact]
    public void WithoutTheCapabilityLineTheIncludeIsRefused()
    {
        const string source = "include std.system as system;\nprint(system.available());\n";
        FletHost host = CreateHost(TextWriter.Null, null);
        string entry = Entry("include std\nplatforms windows macos linux\n");
        File.WriteAllText(entry, source);
        Diagnostic refused = Assert.Single(FletCompilation.Create(source, entry).Compile(host).Diagnostics);
        Assert.Equal(("FLET4202", 1, 9), (refused.Code, refused.Position.Line, refused.Position.Column));
        Assert.Equal(entry, refused.FilePath);
        Assert.Contains("capability system", refused.Message, StringComparison.Ordinal);
        Assert.StartsWith("'std.system' uses", refused.Message, StringComparison.Ordinal);
        entry = Entry();
        Assert.True(FletCompilation.Create(source, entry).Compile(host).IsSuccess);
    }

    /// <summary>A host without std.json offers no std.system: the include is refused where it is written.</summary>
    [Fact]
    public void AHostWithoutJsonOffersNoSystemModule()
    {
        const string source = "include std.system as system;\nprint(system.available());\n";
        FletHost host = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        string entry = Entry();
        File.WriteAllText(entry, source);
        FletCompilationResult result = FletCompilation.Create(source, entry).Compile(host);
        Assert.False(result.IsSuccess);
        // (The include, where it is written; the manifest's line then reaches nothing, FLET4203. Nothing inside the
        // module the compiler would have written.)
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.FilePath == entry && diagnostic.Position.Line == 1);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.FilePath is { } path && path.StartsWith("<generated", StringComparison.Ordinal));
    }

    [Fact]
    public void TheModuleStandsForTheSystemCapability()
    {
        Assert.Equal("system", new NativeSystemModule().Info.Capability);
        Assert.Contains("system", Froglet.ProjectSystem.FletCapabilities.All);
        Assert.True(Froglet.ProjectSystem.FletDeviceCapabilities.IsDeviceCapability("system"));
    }
}
