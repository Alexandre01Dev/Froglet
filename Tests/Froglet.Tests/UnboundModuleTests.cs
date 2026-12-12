using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Unbound;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// std.unbound on the virtual machine: each function asks the host's runner one verb and passes its JSON answer
/// through as text; without a runner, or when it refuses, every call fails with FLET3006 and the reason. It stands for
/// the <c>process</c> capability; a web build has no runner.
/// </summary>
public sealed class UnboundModuleTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("froglet-unbound-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Entry(string manifest = "include std\nplatforms desktop\ncapability process\n")
    {
        File.WriteAllText(Path.Combine(_root, "froglet.fletproj"), manifest);
        return Path.Combine(_root, "main.flet");
    }

    private sealed class FakeRunner(string? refusal = null) : IFletUnboundHost
    {
        public List<string> Asked { get; } = [];

        public bool TryAsk(string verb, string argument, out string answer)
        {
            Asked.Add(argument.Length == 0 ? verb : verb + " " + argument);
            if (refusal is not null)
            {
                answer = refusal;
                return false;
            }
            answer = verb switch
            {
                "available" => "true",
                "probe" => """{"kind":"asar","path":"C:\\app\\resources\\app.asar","resources":"C:\\app\\resources","files":3,"bytes":12}""",
                "start" => """{"ok":true}""",
                "poll" => """[{"type":"unbound-exit","id":7,"code":0,"signal":null,"stopped":true}]""",
                "stop" => "ok",
                _ => "?"
            };
            return true;
        }
    }

    private static FletHost CreateHost(TextWriter output, IFletUnboundHost? runner, bool registerOwn = true)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(output), exposeGlobally: true);
        if (registerOwn)
            builder.AddModule(new NativeUnboundModule(runner));
        return builder.Build();
    }

    private (string Output, string? Code, string? Message) Run(string source, IFletUnboundHost? runner, bool registerOwn = true)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output, runner, registerOwn);
        string entry = Entry();
        File.WriteAllText(entry, source);
        FletCompilationResult compilation = FletCompilation.Create(source, entry).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        return (output.ToString().ReplaceLineEndings("\n"), result.Error?.Code, result.Error?.Message);
    }

    [Fact]
    public void EveryFunctionAsksItsVerbAndPassesTheAnswerThrough()
    {
        FakeRunner runner = new();
        (string output, string? code, string? message) = Run("""
            include std.unbound as unbound;

            print(unbound.available());
            print(unbound.probe("C:\\app"));
            print(unbound.start("{\"id\":7}"));
            print(unbound.poll());
            unbound.stop(7);
            """, runner);
        Assert.Null(code ?? message);
        Assert.Equal("""
            true
            {"kind":"asar","path":"C:\\app\\resources\\app.asar","resources":"C:\\app\\resources","files":3,"bytes":12}
            {"ok":true}
            [{"type":"unbound-exit","id":7,"code":0,"signal":null,"stopped":true}]
            """.ReplaceLineEndings("\n") + "\n", output);
        Assert.Equal(["available", "probe C:\\app", "start {\"id\":7}", "poll", "stop 7"], runner.Asked);
    }

    [Fact]
    public void WithoutARunnerOrWhenRefusedEveryCallFailsWithTheReason()
    {
        foreach (bool registerOwn in new[] { true, false })
        {
            (string output, string? code, string? message) = Run("""
                include std.unbound as unbound;

                print(unbound.available());
                unbound.poll();
                """, runner: null, registerOwn);
            Assert.Equal("false\n", output);
            Assert.Equal(UnboundApi.RefusedCode, code);
            Assert.Contains("not granted `unbound`", message);
        }
        FakeRunner refusing = new("std.unbound: this app is not granted `unbound`.");
        (string said, string? failed, _) = Run("""
            include std.unbound as unbound;

            try {
                unbound.start("{}");
            } catch (error: Error) {
                print("${error.code}: ${error.message}");
            }
            """, refusing);
        Assert.Null(failed);
        Assert.Equal("FLET3006: std.unbound: this app is not granted `unbound`.\n", said);
    }

    [Fact]
    public void TheWebBuildsModuleNeverAsksAHost()
    {
        string web = StandardUnboundModule.TextFor(FletBuildTarget.Web);
        Assert.DoesNotContain(UnboundApi.NativeHostModule, web);
        Assert.Contains("throw Error(\"FLET3006\"", web);
        Assert.Contains("return false;", web);
        string native = StandardUnboundModule.TextFor(FletBuildTarget.Native);
        Assert.StartsWith("include nativeunbound as host;", native);
        string[] asked = System.Text.RegularExpressions.Regex.Matches(native, "ask\\(\"([a-z.-]+)\"")
            .Select(match => match.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["poll", "probe", "start", "stop"], asked);
        foreach (string signature in (string[])[
                     "export fun available(): Bool", "export fun probe(bundle: String): String",
                     "export fun start(request: String): String", "export fun poll(): String", "export fun stop(id: Int)"])
        {
            Assert.Contains(signature, native);
            Assert.Contains(signature, web);
        }
    }

    /// <summary>std.unbound starts programs: an application without <c>capability process</c> is refused at its include.</summary>
    [Fact]
    public void WithoutTheProcessCapabilityLineTheIncludeIsRefused()
    {
        const string source = "include std.unbound as unbound;\nprint(unbound.available());\n";
        FletHost host = CreateHost(TextWriter.Null, null);
        string entry = Entry("include std\nplatforms desktop\n");
        File.WriteAllText(entry, source);
        Diagnostic refused = Assert.Single(FletCompilation.Create(source, entry).Compile(host).Diagnostics);
        Assert.Equal(("FLET4202", 1, 9), (refused.Code, refused.Position.Line, refused.Position.Column));
        Assert.Contains("capability process", refused.Message, StringComparison.Ordinal);
        entry = Entry();
        Assert.True(FletCompilation.Create(source, entry).Compile(host).IsSuccess);
        Assert.Equal("process", new NativeUnboundModule().Info.Capability);
    }
}
