using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The <c>froglet</c> lowering (docs 04, amendment "a lowering written in Froglet"): a package's syntax lowered by the
/// package's own Froglet, run without any capability, within budgets, only where the project allows it.
/// </summary>
public sealed class FrogletLoweringTests
{
    // shape Name { a; b; c } → a class Name whose `count` is the number of ';' in the braces. The other keywords each
    // try something a lowering may not do.
    private const string PackageJson = """
        {
          "schemaVersion": 1,
          "id": "test.shapes",
          "version": "1.0.0",
          "froglet": { "minimumVersion": "0.1" },
          "features": [
            {
              "name": "test.shapes",
              "permissions": ["declarative", "lowering-code"],
              "syntaxes": [
                SYNTAX(shape, lower.flet, lower),
                SYNTAX(spin, lower.flet, spin),
                SYNTAX(hog, lower.flet, hog),
                SYNTAX(broken, lower.flet, broken),
                SYNTAX(refuse, lower.flet, refuse),
                SYNTAX(clock, clock.flet, lower),
                SYNTAX(files, files.flet, lower),
                SYNTAX(foreign, extern.flet, lower)
              ]
            }
          ]
        }
        """;

    private const string LowerSource = """
        /// shape Name { a; b } → class Name { var count: Int = 2; }
        export fun lower(text: String, file: String): String {
            Int open = text.indexOf("{");
            String name = text.substring(6, open - 6).trim();
            Int count = 0;
            Int i = open;
            while (i < text.length) {
                if (text.substring(i, 1) == ";") {
                    count = count + 1;
                }
                i = i + 1;
            }
            return "export class " + name + " {\n    var count: Int = ${count};\n}\nexport fun " + name.toLower() +
                "File(): String {\n    return \"" + file + "\";\n}\n";
        }

        export fun spin(text: String, file: String): String {
            Int n = 0;
            while (true) {
                n = n + 1;
            }
            return "";
        }

        export fun hog(text: String, file: String): String {
            String s = "x";
            while (true) {
                s = s + s;
            }
            return s;
        }

        export fun broken(text: String, file: String): String {
            return "export class {\n";
        }

        export fun refuse(text: String, file: String): String {
            return "!2:5: TS01: this shape has no sides\n";
        }
        """;

    private static string Syntax(string keyword, string module, string function) => $$"""
        {
          "id": "{{keyword}}",
          "category": "typeDeclaration",
          "contexts": ["topLevel"],
          "pattern": [
            { "kind": "keyword", "text": "{{keyword}}" },
            { "kind": "identifier", "capture": "name" },
            { "kind": "tokens", "capture": "body" }
          ],
          "lowering": { "declarations": [ { "kind": "froglet", "module": "{{module}}", "function": "{{function}}" } ] }
        }
        """;

    private static string Package()
    {
        string json = PackageJson;
        foreach ((string keyword, string module, string function) in new[]
                 {
                     ("shape", "lower.flet", "lower"), ("spin", "lower.flet", "spin"), ("hog", "lower.flet", "hog"),
                     ("broken", "lower.flet", "broken"), ("refuse", "lower.flet", "refuse"),
                     ("clock", "clock.flet", "lower"), ("files", "files.flet", "lower"), ("foreign", "extern.flet", "lower")
                 })
        {
            json = json.Replace($"SYNTAX({keyword}, {module}, {function})", Syntax(keyword, module, function));
        }
        return json;
    }

    [Fact]
    public void AShapeLowersToTheClassItsPackageWrites()
    {
        using ShapesProject project = ShapesProject.Create(granted: true, """
            use test.shapes;

            shape Square { a; b; c; d; }

            print(Square().count);
            print(squareFile());
            """);

        (FletCompilationResult result, string output) = CompileAndRun(project.EntryPath);

        Assert.True(result.IsSuccess, Format(result));
        Assert.Equal("4\ngame.flet\n", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void TheSameTextLowersToTheSameFroglet()
    {
        using ShapesProject project = ShapesProject.Create(granted: true, "print(1);");
        FletFrogletLowering lowering = new(_ => project.PackageDirectory);
        FletFrogletLoweringResult first = lowering.Run("test.shapes", "lower.flet", "lower", "shape Tri { a; b; c; }", "x.flet");
        FletFrogletLoweringResult second = new FletFrogletLowering(_ => project.PackageDirectory)
            .Run("test.shapes", "lower.flet", "lower", "shape Tri { a; b; c; }", "x.flet");

        Assert.Null(first.Error);
        Assert.Equal(first.Output, second.Output);
        Assert.Contains("var count: Int = 3;", first.Output);
    }

    [Fact]
    public void APackageTheProjectDidNotAllowIsNotRun()
    {
        using ShapesProject project = ShapesProject.Create(granted: false, """
            use test.shapes;

            shape Square { a; b }
            """);

        FletCompilationResult result = CompilePhysical(project.EntryPath, new StringWriter());

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code is "FLET1603" or FletPackageCodes.LoweringCodeRefused &&
            diagnostic.Message.Contains("lowering-code", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == FletPackageCodes.LoweringCodeFailed);
    }

    [Fact]
    public void AHostThatAuthorizesEveryRegisteredFeatureDoesNotGrantLoweringCode()
    {
        using ShapesProject project = ShapesProject.Create(granted: true, "print(1);");
        FletPackageReadResult read = FletPackageJsonReader.Read(Package(), project.PackageJsonPath);
        Assert.True(read.IsSuccess, string.Join("; ", read.Issues.Select(issue => issue.Message)));
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(new StringWriter()), exposeGlobally: true)
            .AddPackage(read.Package!)
            .Build();

        FletCompilationResult result = FletCompilation.Create("use test.shapes;\nshape Square { a; b }\n").Compile(host);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code is "FLET1603" or FletPackageCodes.LoweringCodeRefused);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == FletPackageCodes.LoweringCodeFailed);
    }

    [Theory]
    [InlineData("spin", "FLET5001")]
    [InlineData("hog", "FLET5002")]
    [InlineData("foreign", "extern")]
    [InlineData("clock", "does not compile without capabilities")]
    [InlineData("files", "does not compile without capabilities")]
    public void ALoweringThatReachesPastItsLimitsFailsWithAClearDiagnostic(string keyword, string expected)
    {
        using ShapesProject project = ShapesProject.Create(granted: true, $$"""
            use test.shapes;

            {{keyword}} Thing { a; b }
            """);

        FletCompilationResult result = CompilePhysical(project.EntryPath, new StringWriter());

        Assert.False(result.IsSuccess);
        Diagnostic failed = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == FletPackageCodes.LoweringCodeFailed);
        Assert.Contains(expected, failed.Message, StringComparison.Ordinal);
        Assert.Equal(3, failed.Position.Line);
    }

    [Fact]
    public void FrogletThatDoesNotParseIsReportedAtTheConstruct()
    {
        using ShapesProject project = ShapesProject.Create(granted: true, """
            use test.shapes;

            broken Thing { a }
            """);

        FletCompilationResult result = CompilePhysical(project.EntryPath, new StringWriter());

        Assert.False(result.IsSuccess);
        Diagnostic error = result.Diagnostics.First(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error);
        Assert.Contains("lowers to, line 1", error.Message, StringComparison.Ordinal);
        Assert.Equal(3, error.Position.Line);
    }

    [Fact]
    public void ThePackagesOwnErrorsPointIntoTheConstruct()
    {
        using ShapesProject project = ShapesProject.Create(granted: true, """
            use test.shapes;

            refuse Thing {
                a; b
            }
            """);

        FletCompilationResult result = CompilePhysical(project.EntryPath, new StringWriter());

        Assert.False(result.IsSuccess);
        Diagnostic reported = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == FletPackageCodes.LoweringCodeReported);
        Assert.Contains("TS01: this shape has no sides", reported.Message, StringComparison.Ordinal);
        Assert.Equal(4, reported.Position.Line);
        Assert.Equal(5, reported.Position.Column);
    }

    [Fact]
    public void AnAllocationBudgetStopsARunThatAllocatesPastIt()
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(new StringWriter()), exposeGlobally: true)
            .Build();
        FletCompilationResult compiled = FletCompilation.Create("""
            String s = "x";
            while (true) {
                s = s + s;
            }
            """).Compile(host);
        Assert.True(compiled.IsSuccess, Format(compiled));
        using FletVirtualMachine machine = new(compiled.Module!, host);

        FletExecutionResult result = machine.Execute(new FletExecutionOptions { AllocationBudget = 16 * 1024 * 1024 });

        Assert.False(result.IsSuccess);
        Assert.Equal("FLET5002", result.Error!.Code);
    }

    private static (FletCompilationResult Result, string Output) CompileAndRun(string entryPath)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(entryPath), entryPath).Compile(host);
        if (result.IsSuccess)
        {
            using FletVirtualMachine machine = new(result.Module!, host);
            FletExecutionResult run = machine.Execute();
            Assert.True(run.IsSuccess, run.Error?.ToString());
        }
        return (result, output.ToString());
    }

    private static FletCompilationResult CompilePhysical(string entryPath, StringWriter output)
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        return FletCompilation.Create(File.ReadAllText(entryPath), entryPath).Compile(host);
    }

    private static string Format(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private sealed class ShapesProject : IDisposable
    {
        private ShapesProject(string directoryPath)
        {
            DirectoryPath = directoryPath;
        }

        public string DirectoryPath { get; }

        public string PackageDirectory => Path.Combine(DirectoryPath, "shapes");

        public string PackageJsonPath => Path.Combine(PackageDirectory, "froglet-package.json");

        public string EntryPath => Path.Combine(DirectoryPath, "game.flet");

        public static ShapesProject Create(bool granted, string entrySource)
        {
            ShapesProject project = new(Path.Combine(Path.GetTempPath(), $"froglet-lowering-{Guid.NewGuid():N}"));
            Directory.CreateDirectory(project.PackageDirectory);
            File.WriteAllText(project.PackageJsonPath, Package());
            // The package's code is a project of its own: its manifest, not the game's, decides how it compiles.
            File.WriteAllText(Path.Combine(project.PackageDirectory, FletProjectManifest.DefaultFileName), "include std\n");
            File.WriteAllText(Path.Combine(project.PackageDirectory, "lower.flet"), LowerSource);
            File.WriteAllText(Path.Combine(project.PackageDirectory, "clock.flet"),
                "export fun lower(text: String, file: String): String {\n    return \"// \" + str(now());\n}\n");
            File.WriteAllText(Path.Combine(project.PackageDirectory, "files.flet"),
                "include std.fs as fs;\nexport fun lower(text: String, file: String): String {\n    return fs.readText(\"game.flet\");\n}\n");
            File.WriteAllText(Path.Combine(project.PackageDirectory, "extern.flet"),
                "extern \"m\" fun cos(x: Float): Float\nexport fun lower(text: String, file: String): String {\n    return \"// \" + str(cos(0.0));\n}\n");
            File.WriteAllText(
                Path.Combine(project.DirectoryPath, FletProjectManifest.DefaultFileName),
                $"include std\npackage shapes\nfeature test.shapes{(granted ? " lowering-code" : "")}\n");
            File.WriteAllText(project.EntryPath, entrySource);
            return project;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(DirectoryPath, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
