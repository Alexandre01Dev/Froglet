using System.Text;
using System.Text.Json;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A package's public surface (FROGLET_SPEC.md §15, §15.1.2): <c>internal</c> declarations, exported to the package's
/// own modules only (FLET1311), and the manifest's <c>api { modules = [...] }</c>, the modules its dependents may import
/// (FLET1312, FLET1531). A published package is installed into a project and compiled as a user compiles it.
/// </summary>
public sealed class PackageApiSurfaceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-api-surface-" + Guid.NewGuid().ToString("N"));

    public PackageApiSurfaceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // ───────────────────────────── syntax ─────────────────────────────

    [Fact]
    public void InternalIsAContextualWordBeforeAModuleLevelDeclaration()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            internal fun f(): Int { return 1; }
            internal class C {}
            internal interface I {}
            internal const K = 3;
            internal record R { x: Int }
            internal enum E { A, B }
            export fun g(): Int { return 2; }
            var internal = 1;
            internal = internal + 1;
            fun h(): Int { var internal = 2; internal = internal + 1; return internal; }
            """, "main.flet");

        List<ExportDeclarationSyntax> exports = tree.Root.Statements.OfType<ExportDeclarationSyntax>().ToList();
        Assert.Equal([true, true, true, true, true, true, false], exports.Select(export => export.IsInternal));
        Assert.Contains(tree.Root.Statements, statement => statement is VariableDeclarationSyntax { Identifier.Text: "internal" });
        Assert.Empty(tree.Diagnostics);
    }

    [Fact]
    public void InternalAndExportCompileToTheSameBytecode()
    {
        // Every backend (VM, typed IL, C, web, CCMEL, FletVm) runs the module the compiler emits: the same module for
        // internal and export is the same behaviour on all of them.
        string Program(string word) => $$"""
            {{word}} const LIMIT = 3;
            {{word}} interface Shape { fun area(): Int; }
            {{word}} class Square : Shape {
                var side: Int = 2;
                fun area(): Int { return this.side * this.side; }
            }
            {{word}} fun total(shapes: List<Shape>): Int {
                var sum = 0;
                for (shape in shapes) { sum = sum + shape.area(); }
                return sum;
            }
            List<Shape> shapes = [Square(), Square()];
            print(str(total(shapes) + LIMIT));
            """;

        FletHost host = StandardHost(TextWriter.Null);
        byte[] exported = Stripped(Program("export"), host);
        byte[] internalModule = Stripped(Program("internal"), host);

        Assert.Equal(exported, internalModule);
    }

    [Fact]
    public void AnInternalFunctionIsNotExportedToC()
    {
        FletCLibraryExports exports = FletCLibraryExports.FromSyntax(SyntaxTree.Parse("""
            export fun area(side: Int): Int { return side * side; }
            internal fun helper(side: Int): Int { return side + 1; }
            """, "shapes.flet"));

        Assert.Equal(["area"], exports.Functions.Select(function => function.Name));
    }

    // ───────────────────────────── project.pad ─────────────────────────────

    [Theory]
    [InlineData("project weather {\n    api { modules = [\"weather\", \"weather.model\"] }\n}\n")]
    [InlineData("project weather {\n    api { modules = [weather, weather.model] }\n}\n")]
    [InlineData("name weather\napi modules weather weather.model\n")]
    public void TheApiBlockListsModulesRelativeToThePackage(string text)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text);

        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal(["", "model"], result.Manifest!.ApiModules);
    }

    [Fact]
    public void AnOwnedPackageNamesItsApiModulesWithOrWithoutItsOwner()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(
            "project ada.weather {\n    api { modules = [\"ada.weather\", \"weather.model\"] }\n}\n");

        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal(["", "model"], result.Manifest!.ApiModules);
    }

    [Theory]
    [InlineData("project weather {\n    api { modules = [\"other.model\"] }\n}\n", "not a module of package 'weather'")]
    [InlineData("project {\n    api { modules = [\"weather\"] }\n}\n", "Only a package")]
    [InlineData("project weather {\n    api { exports = [\"weather\"] }\n}\n", "Expected 'api { modules")]
    [InlineData("project weather {\n    api { modules = [\"weather.2d\"] }\n}\n", "is not a module name")]
    [InlineData("name weather\napi modules weather\napi modules weather.model\n", "already listed")]
    public void AWrongApiBlockIsRefused(string text, string message)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1531");
        Assert.Contains(message, diagnostic.Message);
    }

    [Fact]
    public void WithoutAnApiBlockEveryModuleIsImportable() =>
        Assert.Empty(FletProjectManifest.Parse("project weather {\n}\n").Manifest!.ApiModules);

    // ───────────────────────────── between packages ─────────────────────────────

    [Fact]
    public async Task ADependentUsesTheApiAndThePackageUsesItsOwnInternals()
    {
        string app = await InstalledApp("""
            import lobby.{open};
            import lobby.api.{Greeter};

            Greeter greeter = open();
            print(greeter.greet("frog"));
            print(greeter.greet("toad"));
            """, withApiBlock: true);

        (FletCompilationResult compilation, string output) = CompileAndRun(Path.Combine(app, "main.flet"));

        Assert.True(compilation.IsSuccess, Format(compilation));
        Assert.Equal("Hello, frog #1\nHello, toad #2\n", output.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("import lobby.core.{makeGreeter};\nprint(makeGreeter().greet(\"x\"));\n")]
    [InlineData("import lobby.core.{PREFIX};\nprint(PREFIX);\n")]
    [InlineData("import lobby.core.{FormalGreeter};\nprint(FormalGreeter().greet(\"x\"));\n")]
    public async Task AnInternalDeclarationOfAnotherPackageIsRefused(string main)
    {
        string app = await InstalledApp(main, withApiBlock: false);

        FletCompilationResult compilation = CompileAndRun(Path.Combine(app, "main.flet")).Compilation;

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1311", diagnostic.Code);
        Assert.Contains("internal to package 'lobby'", diagnostic.Message);
    }

    [Fact]
    public async Task AWildcardOrAnIncludeOfAnotherPackageLeavesItsInternalsOut()
    {
        string app = await InstalledApp("""
            import lobby.core.*;
            include lobby.core as core;
            print(core.whisperTwice("x"));
            print(makeGreeter);
            """, withApiBlock: false);

        FletCompilationResult compilation = CompileAndRun(Path.Combine(app, "main.flet")).Compilation;

        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1311");
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Message.Contains("makeGreeter"));
        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Message.Contains("whisperTwice"));
    }

    [Theory]
    [InlineData("import lobby.core.{whisperTwice};\nprint(whisperTwice(\"x\"));\n")]
    [InlineData("include lobby.core as core;\nprint(core.whisperTwice(\"x\"));\n")]
    public async Task AModuleOutsideThePackagesApiIsRefused(string main)
    {
        string app = await InstalledApp(main, withApiBlock: true);

        FletCompilationResult compilation = CompileAndRun(Path.Combine(app, "main.flet")).Compilation;

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1312", diagnostic.Code);
        Assert.Contains("lists lobby, lobby.api", diagnostic.Message);
    }

    [Fact]
    public void TheDocumentedApiLeavesOutInternalsAndModulesOutsideTheApi()
    {
        Dictionary<string, string> files = PackageFiles(withApiBlock: true)
            .ToDictionary(file => file.Path, file => file.Content);

        using JsonDocument api = JsonDocument.Parse(FrogDocModel.FromFiles(files).ToJson());

        Assert.Equal(["lobby", "lobby.api"],
            api.RootElement.GetProperty("modules").EnumerateArray().Select(module => module.GetProperty("name").GetString()));
        List<string?> items = api.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("name").GetString()).ToList();
        Assert.Contains("open", items);
        Assert.Contains("Greeter", items);
        Assert.DoesNotContain("makeGreeter", items);
        Assert.DoesNotContain("whisperTwice", items);
    }

    // ───────────────────────────── frog api diff ─────────────────────────────

    private static byte[] ApiJson(string version, string api, string core) =>
        FrogDocModel.FromFiles(new Dictionary<string, string>
        {
            [FletProjectManifest.DefaultFileName] = $"project lobby {{\n    version = \"{version}\"\n    api {{ modules = [\"lobby\"] }}\n}}\n",
            ["lobby.flet"] = api,
            ["lobby/core.flet"] = core,
        }).ToJson();

    private const string Api1 = """
        export interface Listener { fun onJoin(name: String); }
        export fun open(name: String): Int { return 1; }
        export fun close() {}
        """;

    [Fact]
    public void AnUnchangedApiNeedsAPatchWhateverTheImplementationDoes()
    {
        FrogApiDiff diff = FrogApiDiff.Compare(
            ApiJson("1.0.0", Api1, "internal fun helper(): Int { return 1; }\nexport fun other() {}\n"),
            ApiJson("1.0.1", Api1, "internal fun helper(x: Int): String { return \"\"; }\nexport fun renamed() {}\n"));

        Assert.Empty(diff.Changes);
        Assert.Equal(FrogApiBump.Patch, diff.Required);
        Assert.True(diff.VersionFits);
    }

    [Fact]
    public void RemovedChangedAndInterfaceMembersBreakAndAdditionsDoNot()
    {
        string api2 = """
            export interface Listener { fun onJoin(name: String); fun onLeave(name: String); }
            export fun open(name: String, port: Int): Int { return 1; }
            export fun greet(): String { return "hi"; }
            """;
        FrogApiDiff diff = FrogApiDiff.Compare(ApiJson("1.4.0", Api1, ""), ApiJson("1.5.0", api2, ""));

        Assert.Equal(
            [
                (FrogApiChangeKind.AddedToInterface, "lobby.Listener.onLeave"),
                (FrogApiChangeKind.Removed, "lobby.close"),
                (FrogApiChangeKind.Changed, "lobby.open"),
                (FrogApiChangeKind.Added, "lobby.greet"),
            ],
            diff.Changes.Select(change => (change.Kind, change.Name)));
        Assert.Equal(FrogApiBump.Major, diff.Required);
        Assert.Equal(FrogApiBump.Minor, diff.Actual);
        Assert.False(diff.VersionFits);
    }

    [Theory]
    [InlineData("1.0.0", "1.1.0", false, FrogApiBump.Minor)]
    [InlineData("0.3.2", "0.3.3", false, FrogApiBump.Patch)]
    [InlineData("0.3.2", "0.4.0", true, FrogApiBump.Minor)]
    [InlineData("2.0.0", "3.0.0", true, FrogApiBump.Major)]
    public void BelowOneTheMinorVersionIsTheBreakingOne(string before, string after, bool breaking, FrogApiBump required)
    {
        string api2 = breaking ? "export interface Listener { fun onJoin(name: String); }\nexport fun open(name: String): Int { return 1; }\n"
            : Api1 + "\nexport fun greet() {}\n";
        FrogApiDiff diff = FrogApiDiff.Compare(ApiJson(before, Api1, ""), ApiJson(after, api2, ""));

        Assert.Equal(breaking, diff.IsBreaking);
        Assert.Equal(required, diff.Required);
        Assert.True(diff.VersionFits);
    }

    [Fact]
    public void ARemovedApiModuleBreaks()
    {
        FrogApiDiff diff = FrogApiDiff.Compare(
            FrogDocModel.FromFiles(PackageFiles(withApiBlock: true).ToDictionary(file => file.Path, file => file.Content)).ToJson(),
            ApiJson("2.0.0", Api1, ""));

        Assert.Contains(diff.Changes, change => change is { Kind: FrogApiChangeKind.Removed, Name: "lobby.api" });
        Assert.True(diff.VersionFits);
    }

    [Fact]
    public void SomethingThatIsNotAnApiDescriptionIsRefused() =>
        Assert.Throws<FrogPackageException>(() => FrogApiDiff.Compare("{}"u8, "[1]"u8));

    // ───────────────────────────── helpers ─────────────────────────────

    private static (string Path, string Content)[] PackageFiles(bool withApiBlock) =>
    [
        (FletProjectManifest.DefaultFileName, "project lobby {\n    version = \"1.0.0\"\n    froglet = \"0.1\"\n    license = \"MIT\"\n" +
            (withApiBlock ? "    api { modules = [\"lobby\", \"lobby.api\"] }\n" : "") + "    include std\n}\n"),
        ("lobby.flet", """
            /// The package's entry: a dependent gets a Greeter, never the class behind it.
            import lobby.api.{Greeter};
            import lobby.core.{makeGreeter};

            export fun open(): Greeter {
                return makeGreeter();
            }
            """),
        ("lobby/api.flet", """
            export interface Greeter {
                fun greet(name: String): String;
            }
            """),
        ("lobby/core.flet", """
            import lobby.api.{Greeter};

            internal const PREFIX = "Hello, ";

            internal class FormalGreeter : Greeter {
                var count: Int = 0;

                fun greet(name: String): String {
                    this.count = this.count + 1;
                    return PREFIX + name + " #" + str(this.count);
                }
            }

            internal fun makeGreeter(): Greeter {
                return FormalGreeter();
            }

            export fun whisperTwice(text: String): String {
                return text + "... " + text + "...";
            }
            """)
    ];

    private async Task<string> InstalledApp(string main, bool withApiBlock)
    {
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry-" + Guid.NewGuid().ToString("N")));
        string package = Write("lobby-" + Guid.NewGuid().ToString("N"), PackageFiles(withApiBlock));
        await registry.PublishAsync(FrogPublisher.Pack(FrogProject.Load(package)).Archive, null);
        string app = Write("app-" + Guid.NewGuid().ToString("N"),
            (FletProjectManifest.DefaultFileName, "project app {\n    include std\n    dependencies { lobby = \"^1.0.0\" }\n}\n"),
            ("main.flet", main));
        await FrogInstaller.InstallAsync(new FrogInstallRequest
        {
            Project = FrogProject.Load(app),
            Registry = registry,
            Cache = new FrogCache(Path.Combine(_root, "cache"))
        });
        return app;
    }

    private string Write(string name, params (string Path, string Content)[] files)
    {
        string directory = Path.Combine(_root, name);
        foreach ((string path, string content) in files)
        {
            string full = Path.Combine(directory, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        return directory;
    }

    private static FletHost StandardHost(TextWriter output) =>
        new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();

    private static byte[] Stripped(string source, FletHost host)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, "main.flet").Compile(host);
        Assert.True(compilation.IsSuccess, Format(compilation));
        return FletBytecodeFile.Write(compilation.Module!, host, new FletBytecodeWriteOptions { Strip = true });
    }

    private static (FletCompilationResult Compilation, string Output) CompileAndRun(string entry)
    {
        StringWriter output = new();
        FletHost host = StandardHost(output);
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry).Compile(host);
        if (!compilation.IsSuccess)
            return (compilation, "");
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return (compilation, output.ToString());
    }

    private static string Format(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
