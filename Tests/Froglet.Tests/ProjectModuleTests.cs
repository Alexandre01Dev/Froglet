using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Projects;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// std.project on the virtual machine: each function asks the host's runner one verb and decodes its JSON answer into
/// the module's records; without a runner, or when it refuses, every call fails with FLET3006 and the reason. It stands
/// for the <c>process</c> capability; a web build has no runner.
/// </summary>
public sealed class ProjectModuleTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("froglet-project-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Entry(string manifest = "include std\nplatforms desktop\ncapability process\n")
    {
        File.WriteAllText(Path.Combine(_root, "froglet.fletproj"), manifest);
        return Path.Combine(_root, "main.flet");
    }

    private sealed class FakeRunner(string? refusal = null) : IFletProjectHost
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
                "context" => """{"mode":"new","directory":"C:\\work","folder":"","name":"ada.weather"}""",
                "close" => "true",
                _ => "{\"exit\":0,\"output\":\"{\\\"verb\\\":\\\"" + verb + "\\\"}\",\"error\":\"\"}"
            };
            return true;
        }
    }

    private static FletHost CreateHost(TextWriter output, IFletProjectHost? runner, bool registerOwn = true)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule());
        if (registerOwn)
            builder.AddModule(new NativeProjectModule(runner));
        return builder.Build();
    }

    private (string Output, string? Code, string? Message) Run(string source, IFletProjectHost? runner, bool registerOwn = true)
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
    public void EveryFunctionAsksItsVerbAndDecodesTheAnswer()
    {
        FakeRunner runner = new();
        (string output, string? code, string? message) = Run("""
            include std.project as project;

            print(project.available());
            const c = project.context();
            print("${c.mode} ${c.directory} [${c.folder}] ${c.name}");
            print(project.schema().output);
            print(project.settings().output);
            const applied = project.apply("[]");
            print("${applied.exit} ${applied.output} [${applied.error}]");
            print(project.create("{\"name\":\"ada.weather\"}").output);
            project.close();
            """, runner);
        Assert.Null(code ?? message);
        Assert.Equal("""
            true
            new C:\work [] ada.weather
            {"verb":"schema"}
            {"verb":"settings"}
            0 {"verb":"apply"} []
            {"verb":"create"}
            """.ReplaceLineEndings("\n") + "\n", output);
        Assert.Equal(["available", "context", "schema", "settings", "apply []", "create {\"name\":\"ada.weather\"}", "close"], runner.Asked);
    }

    [Fact]
    public void WithoutARunnerOrWhenRefusedEveryCallFailsWithTheReason()
    {
        foreach (bool registerOwn in new[] { true, false })
        {
            (string output, string? code, string? message) = Run("""
                include std.project as project;

                print(project.available());
                project.schema();
                """, runner: null, registerOwn);
            Assert.Equal("false\n", output);
            Assert.Equal(ProjectApi.RefusedCode, code);
            Assert.Contains("not granted `project`", message);
        }
        FakeRunner refusing = new("std.project: `frog new --from-json` is for a window opened by frog new --gui.");
        (string said, string? failed, _) = Run("""
            include std.project as project;

            try {
                project.create("{}");
            } catch (error: Error) {
                print("${error.code}: ${error.message}");
            }
            """, refusing);
        Assert.Null(failed);
        Assert.Equal("FLET3006: std.project: `frog new --from-json` is for a window opened by frog new --gui.\n", said);
    }

    [Fact]
    public void TheWebBuildsModuleNeverAsksAHost()
    {
        string web = StandardProjectModule.TextFor(FletBuildTarget.Web);
        Assert.DoesNotContain(ProjectApi.NativeHostModule, web);
        Assert.Contains("throw Error(\"FLET3006\"", web);
        string native = StandardProjectModule.TextFor(FletBuildTarget.Native);
        Assert.StartsWith("include nativeproject as host;", native);
        string[] asked = System.Text.RegularExpressions.Regex.Matches(native, "ask\\(\"([a-z.-]+)\"")
            .Select(match => match.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.Equal([
            "apply",
            "catalog",
            "close",
            "context",
            "create",
            "extensions-disable",
            "extensions-enable",
            "extensions-inspect",
            "extensions-install",
            "extensions-list",
            "extensions-remove",
            "extensions-search",
            "extensions-update",
            "extensions-update-check",
            "ides",
            "library-add",
            "library-info",
            "library-search",
            "open-ide",
            "open-url",
            "pick-extension",
            "pick-folder",
            "schema",
            "settings"
        ], asked);
    }

    /// <summary>std.project starts a program: an application without <c>capability process</c> is refused at its include.</summary>
    [Fact]
    public void WithoutTheProcessCapabilityLineTheIncludeIsRefused()
    {
        const string source = "include std.project as project;\nprint(project.available());\n";
        FletHost host = CreateHost(TextWriter.Null, null);
        string entry = Entry("include std\nplatforms desktop\n");
        File.WriteAllText(entry, source);
        Diagnostic refused = Assert.Single(FletCompilation.Create(source, entry).Compile(host).Diagnostics);
        Assert.Equal(("FLET4202", 1, 9), (refused.Code, refused.Position.Line, refused.Position.Column));
        Assert.Contains("capability process", refused.Message, StringComparison.Ordinal);
        entry = Entry();
        Assert.True(FletCompilation.Create(source, entry).Compile(host).IsSuccess);
        Assert.Equal("process", new NativeProjectModule().Info.Capability);
    }
}
