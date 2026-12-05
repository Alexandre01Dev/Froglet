using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.ProjectSystem.SystemFiles;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Process;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>std.process</c> (FROGLET_SPEC.md §15.4.8): the system's programs, behind the <c>process</c> capability. It is
/// security-relevant (rule 6b of the status board): no shell reads its arguments, a program's time and output are
/// bounded, and code reaches it only when the application requests the capability, or a package declares it and
/// is granted it. The programs used here (<c>sh</c>, <c>printf</c>, <c>sleep</c>) are POSIX; on Windows the tests
/// that start one return early.
/// </summary>
public sealed class PlatformProcessTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("froglet-process").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private (FletCompilationResult Result, string Output, FletExecutionResult? Run) RunProgram(
        string source,
        string manifest = "include std\nplatforms linux\ncapability process\n",
        FletProcessOptions? options = null)
    {
        File.WriteAllText(Path.Combine(_root, $"{FletProjectManifest.DefaultFileName}"), manifest);
        string entry = Path.Combine(_root, "main.flet");
        File.WriteAllText(entry, source);
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .ForPlatform("linux")
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new StandardProcessModule(options))
            .Build();
        FletCompilationResult result = FletCompilation.Create(source, entry).Compile(host);
        if (!result.IsSuccess)
            return (result, string.Empty, null);
        using FletVirtualMachine vm = new(result.Module!, host);
        FletExecutionResult run = vm.Execute();
        return (result, output.ToString().ReplaceLineEndings("\n"), run);
    }

    [Fact]
    public void Run_GivesTheExitCode_AndOutputWhatTheProgramPrinted()
    {
        if (OperatingSystem.IsWindows())
            return;
        (FletCompilationResult result, string output, FletExecutionResult? run) = RunProgram("""
            include std.process as process;
            print(process.run("sh", ["-c", "exit 3"]))
            print(process.output("printf", ["%s|%s", "a", "b"]))
            """);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        Assert.True(run!.Value.IsSuccess, run!.Value.Error?.ToString());
        Assert.Equal("3\na|b\n", output);
    }

    [Fact]
    public void Arguments_ReachTheProgramAsTheyAre_NoShellReadsThem()
    {
        if (OperatingSystem.IsWindows())
            return;
        (_, string output, FletExecutionResult? run) = RunProgram("""
            include std.process as process;
            print(process.output("printf", ["%s", "a; echo injected $(id) `id` > /tmp/x"]))
            """);
        Assert.True(run!.Value.IsSuccess, run!.Value.Error?.ToString());
        Assert.Equal("a; echo injected $(id) `id` > /tmp/x\n", output);
    }

    [Theory]
    [InlineData("print(process.output(\"sh\", [\"-c\", \"echo broken >&2; exit 2\"]))", "exited with code 2: broken")]
    [InlineData("print(process.run(\"no-such-program-froglet\"))", "cannot be started")]
    [InlineData("print(process.run(\"sleep\", [\"5\"]))", "ran longer than")]
    [InlineData("print(process.run(\"sh\", [\"-c\", \"yes | head -c 100000\"]))", "printed more than")]
    public void AProgramThatFailsOrPassesItsBounds_IsFLET3005(string line, string message)
    {
        if (OperatingSystem.IsWindows())
            return;
        (_, _, FletExecutionResult? run) = RunProgram("include std.process as process;\n" + line + "\n",
            options: new FletProcessOptions { Timeout = TimeSpan.FromMilliseconds(500), MaxOutputBytes = 4096 });
        Assert.False(run!.Value.IsSuccess);
        Assert.Equal("FLET3005", run!.Value.Error!.Code);
        Assert.Contains(message, run!.Value.Error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An empty program is refused before anything starts. (A NUL character, refused the same way, cannot be written
    /// in Froglet source; the guard is for hosts that pass strings of their own.)
    /// </summary>
    [Fact]
    public void AnEmptyProgram_IsRefusedBeforeAnythingStarts()
    {
        (_, _, FletExecutionResult? run) = RunProgram("include std.process as process;\nprocess.run(\"\")\n");
        Assert.False(run!.Value.IsSuccess);
        Assert.Equal("FLET3002", run!.Value.Error!.Code);
    }

    [Fact]
    public void WithoutTheCapabilityLine_TheUseIsRefused()
    {
        (FletCompilationResult result, _, _) = RunProgram(
            "include std.process as process;\nprocess.run(\"true\")\n", manifest: "include std\nplatforms linux\n");
        Diagnostic refused = Assert.Single(result.Diagnostics);
        Assert.Equal(("FLET4202", 1, 9), (refused.Code, refused.Position.Line, refused.Position.Column));
        Assert.Contains("capability process", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AUseByAnyAliasOnASystemWithoutTheModule_IsFLET4123()
    {
        File.WriteAllText(Path.Combine(_root, $"{FletProjectManifest.DefaultFileName}"), "include std\nplatforms mobile\ncapability process\n");
        string entry = Path.Combine(_root, "main.flet");
        const string source = "include std.process as sys;\nsys.run(\"true\")\n";
        File.WriteAllText(entry, source);
        FletHost host = new FletHostBuilder()
            .ForPlatform("android")
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new StandardProcessModule())
            .Build();
        Diagnostic absent = Assert.Single(FletCompilation.Create(source, entry).Compile(host).Diagnostics);
        Assert.Equal(("FLET4123", 2, 1), (absent.Code, absent.Position.Line, absent.Position.Column));
        Assert.Equal(["ios"], absent.Platforms);
    }

    [Fact]
    public void TheModuleExistsOnTheSystemsThatStartPrograms()
    {
        FletModuleInfo info = new StandardProcessModule().Info;
        Assert.Equal("windows, macos, linux, android", info.AvailableOn.ToString());
        Assert.Equal("process", info.Capability);
        Assert.True(FletCapabilities.IsKnown("process"));
        Assert.Equal(1, FletCapabilities.All.Count(name => name == "process"));
    }

    [Fact]
    public void AFlatpakTalksToTheHostToStartItsPrograms()
    {
        string manifestPath = Path.Combine(_root, $"{FletProjectManifest.DefaultFileName}");
        const string text = "name tool\nversion 1.0.0\napp id com.example.tool\nplatforms linux\nlinux package flatpak\ncapability process\n";
        File.WriteAllText(manifestPath, text);
        FletProjectManifestResult manifest = FletProjectManifest.Parse(text, manifestPath);
        Assert.True(manifest.IsSuccess, string.Join("; ", manifest.Diagnostics));
        FletSystemFilesResult files = FletSystemFiles.Generate(manifest.Manifest!, "linux", _root);
        Assert.Contains("--talk-name=org.freedesktop.Flatpak",
            files.Files.Single(file => file.Path.EndsWith(".yml", StringComparison.Ordinal)).Content);
    }

    [Fact]
    public void AHostRefusesAModuleWhosePlatformsAreNotNames()
    {
        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() =>
            new FletHostBuilder().AddModule(new NamedModule("phone")).Build());
        Assert.Contains("'phone'", refused.Message, StringComparison.Ordinal);
        Assert.NotNull(new FletHostBuilder().AddModule(new NamedModule("mobile, apple")).Build());
    }

    private sealed class NamedModule(string platforms) : IFletModule
    {
        public FletModuleInfo Info { get; } = new("named", new Version(1, 0), FletApiVersion.V1, Platforms: platforms);

        public void Register(FletModuleBuilder module)
        {
        }
    }
}
