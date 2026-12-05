using Froglet.Compilation;
using Froglet.Diagnostics;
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
    public void Parse_ExposesQualifiedFeatureUses()
    {
        SyntaxTree tree = SyntaxTree.Parse("use core.ecs;");

        Assert.Empty(tree.Diagnostics);
        UseDeclarationSyntax use = Assert.IsType<UseDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal("core.ecs", use.FeatureQualifiedName);
        Assert.Equal(["core", "ecs"], use.PathSegments.Select(segment => segment.Text));
    }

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

    [Fact]
    public void Parse_ExposesFeatureAuthorizationsAndPermissions()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("feature core.ecs runtime compiler");

        Assert.True(result.IsSuccess, FormatDiagnostics(result.Diagnostics));
        FletProjectFeatureAuthorization feature = Assert.Single(result.Manifest!.AuthorizedFeatures);
        Assert.Equal("core.ecs", feature.Name);
        Assert.Equal(
            FletFeaturePermission.Declarative |
            FletFeaturePermission.Runtime |
            FletFeaturePermission.Compiler,
            feature.Permissions);
    }

    [Theory]
    [InlineData("feature")]
    [InlineData("feature core-ecs")]
    [InlineData("feature core.ecs arbitrary")]
    public void Parse_ReportsInvalidFeatureAuthorization(string declaration)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(declaration);

        Assert.False(result.IsSuccess);
        Assert.Equal("FLET1507", Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void Parse_ReportsDuplicateFeatureAuthorization()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("""
            feature core.ecs
            feature core.ecs runtime
            """);

        Assert.False(result.IsSuccess);
        Assert.Equal("FLET1508", Assert.Single(result.Diagnostics).Code);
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

    [Fact]
    public void Compile_ActivatesAuthorizedFeatureWithRequiredModule()
    {
        using TemporaryProject project = new();
        project.Write(FletProjectManifest.DefaultFileName, """
            include tools
            feature test.ecs runtime
            """);
        string entryPath = project.Write("main.flet", """
            use test.ecs;
            Int result = doubleValue(21);
            """);
        FletHost host = CreateFeatureHost(
            new FletFeatureManifest(
                "test.ecs",
                new Version(1, 0, 0),
                FletApiVersion.V1,
                FletFeaturePermission.Declarative | FletFeaturePermission.Runtime,
                requiredModules: ["tools"]));

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation.Diagnostics));
        FletFeatureManifest activeFeature = Assert.Single(compilation.Features.Features);
        Assert.Equal("test.ecs", activeFeature.Name);
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(42), result);
    }

    [Fact]
    public void Compile_EmbeddedHostRegistrationAuthorizesFeature()
    {
        FletHost host = CreateFeatureHost(CreateFeature("test.embedded"));

        FletCompilationResult compilation = FletCompilation.Create("use test.embedded; Int value = 1;").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation.Diagnostics));
    }

    [Fact]
    public void Compile_ReportsFeatureUseOutsideModuleScope()
    {
        FletHost host = CreateFeatureHost(CreateFeature("test.embedded"));

        FletCompilationResult compilation = FletCompilation.Create("""
            fun activate(): Void {
                use test.embedded;
            }
            """).Compile(host);

        Assert.Equal("FLET1309", Assert.Single(compilation.Diagnostics).Code);
    }

    [Fact]
    public void Compile_ReportsFeatureThatIsNotInstalled()
    {
        using TemporaryProject project = new();
        project.Write(FletProjectManifest.DefaultFileName, "feature missing.feature");
        string entryPath = project.Write("main.flet", "use missing.feature;");

        FletCompilationResult compilation = CompileFile(entryPath, CreateHost());

        Assert.Equal("FLET1601", Assert.Single(compilation.Diagnostics).Code);
    }

    [Fact]
    public void Compile_ReportsFeatureThatIsNotAuthorized()
    {
        using TemporaryProject project = new();
        project.Write(FletProjectManifest.DefaultFileName, "include tools");
        string entryPath = project.Write("main.flet", "use test.ecs;");

        FletCompilationResult compilation = CompileFile(entryPath, CreateFeatureHost(CreateFeature("test.ecs")));

        Assert.Equal("FLET1602", Assert.Single(compilation.Diagnostics).Code);
    }

    [Fact]
    public void Compile_ReportsMissingFeaturePermission()
    {
        using TemporaryProject project = new();
        project.Write(FletProjectManifest.DefaultFileName, "feature test.codegen");
        string entryPath = project.Write("main.flet", "use test.codegen;");
        FletFeatureManifest feature = new(
            "test.codegen",
            new Version(1, 0, 0),
            FletApiVersion.V1,
            FletFeaturePermission.Declarative | FletFeaturePermission.Compiler);

        FletCompilationResult compilation = CompileFile(entryPath, CreateFeatureHost(feature));

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1603", diagnostic.Code);
        Assert.Contains("compiler", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_ReportsMissingFeatureModuleDependency()
    {
        using TemporaryProject project = new();
        project.Write(FletProjectManifest.DefaultFileName, "feature test.ecs runtime");
        string entryPath = project.Write("main.flet", "use test.ecs;");
        FletFeatureManifest feature = new(
            "test.ecs",
            new Version(1, 0, 0),
            FletApiVersion.V1,
            FletFeaturePermission.Declarative | FletFeaturePermission.Runtime,
            requiredModules: ["tools"]);

        FletCompilationResult compilation = CompileFile(entryPath, CreateFeatureHost(feature));

        Assert.Equal("FLET1604", Assert.Single(compilation.Diagnostics).Code);
    }

    [Fact]
    public void Compile_ReportsIncompatibleAndDuplicateFeatureUses()
    {
        FletFeatureManifest first = new(
            "test.first",
            new Version(1, 0, 0),
            FletApiVersion.V1,
            incompatibleFeatures: ["test.second"]);
        FletFeatureManifest second = CreateFeature("test.second");
        FletHost host = new FletHostBuilder().AddFeature(first).AddFeature(second).Build();

        FletCompilationResult incompatible = FletCompilation.Create("""
            use test.first;
            use test.second;
            """).Compile(host);
        FletCompilationResult duplicate = FletCompilation.Create("""
            use test.first;
            use test.first;
            """).Compile(host);

        Assert.Equal("FLET1605", Assert.Single(incompatible.Diagnostics).Code);
        Assert.Equal("FLET1606", Assert.Single(duplicate.Diagnostics).Code);
    }

    [Fact]
    public void Blackbox_IsOnWithTheEnginesThresholdWithoutALine()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("include std");

        Assert.True(result.IsSuccess, FormatDiagnostics(result.Diagnostics));
        Assert.Empty(result.Diagnostics);
        Assert.Equal(new FletBlackboxSetting(true, null), result.Manifest!.Blackbox);
        Assert.Same(FletBlackboxSetting.Default, result.Manifest.Blackbox);
    }

    [Theory]
    [InlineData("blackbox on", true, null)]
    [InlineData("blackbox off", false, null)]
    [InlineData("blackbox on hitch 50", true, 50.0)]
    [InlineData("blackbox on hitch 33.4ms", true, 33.4)]
    [InlineData("blackbox off hitch 1", false, 1.0)]
    [InlineData("blackbox on hitch 600000ms", true, 600000.0)]
    [InlineData("blackbox on hitch 2.5e1", true, 25.0)]
    [InlineData("blackbox on hitch .5e1ms", true, 5.0)]
    [InlineData("\tblackbox\ton  hitch\t16 ; # sixty frames a second", true, 16.0)]
    [InlineData("blackbox on;", true, null)]
    public void Blackbox_ReadsAValidLine(string line, bool enabled, double? hitchMs)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(line);

        Assert.True(result.IsSuccess, FormatDiagnostics(result.Diagnostics));
        Assert.Empty(result.Diagnostics);
        Assert.Equal(new FletBlackboxSetting(enabled, hitchMs), result.Manifest!.Blackbox);
    }

    [Theory]
    [InlineData("blackbox")]
    [InlineData("blackbox yes")]
    [InlineData("blackbox ON")]
    [InlineData("blackbox on hitch")]
    [InlineData("blackbox on hitch 50 ms")]
    [InlineData("blackbox on threshold 50")]
    [InlineData("blackbox on hitch 0")]
    [InlineData("blackbox on hitch 0.5")]
    [InlineData("blackbox on hitch -5")]
    [InlineData("blackbox on hitch 600001")]
    [InlineData("blackbox on hitch 1e400")]
    [InlineData("blackbox on hitch inf")]
    [InlineData("blackbox on hitch NaN")]
    [InlineData("blackbox on hitch 50s")]
    [InlineData("blackbox on hitch 5_0")]
    [InlineData("blackbox on hitch 0x10")]
    [InlineData("blackbox on hitch 1e")]
    [InlineData("blackbox on hitch ms")]
    [InlineData("blackbox on hitch 50 extra")]
    public void Blackbox_IgnoresAnInvalidLineWithAWarningNamingIt(string line)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("blackbox off hitch 40\n" + line + "\n");

        Assert.True(result.IsSuccess, FormatDiagnostics(result.Diagnostics));
        Diagnostic warning = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1521", warning.Code);
        Assert.Equal(FletDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal(2, warning.Position.Line);
        Assert.Contains("Line 2", warning.Message, StringComparison.Ordinal);
        // The invalid line changes nothing: the earlier valid one stands.
        Assert.Equal(new FletBlackboxSetting(false, 40), result.Manifest!.Blackbox);
    }

    [Fact]
    public void Blackbox_TheLastValidLineCounts()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("""
            blackbox off
            include std
            blackbox on hitch 25
            blackbox on hitch 0
            """);

        Assert.True(result.IsSuccess, FormatDiagnostics(result.Diagnostics));
        Assert.Equal("FLET1521", Assert.Single(result.Diagnostics).Code);
        Assert.Equal(new FletBlackboxSetting(true, 25), result.Manifest!.Blackbox);

        FletProjectManifestResult reset = FletProjectManifest.Parse("blackbox on hitch 25\nblackbox off");
        Assert.Equal(new FletBlackboxSetting(false, null), reset.Manifest!.Blackbox);
    }

    [Fact]
    public void Blackbox_CannotBeClaimedByAHostDirectiveProvider()
    {
        Assert.False(FletProjectManifestLoader.IsClaimableKeyword("blackbox"));
    }

    [Fact]
    public void Blackbox_AWarningKeepsTheErrorsOfAnInvalidManifest()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("blackbox maybe\nedition loose");

        Assert.False(result.IsSuccess);
        Assert.Null(result.Manifest);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1509");
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1521");
    }

    [Fact]
    public void Compile_KeepsTheManifestsBlackboxWarningAndSucceeds()
    {
        using TemporaryProject project = new();
        project.Write(FletProjectManifest.DefaultFileName, "include std\nblackbox sometimes\n");
        string entryPath = project.Write("main.flet", "print(\"ok\");");

        FletCompilationResult compilation = CompileFile(entryPath, CreateHost());

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation.Diagnostics));
        Assert.Equal("FLET1521", Assert.Single(compilation.Diagnostics).Code);
        Assert.Equal(FletBlackboxSetting.Default, compilation.Manifest!.Blackbox);
    }

    private static FletCompilationResult CompileFile(string filePath, FletHost host) =>
        FletCompilation.Create(File.ReadAllText(filePath), filePath).Compile(host);

    private static FletHost CreateHost(TextWriter? output = null) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output ?? TextWriter.Null))
        .AddModule(new ToolsModule())
        .Build();

    private static FletHost CreateFeatureHost(FletFeatureManifest feature) => new FletHostBuilder()
        .AddModule(new ToolsModule())
        .AddFeature(feature)
        .Build();

    private static FletFeatureManifest CreateFeature(string name) => new(
        name,
        new Version(1, 0, 0),
        FletApiVersion.V1);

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
