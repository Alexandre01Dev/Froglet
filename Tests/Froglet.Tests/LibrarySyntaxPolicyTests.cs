using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.ProjectSystem.Bundled;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The library syntax policy (FROGLET_SPEC.md §15.1, "Library syntax"): a library offers its syntax at a level
/// (optional, recommended, required), the project turns syntaxes on with <c>syntax = [...]</c> or one file with
/// <c>import x with syntax</c>, and <c>syntax.deny</c> always wins. The keyword <c>shared</c> comes from a package here.
/// </summary>
public sealed class LibrarySyntaxPolicyTests
{
    private static string SharedPackageJson(string id = "acme.shared", string feature = "acme.shared", string level = "optional") => $$"""
        {
          "schemaVersion": 1, "id": "{{id}}", "version": "1.0.0", "syntaxLevel": "{{level}}",
          "features": [ {
            "name": "{{feature}}",
            "syntaxes": [ {
              "id": "shared", "category": "topLevelDeclaration",
              "pattern": [
                { "kind": "keyword", "text": "shared" },
                { "kind": "typeReference", "capture": "type" },
                { "kind": "identifier", "capture": "name" },
                { "kind": "punctuation", "text": "=" },
                { "kind": "expression", "capture": "value" }
              ],
              "lowering": { "declarations": [ {
                "kind": "global", "type": { "capture": "type" }, "name": { "capture": "name" },
                "initializer": { "capture": "value" }
              } ] }
            } ]
          } ]
        }
        """;

    private const string UnitsModule = "export fun one(): Int {\n    return 1;\n}\n";

    // ───────────────────────────── project.pad ─────────────────────────────

    [Fact]
    public void TheManifestReadsSyntaxAndSyntaxDenyAsListsOfNames()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(
            "project game {\n    syntax = [pool, acme.units]\n    syntax.deny = [legacy.macros]\n}\n");

        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        FletSyntaxSettings syntax = result.Manifest!.Syntax;
        Assert.Equal(["pool", "acme.units"], syntax.Enabled.Select(entry => entry.Name));
        FletSyntaxSetting deny = Assert.Single(syntax.Denied);
        Assert.Equal("legacy.macros", deny.Name);
        Assert.Equal("line 3 of project.pad ('syntax.deny = [legacy.macros]')", deny.Origin);
    }

    [Theory]
    [InlineData("syntax = [\"acme.units\"]")]
    [InlineData("syntax = [acme.units, acme.units]")]
    [InlineData("syntax.deny = [legacy, legacy]")]
    public void AMalformedSyntaxListIsFLET1756(string line)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse($"project game {{\n    {line}\n}}\n");

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1756");
    }

    // ───────────────────────────── optional: off until enabled ─────────────────────────────

    [Fact]
    public void AnOptionalSyntaxUsedWithoutOptInNamesTheThreeWaysToEnableIt()
    {
        FletCompilationResult result = CompileEmbedded(
            "shared Int score = 41;\nprint(score + 1);\n",
            Package(SharedPackageJson(), libraries: ["units"]));

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1709");
        Assert.Contains("syntax = [acme.shared]", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("import units.* with syntax", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("use acme.shared;", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AVariableNamedLikeAnInactiveKeywordIsNotTakenForTheSyntax()
    {
        FletCompilationResult result = CompileEmbedded(
            "Int shared = 2;\nshared = shared + 1;\nprint(shared);\n",
            Package(SharedPackageJson(), libraries: ["units"]));

        Assert.True(result.IsSuccess, Format(result));
    }

    [Fact]
    public void TheProjectSyntaxListEnablesASyntaxInEveryFile()
    {
        using TemporaryProject project = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n    include std\n    syntax = [acme.shared]\n}\n",
            ["helper.flet"] = "shared Int bonus = 1;\nexport fun bonusOf(): Int {\n    return bonus;\n}\n",
            ["main.flet"] = "import helper.{bonusOf}\nshared Int score = 41;\nprint(score + bonusOf());\n",
        });

        (FletCompilationResult result, string output) = project.Run("main.flet", Package(SharedPackageJson()));

        Assert.True(result.IsSuccess, Format(result));
        Assert.Equal("42\n", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void ImportWithSyntaxEnablesTheSyntaxInThatFileOnly()
    {
        using TemporaryProject project = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n    include std\n}\n",
            ["units.flet"] = UnitsModule,
            ["helper.flet"] = "shared Int bonus = 1;\nexport fun bonusOf(): Int {\n    return bonus;\n}\n",
            ["main.flet"] = "import units.{one} with syntax\nimport helper.{bonusOf}\nshared Int score = 40;\nprint(score + one() + bonusOf());\n",
        });

        (FletCompilationResult result, _) = project.Run("main.flet", Package(SharedPackageJson(), libraries: ["units"]));

        // main.flet may write `shared`; helper.flet, which asked for nothing, may not.
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1709");
        Assert.EndsWith("helper.flet", diagnostic.FilePath, StringComparison.Ordinal);
    }

    [Fact]
    public void ImportWithSyntaxOfAModuleWithoutSyntaxIsFLET1761()
    {
        using TemporaryProject project = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n    include std\n}\n",
            ["units.flet"] = UnitsModule,
            ["main.flet"] = "import units.{one} with syntax\nprint(one());\n",
        });

        (FletCompilationResult result, _) = project.Run("main.flet");

        Assert.Contains(result.Diagnostics, d => d.Code == "FLET1761");
    }

    [Fact]
    public void WithSyntaxParsesOnEveryImportFormAndKeepsItsSpan()
    {
        foreach (string import in new[] { "import units.* with syntax", "import units.{one} with syntax", "import units.one with syntax" })
        {
            SyntaxTreeCheck(import);
        }

        static void SyntaxTreeCheck(string import)
        {
            Syntax.SyntaxTree tree = Syntax.SyntaxTree.Parse(Text.SourceText.From(import + "\n"));
            Assert.Empty(tree.Diagnostics);
            Syntax.ImportDeclarationSyntax node = Assert.IsType<Syntax.ImportDeclarationSyntax>(tree.Root.Statements[0]);
            Assert.NotNull(node.SyntaxKeyword);
            Assert.Equal(import.Length, node.Span.Length);
        }
    }

    // ───────────────────────────── required: on where imported, nowhere else ─────────────────────────────

    [Fact]
    public void ARequiredSyntaxIsOnInTheFilesThatImportItsLibraryAndNowhereElse()
    {
        using TemporaryProject project = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n    include std\n}\n",
            ["units.flet"] = UnitsModule,
            ["helper.flet"] = "shared Int bonus = 1;\nexport fun bonusOf(): Int {\n    return bonus;\n}\n",
            ["main.flet"] = "import units.{one}\nimport helper.{bonusOf}\nshared Int score = 40;\nprint(score + one() + bonusOf());\n",
        });

        (FletCompilationResult result, _) = project.Run("main.flet",
            Package(SharedPackageJson(level: "required"), libraries: ["units"]));

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1709");
        Assert.EndsWith("helper.flet", diagnostic.FilePath, StringComparison.Ordinal);
    }

    [Fact]
    public void ARequiredSyntaxRunsInTheImportingFile()
    {
        using TemporaryProject project = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n    include std\n}\n",
            ["units.flet"] = UnitsModule,
            ["main.flet"] = "import units.{one}\nshared Int score = 41;\nprint(score + one());\n",
        });

        (FletCompilationResult result, string output) = project.Run("main.flet",
            Package(SharedPackageJson(level: "required"), libraries: ["units"]));

        Assert.True(result.IsSuccess, Format(result));
        Assert.Equal("42\n", output.Replace("\r\n", "\n"));
    }

    // ───────────────────────────── syntax.deny always wins ─────────────────────────────

    [Fact]
    public void DenyBeatsRequiredAndNamesTheManifestLine()
    {
        using TemporaryProject project = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n    include std\n    syntax.deny = [acme.shared]\n}\n",
            ["units.flet"] = UnitsModule,
            ["main.flet"] = "import units.{one}\nshared Int score = 41;\nprint(score + one());\n",
        });

        (FletCompilationResult result, _) = project.Run("main.flet",
            Package(SharedPackageJson(level: "required"), libraries: ["units"]));

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1759");
        Assert.Contains("line 3 of project.pad ('syntax.deny = [acme.shared]')", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ARequiredSyntaxLibraryUnderDenyCompilesAsApiOnly()
    {
        using TemporaryProject project = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n    include std\n    syntax.deny = [units]\n}\n",
            ["units.flet"] = UnitsModule,
            ["main.flet"] = "import units.{one}\nInt score = 41;\nprint(score + one());\n",
        });

        (FletCompilationResult result, string output) = project.Run("main.flet",
            Package(SharedPackageJson(level: "required"), libraries: ["units"]));

        Assert.True(result.IsSuccess, Format(result));
        Assert.Equal("42\n", output.Replace("\r\n", "\n"));
    }

    [Theory]
    [InlineData("use acme.shared;\nprint(1);\n")]
    [InlineData("import units.{one} with syntax\nprint(one());\n")]
    public void DenyBeatsUseAndWithSyntaxWithFLET1760(string main)
    {
        using TemporaryProject project = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n    include std\n    features { acme.shared = [] }\n    syntax = [acme.shared]\n    syntax.deny = [acme.shared]\n}\n",
            ["units.flet"] = UnitsModule,
            ["main.flet"] = main,
        });

        (FletCompilationResult result, _) = project.Run("main.flet", Package(SharedPackageJson(), libraries: ["units"]));

        Assert.Contains(result.Diagnostics, d => d.Code == "FLET1760");
        Assert.Contains(result.Diagnostics, d => d.Code == "FLET1762");
    }

    [Fact]
    public void AnEnabledNameMatchingNothingIsFLET1757AndADeniedOneOnlyWarnsFLET1758()
    {
        using TemporaryProject enabled = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n    include std\n    syntax = [acme.shraed]\n}\n",
            ["main.flet"] = "print(1);\n",
        });
        (FletCompilationResult failed, _) = enabled.Run("main.flet", Package(SharedPackageJson()));
        Assert.Contains(failed.Diagnostics, d => d.Code == "FLET1757" && d.Message.Contains("acme.shared", StringComparison.Ordinal));

        using TemporaryProject denied = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n    include std\n    syntax.deny = [acme.shraed]\n}\n",
            ["main.flet"] = "print(1);\n",
        });
        (FletCompilationResult warned, _) = denied.Run("main.flet", Package(SharedPackageJson()));
        Assert.True(warned.IsSuccess, Format(warned));
        Diagnostic warning = Assert.Single(warned.Diagnostics, d => d.Code == "FLET1758");
        Assert.Equal(FletDiagnosticSeverity.Warning, warning.Severity);
    }

    // ───────────────────────────── FLET1745: only where both are on ─────────────────────────────

    [Fact]
    public void TwoPackagesClaimingOneKeywordConflictOnlyInAFileThatTurnsBothOn()
    {
        FletPackage first = Package(SharedPackageJson());
        FletPackage second = Package(SharedPackageJson(id: "other.shared", feature: "other.shared"));

        FletCompilationResult one = CompileEmbedded("use acme.shared;\nshared Int score = 41;\nprint(score + 1);\n", first, second);
        Assert.True(one.IsSuccess, Format(one));

        FletCompilationResult both = CompileEmbedded(
            "use acme.shared;\nuse other.shared;\nshared Int score = 41;\nprint(score + 1);\n", first, second);
        Diagnostic diagnostic = Assert.Single(both.Diagnostics, d => d.Code == "FLET1745");
        Assert.Contains("'acme.shared'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("'other.shared'", diagnostic.Message, StringComparison.Ordinal);
    }

    // ───────────────────────────── bundled std packages ─────────────────────────────

    [Fact]
    public void DeniedClaimDoesNotConflictWithAnActiveClaim()
    {
        using TemporaryProject project = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n include std\n syntax = [shared]\n syntax.deny = [other.shared]\n}",
            ["main.flet"] = "shared Int score = 42;\nprint(score);"
        });
        var (result, output) = project.Run("main.flet", Package(SharedPackageJson()),
            Package(SharedPackageJson(id: "other.shared", feature: "other.shared")));
        Assert.True(result.IsSuccess, Format(result));
        Assert.Equal("42", output.Trim());
    }

    private const string FixtureManifest = """
        project std.fixture {
            bundled
            kind          syntax
            description = "A test-only bundled syntax"
            license     = "Froglet"
            extension   = "froglet-package.json"
        }
        """;

    // shape Name { a; b } → a class Name whose `count` is the number of ';', lowered by Froglet the package ships.
    private const string FixtureExtension = """
        {
          "schemaVersion": 1, "id": "std.fixture", "version": "1.0.0", "syntaxLevel": "recommended",
          "features": [ {
            "name": "std.fixture.shapes",
            "permissions": ["declarative", "lowering-code"],
            "syntaxes": [ {
              "id": "shape", "category": "typeDeclaration", "contexts": ["topLevel"],
              "pattern": [
                { "kind": "keyword", "text": "shape" },
                { "kind": "identifier", "capture": "name" },
                { "kind": "tokens", "capture": "body" }
              ],
              "lowering": { "declarations": [ { "kind": "froglet", "module": "lower.flet", "function": "lower" } ] }
            } ]
          } ]
        }
        """;

    private const string FixtureLowering = """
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
            return "export class " + name + " {\n    var count: Int = ${count};\n}\n";
        }
        """;

    private static FletBundledCatalog FixtureCatalog() => FletBundledCatalog.Load(
    [
        new("std.fixture/project.pad", FixtureManifest),
        new("std.fixture/froglet-package.json", FixtureExtension),
        new("std.fixture/lower.flet", FixtureLowering),
    ]);

    [Fact]
    public void ABundledPackageShipsAnExtensionThatTheCatalogReads()
    {
        FletBundledPackage package = FixtureCatalog().Find("std.fixture")!;

        Assert.Equal("froglet-package.json", package.Extension);
        FletPackage language = package.LanguagePackage!;
        Assert.True(language.IsBundled);
        Assert.Equal(FletSyntaxLevel.Recommended, language.SyntaxLevel);
        Assert.Equal(["shape"], language.SyntaxKeywords);
    }

    [Fact]
    public void ABundledExtensionMustBeNamedAfterItsPackage()
    {
        FletBundledCatalogException error = Assert.Throws<FletBundledCatalogException>(() => FletBundledCatalog.Load(
        [
            new("std.fixture/project.pad", FixtureManifest),
            new("std.fixture/froglet-package.json", FixtureExtension.Replace("\"std.fixture.shapes\"", "\"acme.shapes\"")),
            new("std.fixture/lower.flet", FixtureLowering),
        ]));
        Assert.Contains(error.Errors, message => message.Contains("acme.shapes", StringComparison.Ordinal));
    }

    [Fact]
    public void ABundledRecommendedSyntaxIsOnInEveryProjectAndLowersWithTheFrogletItShips()
    {
        using TemporaryProject project = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n    include std\n}\n",
            ["main.flet"] = "shape Triangle { a; b; c; }\nprint(Triangle().count);\n",
        });

        (FletCompilationResult result, string output) = project.Run("main.flet", FixtureCatalog());

        Assert.True(result.IsSuccess, Format(result));
        Assert.Equal("3\n", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void ABundledRecommendedSyntaxIsOffUnderDeny()
    {
        using TemporaryProject project = TemporaryProject.Create(new()
        {
            ["project.pad"] = "project game {\n    include std\n    syntax.deny = [std.fixture]\n}\n",
            ["main.flet"] = "shape Triangle { a; b; c; }\nprint(Triangle().count);\n",
        });

        (FletCompilationResult result, _) = project.Run("main.flet", FixtureCatalog());

        Assert.Contains(result.Diagnostics, d => d.Code == "FLET1759");
    }

    // ───────────────────────────── the example ─────────────────────────────

    [Fact]
    public void TheSyntaxPolicyExamplePrintsItsTallies()
    {
        string root = RepositoryRoot();
        string entry = Path.Combine(root, "Examples", "Froglet", "syntax-policy", "main.flet");
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();

        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        Assert.True(result.IsSuccess, Format(result));
        using FletVirtualMachine vm = new(result.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal("apples 3\npears 5\n", output.ToString().Replace("\r\n", "\n"));
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private static FletPackage Package(string json, IReadOnlyList<string>? libraries = null)
    {
        FletPackageReadResult read = FletPackageJsonReader.Read(json, "test-package.json");
        Assert.True(read.IsSuccess, string.Join("; ", read.Errors));
        return read.Package! with { Libraries = libraries ?? [] };
    }

    private static FletCompilationResult CompileEmbedded(string source, params FletPackage[] packages)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddModule(new StandardFletModule(new StringWriter()), exposeGlobally: true)
            .UseBundledCatalog(EmptyCatalog);
        foreach (FletPackage package in packages)
            builder.AddPackage(package);
        return FletCompilation.Create(source, "policy-test.flet").Compile(builder.Build());
    }

    private static readonly FletBundledCatalog EmptyCatalog = FletBundledCatalog.Load([]);

    private static string Format(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private static string RepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !Directory.Exists(Path.Combine(directory, "Examples", "Froglet", "syntax-policy")))
            directory = Path.GetDirectoryName(directory);
        return directory ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private sealed class TemporaryProject : IDisposable
    {
        private TemporaryProject(string directory) => Directory = directory;

        private string Directory { get; }

        public static TemporaryProject Create(Dictionary<string, string> files)
        {
            string directory = Path.Combine(Path.GetTempPath(), $"froglet-syntax-policy-{Guid.NewGuid():N}");
            System.IO.Directory.CreateDirectory(directory);
            foreach ((string name, string text) in files)
                File.WriteAllText(Path.Combine(directory, name), text);
            return new TemporaryProject(directory);
        }

        public (FletCompilationResult Result, string Output) Run(string entry, params FletPackage[] packages) =>
            Run(entry, EmptyCatalog, packages);

        public (FletCompilationResult Result, string Output) Run(string entry, FletBundledCatalog catalog, params FletPackage[] packages)
        {
            StringWriter output = new();
            FletHostBuilder builder = new FletHostBuilder()
                .AddModule(new StandardFletModule(output), exposeGlobally: true)
                .UseBundledCatalog(catalog);
            foreach (FletPackage package in packages)
                builder.AddPackage(package);
            FletHost host = builder.Build();
            string path = Path.Combine(Directory, entry);
            FletCompilationResult result = FletCompilation.Create(File.ReadAllText(path), path).Compile(host);
            if (result.IsSuccess)
            {
                using FletVirtualMachine vm = new(result.Module!, host);
                Assert.True(vm.Execute().IsSuccess);
            }
            return (result, output.ToString());
        }

        public void Dispose()
        {
            try
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
