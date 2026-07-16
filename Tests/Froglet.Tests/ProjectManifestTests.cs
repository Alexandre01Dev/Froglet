using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class ProjectManifestTests
{
    [Fact]
    public void Parse_ExposesAutoIncludesAndSourceExclusions()
    {
        FletProjectManifestResult manifest = FletProjectManifest.Parse("""
            # Native modules visible without explicit imports.
            include std
            include core;
            """);
        SyntaxTree tree = SyntaxTree.Parse("exclude core;");

        Assert.True(manifest.IsSuccess, FormatDiagnostics(manifest.Diagnostics));
        Assert.Equal(["std", "core"], manifest.Manifest!.AutoIncludes);
        ExcludeDeclarationSyntax exclude = Assert.IsType<ExcludeDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal("core", exclude.ModuleQualifiedName);
    }

    [Theory]
    [InlineData("startup Scripts/Game.flet root", FletProjectStartupKind.Root, null)]
    [InlineData("startup Scripts/Game.flet function main", FletProjectStartupKind.Function, "main")]
    [InlineData("startup Scripts/Game.flet event game.start", FletProjectStartupKind.Event, "game.start")]
    public void Parse_ExposesProjectStartup(
        string declaration,
        FletProjectStartupKind expectedKind,
        string? expectedTarget)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(declaration);

        Assert.True(result.IsSuccess, FormatDiagnostics(result.Diagnostics));
        FletProjectStartup startup = Assert.IsType<FletProjectStartup>(result.Manifest!.Startup);
        Assert.Equal("Scripts/Game.flet", startup.FilePath);
        Assert.Equal(expectedKind, startup.Kind);
        Assert.Equal(expectedTarget, startup.Target);
    }

    [Theory]
    [InlineData("startup ../Game.flet root")]
    [InlineData("startup Scripts/Game.txt root")]
    [InlineData("startup Scripts/Game.flet function")]
    [InlineData("startup Scripts/Game.flet root main")]
    [InlineData("startup Scripts/Game.flet event game-start")]
    public void Parse_ReportsInvalidProjectStartup(string declaration)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(declaration);

        Assert.False(result.IsSuccess);
        Assert.Equal("FLET1505", Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void Parse_ReportsDuplicateProjectStartup()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("""
            startup Scripts/Game.flet root
            startup Scripts/Other.flet root
            """);

        Assert.False(result.IsSuccess);
        Assert.Equal("FLET1506", Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void Compile_DefaultsToStandardLibraryWithoutAManifest()
    {
        using TemporaryProject project = new();
        string entryPath = project.Write("src/main.flet", "print(\"default std\");");
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output))
            .Build();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation.Diagnostics));
        Assert.True(new FletVirtualMachine(compilation.Module!, host).Execute().IsSuccess);
        Assert.Equal("default std\n", output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Compile_UsesTheNearestProjectManifest()
    {
        using TemporaryProject project = new();
        project.Write(FletProjectManifest.DefaultFileName, """
            include std
            include tools
            """);
        string entryPath = project.Write("src/game/main.flet", "var result = doubleValue(21);");
        FletHost host = CreateHost();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation.Diagnostics));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(42), result);
    }

    [Fact]
    public void Compile_ManifestReplacesTheDefaultIncludes()
    {
        using TemporaryProject project = new();
        project.Write(FletProjectManifest.DefaultFileName, "include tools");
        string entryPath = project.Write("main.flet", "print(\"not visible\");");

        FletCompilationResult compilation = CompileFile(entryPath, CreateHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1204");
    }

    [Fact]
    public void Compile_ExcludesAnAutoIncludeForOneSourceFile()
    {
        using TemporaryProject project = new();
        project.Write(FletProjectManifest.DefaultFileName, "include std");
        string entryPath = project.Write("main.flet", """
            exclude std;
            print("not visible");
            """);

        FletCompilationResult compilation = CompileFile(entryPath, CreateHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1204");
    }

    [Fact]
    public void Compile_AllowsExplicitImportsAfterAnAutoIncludeIsExcluded()
    {
        using TemporaryProject project = new();
        project.Write(FletProjectManifest.DefaultFileName, "include std");
        string entryPath = project.Write("main.flet", """
            exclude std;
            import std.print;
            print("explicit");
            """);
        StringWriter output = new();
        FletHost host = CreateHost(output);

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation.Diagnostics));
        Assert.True(new FletVirtualMachine(compilation.Module!, host).Execute().IsSuccess);
        Assert.Equal("explicit\n", output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Compile_ReportsInvalidAndUnavailableManifestIncludes()
    {
        using TemporaryProject invalidProject = new();
        invalidProject.Write(FletProjectManifest.DefaultFileName, "library std");
        string invalidEntry = invalidProject.Write("main.flet", "var value = 1;");

        FletCompilationResult invalid = CompileFile(invalidEntry, CreateHost());

        Assert.Equal("FLET1501", Assert.Single(invalid.Diagnostics).Code);

        using TemporaryProject missingProject = new();
        missingProject.Write(FletProjectManifest.DefaultFileName, "include missing");
        string missingEntry = missingProject.Write("main.flet", "var value = 1;");

        FletCompilationResult missing = CompileFile(missingEntry, CreateHost());

        Assert.Equal("FLET1504", Assert.Single(missing.Diagnostics).Code);
    }

    private static FletCompilationResult CompileFile(string filePath, FletHost host) =>
        FletCompilation.Create(File.ReadAllText(filePath), filePath).Compile(host);

    private static FletHost CreateHost(TextWriter? output = null) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output ?? TextWriter.Null))
        .AddModule(new ToolsModule())
        .Build();

    private static string FormatDiagnostics(IEnumerable<Froglet.Diagnostics.Diagnostic> diagnostics) =>
        string.Join(Environment.NewLine, diagnostics.Select(diagnostic => diagnostic.ToString()));

    private sealed class ToolsModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("tools", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("doubleValue", 1, 1, DoubleValue, true, false);
        }

        private static FletCallResult DoubleValue(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromInteger(arguments[0].AsInteger() * 2));
    }

    private sealed class TemporaryProject : IDisposable
    {
        public TemporaryProject()
        {
            RootPath = Path.Combine(Path.GetTempPath(), $"froglet-project-{Guid.NewGuid():N}");
            Directory.CreateDirectory(RootPath);
        }

        public string RootPath { get; }

        public string Write(string relativePath, string text)
        {
            string filePath = Path.Combine(RootPath, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            File.WriteAllText(filePath, text);
            return filePath;
        }

        public void Dispose()
        {
            Directory.Delete(RootPath, recursive: true);
        }
    }
}
