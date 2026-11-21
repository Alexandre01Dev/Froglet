using System.Text;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Http;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The promise of <c>frog new</c>: every template with code compiles without a diagnostic, runs, and passes its own
/// tests exactly as generated; the pack, which has no code, loads without a diagnostic and waits for its packages.
/// </summary>
public sealed class FrogTemplateTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-templates-" + Guid.NewGuid().ToString("N"));

    public FrogTemplateTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    /// <summary>The templates with code; the pack has its own tests below.</summary>
    public static TheoryData<FrogTemplateKind> Kinds => new(Enum.GetValues<FrogTemplateKind>().Where(kind => kind != FrogTemplateKind.Pack));

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryTemplatePassesItsOwnTestsWithoutADiagnostic(FrogTemplateKind kind)
    {
        string project = Scaffold(kind);

        string test = Assert.Single(FrogTestRunner.Discover(project));
        FrogCapturedOutput output = new();
        using HttpFletModule http = new(new FletEventLoop()) { PortOverride = 0 };
        FrogTestFileResult result = FrogTestRunner.RunFile(test, CreateHost(output, http), output);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.Skipped);
        Assert.NotEmpty(result.Cases);
        Assert.All(result.Cases, test => Assert.True(test.Passed, test.Name + ": " + test.Error));
        Assert.All(result.Cases, test => Assert.NotNull(test.Name));
    }

    [Theory]
    [InlineData(FrogTemplateKind.App, "Hello, world!\n")]
    [InlineData(FrogTemplateKind.Lib, "Hello, frog!\n")]
    [InlineData(FrogTemplateKind.Game, "Well done: the frog ate every fly!\n")]
    public void TheEntryFileRunsOnTheVm(FrogTemplateKind kind, string expectedEnd)
    {
        string project = Scaffold(kind);
        StringWriter output = new() { NewLine = "\n" };
        using HttpFletModule http = new(new FletEventLoop());
        FletHost host = CreateHost(output, http);
        string entry = Path.Combine(project, "main.flet");

        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.Empty(compilation.Diagnostics);
        using FletVirtualMachine machine = new(compilation.Module!, host);
        FletExecutionResult result = machine.Execute();

        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.EndsWith(expectedEnd, Printed(output));
    }

    [Fact]
    public void TheGameDrawsOneLinePerFrame()
    {
        string project = Scaffold(FrogTemplateKind.Game);
        StringWriter output = new() { NewLine = "\n" };
        using HttpFletModule http = new(new FletEventLoop());
        FletHost host = CreateHost(output, http);
        string entry = Path.Combine(project, "main.flet");
        using FletVirtualMachine machine = new(FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host).Module!, host);

        Assert.True(machine.Execute().IsSuccess);

        string[] lines = Printed(output).TrimEnd('\n').Split('\n');
        Assert.Equal(17, lines.Length);
        Assert.Equal("~@~*~~~~*~~~~*~~   score 0", lines[0]);
        Assert.EndsWith("score 3", lines[15]);
    }

    [Fact]
    public async Task TheWebTemplateServesItsPagesAndItsApi()
    {
        string project = Scaffold(FrogTemplateKind.Web);
        StringWriter output = new() { NewLine = "\n" };
        FletEventLoop loop = new();
        using HttpFletModule http = new(loop) { PortOverride = 0 };
        FletHost host = CreateHost(output, http);
        string entry = Path.Combine(project, "main.flet");
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        using FletVirtualMachine machine = new(compilation.Module!, host);
        http.AttachRuntime(machine);

        Assert.True(machine.Execute().IsSuccess);
        Assert.True(http.IsServing);
        int port = http.Endpoints.Single().Port;
        Assert.Equal($"The site is up: http://127.0.0.1:{port}\n", Printed(output));

        Task<(string Home, string Hello, string Health)> requests = Task.Run(async () =>
        {
            using HttpClient client = new(new SocketsHttpHandler { UseProxy = false })
            {
                BaseAddress = new Uri($"http://127.0.0.1:{port}"),
                Timeout = TimeSpan.FromSeconds(30)
            };
            return (await client.GetStringAsync("/"), await client.GetStringAsync("/hello/%3Ci%3EAda"),
                await client.GetStringAsync("/api/health"));
        });
        _ = requests.ContinueWith(_ => loop.Wake(), TaskScheduler.Default);
        Assert.True(loop.RunUntil(() => requests.IsCompleted, TimeSpan.FromSeconds(30)));
        (string home, string hello, string health) = await requests;
        http.StopAll();

        Assert.Contains("<h1>Hello from Froglet</h1>", home);
        Assert.Contains("<h1>Hello, &lt;i&gt;Ada!</h1>", hello);
        Assert.Equal("{\"status\":\"ok\"}", health);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void TheManifestLoadsAndNamesThePackage(FrogTemplateKind kind)
    {
        FrogProject project = FrogProject.LoadExact(Scaffold(kind));

        Assert.Equal("demo", project.Package.Name);
        Assert.Equal("0.1.0", project.Package.Version?.ToString());
        Assert.Empty(project.Manifest.Dependencies);
        if (kind == FrogTemplateKind.Lib)
            Assert.Null(project.Manifest.Startup);
        else
            Assert.Equal("main.flet", project.Manifest.Startup?.FilePath);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryFileHasLfLineEndingsAFinalNewlineAndADescription(FrogTemplateKind kind)
    {
        IReadOnlyList<FrogTemplateFile> files = FrogTemplates.Files(kind, "demo");

        Assert.Contains(files, file => file.Path == FletProjectManifest.DefaultFileName);
        Assert.Contains(files, file => file.Path == "main.flet");
        Assert.Contains(files, file => file.Path == "README.md");
        Assert.Contains(files, file => file.Path == ".gitignore");
        Assert.Contains(files, file => FrogTestRunner.IsTestFile(file.Path));
        Assert.Equal(files.Count, files.Select(file => file.Path).Distinct().Count());
        Assert.All(files, file =>
        {
            Assert.DoesNotContain('\r', file.Content);
            Assert.EndsWith("\n", file.Content);
            Assert.False(file.Content.EndsWith("\n\n", StringComparison.Ordinal), file.Path);
            Assert.False(string.IsNullOrWhiteSpace(file.Description));
        });
    }

    [Fact]
    public void ATemplateFileKeepsLfEndingsWhateverTheCheckoutGaveItsLiteral()
    {
        // The templates are raw string literals, which take the checkout's line endings: CRLF on Windows under
        // core.autocrlf. frog new must write LF there too (the test above only sees CRLF on such a checkout).
        FrogTemplateFile file = new("main.flet", "print(\"a\");\r\nprint(\"b\");\r\n", "the entry file");
        FrogTemplateFile changed = file with { Content = "print(\"c\");\r\n" };

        Assert.Equal("print(\"a\");\nprint(\"b\");\n", file.Content);
        Assert.Equal("print(\"c\");\n", changed.Content);
        Assert.Equal(file, new FrogTemplateFile("main.flet", "print(\"a\");\nprint(\"b\");\n", "the entry file"));
    }

    [Fact]
    public void TheLibraryTemplateIsNamedAfterThePackage()
    {
        IReadOnlyList<FrogTemplateFile> files = FrogTemplates.Files(FrogTemplateKind.Lib, "text");

        Assert.Contains(files, file => file.Path == "text.flet" && file.Content.Contains("export fun greet"));
        Assert.Contains(files, file => file.Path == "text_test.flet" && file.Content.Contains("import text.{greet};"));
    }

    [Fact]
    public void ThePackTemplateIsAnEmptyPackThatLoadsWithoutADiagnostic()
    {
        IReadOnlyList<FrogTemplateFile> files = FrogTemplates.Files(FrogTemplateKind.Pack, "demo");
        Assert.Equal([FletProjectManifest.DefaultFileName, "README.md", ".gitignore"], files.Select(file => file.Path));
        Assert.All(files, file =>
        {
            Assert.DoesNotContain('\r', file.Content);
            Assert.EndsWith("\n", file.Content);
            Assert.False(file.Content.EndsWith("\n\n", StringComparison.Ordinal), file.Path);
            Assert.False(string.IsNullOrWhiteSpace(file.Description));
        });

        string directory = Scaffold(FrogTemplateKind.Pack);
        FletProjectManifestResult parsed = FletProjectManifest.Parse(File.ReadAllText(Path.Combine(directory, FletProjectManifest.DefaultFileName)));
        Assert.Empty(parsed.Diagnostics);
        FrogProject project = FrogProject.LoadExact(directory);
        Assert.True(project.Package.IsPack);
        Assert.Equal("demo", project.Package.Name);
        Assert.Equal("0.1.0", project.Package.Version?.ToString());
        Assert.Equal("MIT", project.Package.License);
        Assert.Empty(project.Manifest.Dependencies);
        Assert.Null(project.Manifest.Startup);
        Assert.Empty(FrogTestRunner.Discover(directory));
    }

    [Fact]
    public void ThePackTemplateIsFilledByFrogAddAndNotPublishedEmpty()
    {
        string directory = Scaffold(FrogTemplateKind.Pack);
        string manifest = Path.Combine(directory, FletProjectManifest.DefaultFileName);
        FrogProject empty = FrogProject.LoadExact(directory);
        FrogPackageException refusal = Assert.Throws<FrogPackageException>(() => FrogPublishRules.Validate(empty.Package, [FletProjectManifest.DefaultFileName]));
        Assert.Equal("'demo' is a pack that brings no package yet.", refusal.Message);
        Assert.Contains("frog add <owner.name>", refusal.Hint);

        // frog add writes the member in the template's packages { }, its comments kept.
        File.WriteAllText(manifest, FrogManifestEditor.SetDependency(File.ReadAllText(manifest), "frogengine.gpu", "^0.3.0"));
        string written = File.ReadAllText(manifest);
        Assert.Contains("packages {", written);
        Assert.DoesNotContain("dependencies", written);
        Assert.Contains("// The packages it brings", written);
        FrogProject filled = FrogProject.LoadExact(directory);
        Assert.Equal("frogengine.gpu", Assert.Single(filled.Manifest.Dependencies).Name);
        FrogPublishRules.Validate(filled.Package, [FletProjectManifest.DefaultFileName, "README.md"]);
    }

    [Fact]
    public void ThePackManifestHasNoProjectSettings()
    {
        string text = FrogTemplates.PackManifest("frogengine.gamekit", "Games, together", license: null).Content;
        Assert.StartsWith("// ", text);
        Assert.Contains("\npack frogengine.gamekit {\n", text);
        Assert.Contains("description = \"Games, together\"", text);
        Assert.DoesNotContain(text.Split('\n'), line => line.Contains("license", StringComparison.Ordinal) && !line.TrimStart().StartsWith("//", StringComparison.Ordinal));
        foreach (string setting in new[] { "include", "startup", "dependencies", "forbid" })
            Assert.DoesNotContain(setting, text);
        FletProjectManifestResult parsed = FletProjectManifest.Parse(text);
        Assert.Empty(parsed.Diagnostics);
        Assert.Null(parsed.Manifest!.Package.License);
        // frog init has no folder of code to adopt as a pack: its manifest is the template's.
        Assert.Equal(FrogTemplates.Files(FrogTemplateKind.Pack, "demo")[0], FrogTemplates.Manifest(FrogTemplateKind.Pack, "demo", startup: true));
    }

    [Theory]
    [InlineData("app", FrogTemplateKind.App)]
    [InlineData("LIB", FrogTemplateKind.Lib)]
    [InlineData("Game", FrogTemplateKind.Game)]
    [InlineData(" web ", FrogTemplateKind.Web)]
    [InlineData("pack", FrogTemplateKind.Pack)]
    public void TemplateNamesParse(string name, FrogTemplateKind expected)
    {
        Assert.True(FrogTemplates.TryParse(name, out FrogTemplateKind kind));
        Assert.Equal(expected, kind);
        Assert.Contains(FrogTemplates.NameOf(kind), FrogTemplates.Names);
    }

    [Fact]
    public void UnknownTemplatesAndInvalidNamesAreRefused()
    {
        Assert.False(FrogTemplates.TryParse("console", out _));
        Assert.Throws<ArgumentException>(() => FrogTemplates.Files(FrogTemplateKind.App, "My Game"));
    }

    private string Scaffold(FrogTemplateKind kind)
    {
        string directory = Path.Combine(_root, FrogTemplates.NameOf(kind), "demo");
        foreach (FrogTemplateFile file in FrogTemplates.Files(kind, "demo"))
        {
            string path = Path.Combine(directory, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file.Content, new UTF8Encoding(false));
        }
        return directory;
    }

    /// <summary>What a program printed, with LF line endings: <c>print</c> ends a line with the platform's newline.</summary>
    private static string Printed(StringWriter output) => output.ToString().ReplaceLineEndings("\n");

    private static FletHost CreateHost(TextWriter output, HttpFletModule http) => new FletHostBuilder()
        .AddStandardLoweringHandlers()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddModule(http)
        .Build();
}
