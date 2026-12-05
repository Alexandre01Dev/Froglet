using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

public sealed class ModuleProviderTests
{
    [Fact]
    public void Parse_AcceptsStringPathIncludeAndKeepsDottedForm()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            include "styles/main.kv" as s;
            include game.math as math;
            """);

        Assert.Empty(tree.Diagnostics);
        IncludeDeclarationSyntax path = Assert.IsType<IncludeDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.True(path.IsPathInclude);
        Assert.Equal("styles/main.kv", path.FilePath);
        Assert.Equal("s", path.Alias?.Text);
        Assert.Empty(path.PathSegments);
        IncludeDeclarationSyntax dotted = Assert.IsType<IncludeDeclarationSyntax>(tree.Root.Statements[1]);
        Assert.False(dotted.IsPathInclude);
        Assert.Equal("game.math", dotted.ModuleQualifiedName);
    }

    [Fact]
    public void Parse_ReportsEmptyIncludePath()
    {
        SyntaxTree tree = SyntaxTree.Parse("include \"\" as s;");

        Assert.Equal("FLET1190", Assert.Single(tree.Diagnostics).Code);
    }

    [Fact]
    public void Parse_StoresStrictHeaderWithoutSemantics()
    {
        SyntaxTree strict = SyntaxTree.Parse("""
            // edition header
            strict;
            Int strict = 1;
            """);
        SyntaxTree gradual = SyntaxTree.Parse("Int strict = 1;\nstrict = 2;");

        Assert.Empty(strict.Diagnostics);
        Assert.True(strict.IsStrict);
        Assert.Single(strict.Root.Statements);
        Assert.Empty(gradual.Diagnostics);
        Assert.False(gradual.IsStrict);
        Assert.Equal(2, gradual.Root.Statements.Count);
    }

    [Fact]
    public void Compile_ExposesStrictHeaderOnTheResult()
    {
        FletCompilationResult result = FletCompilation.Create("strict;\nInt value = 1;").Compile(CreateHost());

        Assert.True(result.IsSuccess, FormatDiagnostics(result));
        Assert.True(result.IsStrictSource);
        Assert.Equal(FletEdition.Gradual, result.Edition);
    }

    [Fact]
    public void Compile_IncludesConstantModuleByStringPath()
    {
        using TemporaryProject project = new();
        project.Write("styles/main.kv", """
            title = "Frog shop"
            columns = 3
            ratio = 1.5
            enabled = true
            card.padding = 12
            card.label = "Card"
            """);
        string entry = project.Write("main.flet", """
            include "styles/main.kv" as s;

            export String title = s.title;
            export Int columns = s.columns + 1;
            export Float ratio = s.ratio;
            export Bool enabled = s.enabled;
            export Int padding = s.card.padding;
            export Map<String, Any> card = s.card;
            export String label = s.card["label"];
            """);

        FletHost host = CreateHost();
        FletCompilationResult result = Compile(entry, host);

        Assert.True(result.IsSuccess, FormatDiagnostics(result));
        FletProviderModuleInfo info = Assert.Single(result.ProviderModules);
        Assert.False(info.IsGenerated);
        Assert.Equal(Path.Combine(project.RootPath, "styles", "main.kv"), info.FilePath);

        using FletVirtualMachine vm = new(result.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal("Frog shop", Global(vm, "title").AsString());
        Assert.Equal(4, Global(vm, "columns").AsInteger());
        Assert.Equal(1.5, Global(vm, "ratio").AsFloat());
        Assert.True(Global(vm, "enabled").AsBoolean());
        Assert.Equal(12, Global(vm, "padding").AsInteger());
        Assert.Equal("{padding: 12, label: Card}", Global(vm, "card").ToDisplayString());
        Assert.Equal("Card", Global(vm, "label").AsString());
    }

    [Fact]
    public void Compile_UsesDeclaredProviderTypesForStaticChecking()
    {
        using TemporaryProject project = new();
        project.Write("values.kv", "count = 3");
        string entry = project.Write("main.flet", """
            include "values.kv" as v;
            String text = v.count;
            """);

        FletCompilationResult result = Compile(entry, CreateHost());

        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1215", diagnostic.Code);
    }

    [Fact]
    public void Compile_ReportsUnknownConstantMemberWithSuggestion()
    {
        using TemporaryProject project = new();
        project.Write("styles.kv", """
            title = "x"
            card.padding = 12
            """);
        string entry = project.Write("main.flet", """
            include "styles.kv" as s;
            print(s.titel);
            print(s.card.margin);
            """);

        FletCompilationResult result = Compile(entry, CreateHost());

        Assert.False(result.IsSuccess);
        Assert.Equal(2, result.Diagnostics.Count);
        Diagnostic typo = result.Diagnostics[0];
        Assert.Equal("FLET1284", typo.Code);
        Assert.Contains("Did you mean 'title'?", typo.Message, StringComparison.Ordinal);
        Assert.Equal(entry, typo.FilePath);
        Assert.Equal(2, typo.Position.Line);
        Assert.Equal(9, typo.Position.Column);
        Diagnostic nested = result.Diagnostics[1];
        Assert.Equal("FLET1284", nested.Code);
        Assert.Contains("'s.card' has no member 'margin'", nested.Message, StringComparison.Ordinal);
        Assert.Contains("padding", nested.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_RejectsCallingOrAssigningConstantMembers()
    {
        using TemporaryProject project = new();
        project.Write("v.kv", "count = 3");
        string entry = project.Write("main.flet", """
            include "v.kv" as v;
            v.count();
            v.count = 4;
            """);

        FletCompilationResult result = Compile(entry, CreateHost());

        Assert.Equal(["FLET1285", "FLET1285"], result.Diagnostics.Select(diagnostic => diagnostic.Code));
    }

    [Fact]
    public void Compile_MapsProviderDiagnosticsToTheIncludedFile()
    {
        using TemporaryProject project = new();
        string kvPath = project.Write("broken.kv", """
            good = 1
            this line is wrong
            """);
        string entry = project.Write("main.flet", """
            include "broken.kv" as b;
            print(b.good);
            """);

        FletCompilationResult result = Compile(entry, CreateHost());

        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("KV001", diagnostic.Code);
        Assert.Equal(kvPath, diagnostic.FilePath);
        Assert.Equal(2, diagnostic.Position.Line);
        Assert.Equal(1, diagnostic.Position.Column);
        Assert.Equal("this line is wrong".Length, diagnostic.Span.Length);
    }

    [Fact]
    public void Compile_ReportsUnclaimedExtensionMissingAliasAndMissingFile()
    {
        using TemporaryProject project = new();
        project.Write("a.kv", "x = 1");
        project.Write("a.txt", "x");
        string entry = project.Write("main.flet", """
            include "a.txt" as t;
            include "a.kv";
            include "missing.kv" as m;
            """);

        FletCompilationResult result = Compile(entry, CreateHost());

        Assert.Equal(
            ["FLET1280", "FLET1281", "FLET1302"],
            result.Diagnostics.Select(diagnostic => diagnostic.Code));
        Assert.Contains("'.txt'", result.Diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains(".kv", result.Diagnostics[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_StringPathIncludeOfFletFileBehavesLikeDottedInclude()
    {
        using TemporaryProject project = new();
        project.Write("lib/math.flet", "export fun twice(value: Int): Int { return value * 2; }");
        string entry = project.Write("main.flet", """
            include "lib/math.flet" as m;
            export Int result = m.twice(21);
            """);

        FletHost host = CreateHost();
        FletCompilationResult result = Compile(entry, host);

        Assert.True(result.IsSuccess, FormatDiagnostics(result));
        using FletVirtualMachine vm = new(result.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal(42, Global(vm, "result").AsInteger());
    }

    [Fact]
    public void Compile_MaterialisesAFreshListAtEveryUse()
    {
        FletConstantModule module = new([
            new FletConstantExport(
                "items",
                FletConstantValue.FromList([FletConstantValue.FromInteger(1), FletConstantValue.FromInteger(2)]),
                "List<Int>",
                new TextSpan(0, 0))
        ]);
        using TemporaryProject project = new();
        project.Write("data.fixed", string.Empty);
        string entry = project.Write("main.flet", """
            include "data.fixed" as d;
            List<Int> first = d.items;
            first.add(3);
            export Int firstCount = first.length;
            export Int secondCount = d.items.length;
            """);

        FletHost host = CreateHost(builder => builder.AddSourceModuleProvider(new FixedProvider(".fixed", module)));
        FletCompilationResult result = Compile(entry, host);

        Assert.True(result.IsSuccess, FormatDiagnostics(result));
        using FletVirtualMachine vm = new(result.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal(3, Global(vm, "firstCount").AsInteger());
        Assert.Equal(2, Global(vm, "secondCount").AsInteger());
    }

    [Fact]
    public void HostBuilder_RejectsInvalidOrDuplicateProviders()
    {
        Assert.Throws<ArgumentException>(() =>
            new FletHostBuilder().AddSourceModuleProvider(new FixedProvider(".flet", new FletConstantModule([]))));
        Assert.Throws<InvalidOperationException>(() => new FletHostBuilder()
            .AddSourceModuleProvider(new KeyValueProvider())
            .AddSourceModuleProvider(new KeyValueProvider()));
        Assert.Throws<ArgumentException>(() =>
            new FletHostBuilder().AddManifestDirectiveProvider(new RecordingDirectiveProvider("include")));
        Assert.Throws<InvalidOperationException>(() => new FletHostBuilder()
            .AddGeneratedModuleProvider(new PagesProvider())
            .AddGeneratedModuleProvider(new PagesProvider()));
    }

    [Fact]
    public void Compile_TreatsGeneratedModuleAsSourceModuleAndCachesByInputs()
    {
        using TemporaryProject project = new();
        project.Write($"{FletProjectManifest.DefaultFileName}", "include std");
        project.Write("pages/home.page", "home");
        project.Write("pages/shop/cart.page", "cart");
        string entry = project.Write("main.flet", """
            include routes as r;
            import routes.home;

            export String home = home();
            export String cart = r.cart();
            """);
        PagesProvider pages = new();
        FletHost host = CreateHost(builder => builder.AddGeneratedModuleProvider(pages));

        FletCompilationResult first = Compile(entry, host);
        FletCompilationResult second = Compile(entry, host);

        Assert.True(first.IsSuccess, FormatDiagnostics(first));
        Assert.True(second.IsSuccess, FormatDiagnostics(second));
        Assert.Equal(1, pages.GenerateCount);
        FletProviderModuleInfo info = Assert.Single(first.ProviderModules);
        Assert.True(info.IsGenerated);
        Assert.Equal("routes", info.ModuleName);
        Assert.Equal("<generated:routes>", info.FilePath);
        Assert.Equal(["pages/**/*.page"], info.Inputs!.Patterns);

        using FletVirtualMachine vm = new(first.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal("/home", Global(vm, "home").AsString());
        Assert.Equal("/shop/cart", Global(vm, "cart").AsString());

        project.Write("pages/about.page", "about");
        FletCompilationResult third = Compile(entry, host);

        Assert.True(third.IsSuccess, FormatDiagnostics(third));
        Assert.Equal(2, pages.GenerateCount);
        Assert.NotEqual(info.Inputs.ContentHash, Assert.Single(third.ProviderModules).Inputs!.ContentHash);
    }

    [Fact]
    public void Compile_MapsGeneratedModuleDiagnosticsToItsVirtualPath()
    {
        using TemporaryProject project = new();
        project.Write("pages/bad page.page", "x");
        string entry = project.Write("main.flet", "include routes as r;");
        FletHost host = CreateHost(builder => builder.AddGeneratedModuleProvider(new PagesProvider()));

        FletCompilationResult result = Compile(entry, host);

        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Diagnostics);
        Assert.All(result.Diagnostics, diagnostic =>
        {
            Assert.Equal("<generated:routes>", diagnostic.FilePath);
            Assert.Equal(1, diagnostic.Position.Line);
        });
        Assert.Equal("FLET1103", result.Diagnostics[0].Code);
    }

    [Fact]
    public void Compile_ReportsGeneratedModuleFailureAtTheRequestingInclude()
    {
        using TemporaryProject project = new();
        project.Write("pages/home.page", "FAIL");
        string entry = project.Write("main.flet", "\ninclude routes as r;");
        FletHost host = CreateHost(builder => builder.AddGeneratedModuleProvider(new PagesProvider()));

        FletCompilationResult result = Compile(entry, host);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("RT001", diagnostic.Code);
        Assert.Equal(entry, diagnostic.FilePath);
        Assert.Equal(2, diagnostic.Position.Line);
    }

    [Fact]
    public void GeneratedModuleInputs_MatchGlobsAndHashContent()
    {
        using TemporaryProject project = new();
        project.Write("pages/a.page", "a");
        project.Write("pages/deep/b.page", "b");
        project.Write("pages/c.txt", "c");

        IReadOnlyList<string> files = FletGeneratedModuleInputs.MatchFiles(project.RootPath, ["pages/**/*.page"]);
        string before = FletGeneratedModuleInputs.FromFiles(project.RootPath, ["pages/**/*.page"]).ContentHash;
        project.Write("pages/a.page", "changed");
        string after = FletGeneratedModuleInputs.FromFiles(project.RootPath, ["pages/**/*.page"]).ContentHash;

        Assert.Equal(["pages/a.page", "pages/deep/b.page"], files);
        Assert.NotEqual(before, after);
    }

    [Fact]
    public void Manifest_ParsesEditionAndDefaultsToGradual()
    {
        FletProjectManifestResult strict = FletProjectManifest.Parse("include std\nedition strict;");
        FletProjectManifestResult gradual = FletProjectManifest.Parse("edition gradual");
        FletProjectManifestResult none = FletProjectManifest.Parse("include std");

        Assert.True(strict.IsSuccess, FormatDiagnostics(strict.Diagnostics));
        Assert.Equal(FletEdition.Strict, strict.Manifest!.Edition);
        Assert.Equal(FletEdition.Gradual, gradual.Manifest!.Edition);
        Assert.Equal(FletEdition.Gradual, none.Manifest!.Edition);
    }

    [Theory]
    [InlineData("edition", "FLET1509")]
    [InlineData("edition loose", "FLET1509")]
    [InlineData("edition strict extra", "FLET1509")]
    [InlineData("edition strict\nedition gradual", "FLET1510")]
    public void Manifest_ReportsInvalidEdition(string text, string code)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text);

        Assert.False(result.IsSuccess);
        Assert.Equal(code, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void Manifest_PassesClaimedDirectivesToTheirProvider()
    {
        RecordingDirectiveProvider web = new("web");
        const string text = "include std\nweb route /  app.flet hydrate # comment\n\nweb out dist/;\n";

        FletProjectManifestResult result = FletProjectManifest.Parse(text, $"{FletProjectManifest.DefaultFileName}", [web]);

        Assert.True(result.IsSuccess, FormatDiagnostics(result.Diagnostics));
        Assert.True(result.Manifest!.TryGetDirective("web", out RecordedDirectives? recorded));
        Assert.Equal(2, recorded!.Lines.Count);
        FletManifestDirective route = recorded.Lines[0];
        Assert.Equal(2, route.Line);
        Assert.Equal(["web", "route", "/", "app.flet", "hydrate"], route.Tokens.Select(token => token.Text));
        Assert.Equal("app.flet", text.Substring(route.Tokens[3].Span.Start, route.Tokens[3].Span.Length));
        Assert.Equal(["out", "dist/"], recorded.Lines[1].Arguments.Select(token => token.Text));
        Assert.Equal(4, recorded.Lines[1].Line);
    }

    [Fact]
    public void Manifest_InvokesProvidersWithoutLinesAndKeepsUnclaimedWordsAsErrors()
    {
        RecordingDirectiveProvider server = new("server");

        FletProjectManifestResult claimedNone = FletProjectManifest.Parse("include std", "p.fletproj", [server]);
        FletProjectManifestResult unclaimed = FletProjectManifest.Parse("db url x", "p.fletproj", [server]);

        Assert.True(claimedNone.IsSuccess);
        Assert.True(claimedNone.Manifest!.TryGetDirective("server", out RecordedDirectives? recorded));
        Assert.Empty(recorded!.Lines);
        Assert.Equal("FLET1501", Assert.Single(unclaimed.Diagnostics).Code);
    }

    [Fact]
    public void Manifest_MapsDirectiveProviderDiagnosticsToTheManifest()
    {
        RecordingDirectiveProvider web = new("web") { RejectWord = "bogus" };

        FletProjectManifestResult result = FletProjectManifest.Parse(
            "include std\nweb bogus value\n",
            $"{FletProjectManifest.DefaultFileName}",
            [web]);

        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("LF3999", diagnostic.Code);
        Assert.Equal($"{FletProjectManifest.DefaultFileName}", diagnostic.FilePath);
        Assert.Equal(2, diagnostic.Position.Line);
        Assert.Equal(5, diagnostic.Position.Column);
    }

    [Fact]
    public void Compile_ExposesDirectiveObjectsAndEditionFromTheHostProviders()
    {
        using TemporaryProject project = new();
        project.Write($"{FletProjectManifest.DefaultFileName}", "include std\nedition strict\nweb out dist/\n");
        string entry = project.Write("main.flet", "Int value = 1;");
        RecordingDirectiveProvider web = new("web");

        FletCompilationResult withProvider = Compile(entry, CreateHost(builder => builder.AddManifestDirectiveProvider(web)));
        FletCompilationResult withoutProvider = Compile(entry, CreateHost());

        Assert.True(withProvider.IsSuccess, FormatDiagnostics(withProvider));
        Assert.Equal(FletEdition.Strict, withProvider.Edition);
        Assert.True(withProvider.TryGetManifestDirective("web", out RecordedDirectives? recorded));
        Assert.Single(recorded!.Lines);
        Assert.Equal("FLET1501", Assert.Single(withoutProvider.Diagnostics).Code);
    }

    [Fact]
    public void Compile_RequiresBoolInIfExpressionsWhenTheProjectEditionIsStrict()
    {
        using TemporaryProject project = new();
        project.Write($"{FletProjectManifest.DefaultFileName}", "include std\nedition strict\n");
        string entry = project.Write("main.flet", "var result = if (1) 2 else 3;");

        FletCompilationResult result = Compile(entry, CreateHost());

        Assert.False(result.IsSuccess);
        Assert.Equal(FletEdition.Strict, result.Edition);
        Assert.Equal("FLET1801", Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void SyntaxAnalysis_UsesHostDirectiveProviders()
    {
        using TemporaryProject project = new();
        project.Write($"{FletProjectManifest.DefaultFileName}", "include std\nweb out dist/\n");
        string entry = project.Write("main.flet", "Int value = 1;");
        FletHost host = CreateHost(builder => builder.AddManifestDirectiveProvider(new RecordingDirectiveProvider("web")));

        FletParseResult parse = FletSyntaxAnalysis.Parse("Int value = 1;", entry, host);

        Assert.Empty(parse.Diagnostics);
        Assert.NotNull(parse.Manifest);
    }

    [Fact]
    public void ExampleManifests_ParseAsBeforeAndWebLinesNeedAProvider()
    {
        string root = FindRepositoryRoot();
        string[] manifests = Directory.GetFiles(Path.Combine(root, "Examples"), $"{FletProjectManifest.DefaultFileName}", SearchOption.AllDirectories);
        Assert.NotEmpty(manifests);

        foreach (string manifestPath in manifests)
        {
            string text = File.ReadAllText(manifestPath);
            bool hasWebLines = text.Split('\n').Any(line => line.TrimStart().StartsWith("web ", StringComparison.Ordinal));
            FletProjectManifestResult plain = FletProjectManifest.Parse(text, manifestPath);
            FletProjectManifestResult withWeb = FletProjectManifest.Parse(
                text,
                manifestPath,
                [new RecordingDirectiveProvider("web")]);

            Assert.True(withWeb.IsSuccess, manifestPath + ": " + FormatDiagnostics(withWeb.Diagnostics));
            Assert.Equal(FletEdition.Gradual, withWeb.Manifest!.Edition);
            if (hasWebLines)
            {
                Assert.All(plain.Diagnostics, diagnostic => Assert.Equal("FLET1501", diagnostic.Code));
                Assert.NotEmpty(plain.Diagnostics);
                continue;
            }

            Assert.True(plain.IsSuccess, manifestPath + ": " + FormatDiagnostics(plain.Diagnostics));
            Assert.Equal(plain.Manifest!.AutoIncludes, withWeb.Manifest.AutoIncludes);
            Assert.Equal(plain.Manifest.PackageReferences, withWeb.Manifest.PackageReferences);
            Assert.Equal(plain.Manifest.Startup, withWeb.Manifest.Startup);
            Assert.Equal(
                plain.Manifest.AuthorizedFeatures.Select(feature => (feature.Name, feature.Permissions)),
                withWeb.Manifest.AuthorizedFeatures.Select(feature => (feature.Name, feature.Permissions)));
        }
    }

    private static FletCompilationResult Compile(string filePath, FletHost host) =>
        FletCompilation.Create(File.ReadAllText(filePath), filePath).Compile(host);

    private static FletValue Global(FletVirtualMachine vm, string name)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue value), $"Global '{name}' is missing.");
        return value;
    }

    private static FletHost CreateHost(Action<FletHostBuilder>? configure = null)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddSourceModuleProvider(new KeyValueProvider());
        configure?.Invoke(builder);
        return builder.Build();
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        FormatDiagnostics(result.Diagnostics);

    private static string FormatDiagnostics(IEnumerable<Diagnostic> diagnostics) =>
        string.Join(Environment.NewLine, diagnostics.Select(diagnostic => diagnostic.ToString()));

    private static string FindRepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory, "Examples", "Froglet")))
                return directory;
            directory = Path.GetDirectoryName(directory);
        }
        throw new DirectoryNotFoundException("Repository root with Examples/Froglet was not found.");
    }

    /// <summary>A fake ".kv" format: <c>key = value</c> lines; dotted keys nest; quoted values are strings.</summary>
    private sealed class KeyValueProvider : IFletSourceModuleProvider
    {
        public IReadOnlyList<string> Extensions { get; } = [".kv"];

        public FletSourceModuleResult Load(FletSourceModuleRequest request)
        {
            List<FletProviderDiagnostic> diagnostics = [];
            List<(string[] Path, FletConstantValue Value, string Type, TextSpan Span)> entries = [];
            int lineStart = 0;
            foreach (string rawLine in request.Text.Split('\n'))
            {
                string line = rawLine.TrimEnd('\r');
                int equals = line.IndexOf('=');
                if (line.Trim().Length > 0)
                {
                    TextSpan span = new(lineStart, line.Length);
                    if (equals < 0)
                    {
                        diagnostics.Add(new FletProviderDiagnostic("KV001", "Expected 'key = value'.", span));
                    }
                    else
                    {
                        string key = line[..equals].Trim();
                        string raw = line[(equals + 1)..].Trim();
                        (FletConstantValue value, string type) = ParseValue(raw);
                        entries.Add((key.Split('.'), value, type, span));
                    }
                }
                lineStart += rawLine.Length + 1;
            }

            if (diagnostics.Count > 0)
                return FletSourceModuleResult.Failure(diagnostics);
            return FletSourceModuleResult.Success(new FletConstantModule(Build(entries, 0)));
        }

        private static IEnumerable<FletConstantExport> Build(
            IEnumerable<(string[] Path, FletConstantValue Value, string Type, TextSpan Span)> entries,
            int depth)
        {
            foreach (IGrouping<string, (string[] Path, FletConstantValue Value, string Type, TextSpan Span)> group in
                     entries.GroupBy(entry => entry.Path[depth]))
            {
                var leaf = group.FirstOrDefault(entry => entry.Path.Length == depth + 1);
                if (leaf.Path is not null)
                {
                    yield return new FletConstantExport(group.Key, leaf.Value, leaf.Type, leaf.Span);
                    continue;
                }
                yield return new FletConstantExport(
                    group.Key,
                    null,
                    "Map<String, Any>",
                    group.First().Span,
                    Build(group, depth + 1).ToArray());
            }
        }

        private static (FletConstantValue Value, string Type) ParseValue(string raw)
        {
            if (raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"')
                return (FletConstantValue.FromString(raw[1..^1]), "String");
            if (long.TryParse(raw, out long integer))
                return (FletConstantValue.FromInteger(integer), "Int");
            if (double.TryParse(raw, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double number))
                return (FletConstantValue.FromFloat(number), "Float");
            if (raw is "true" or "false")
                return (FletConstantValue.FromBoolean(raw == "true"), "Bool");
            return (FletConstantValue.FromString(raw), "String");
        }
    }

    private sealed class FixedProvider(string extension, FletConstantModule module) : IFletSourceModuleProvider
    {
        public IReadOnlyList<string> Extensions { get; } = [extension];

        public FletSourceModuleResult Load(FletSourceModuleRequest request) => FletSourceModuleResult.Success(module);
    }

    /// <summary>Generates <c>routes</c>: one exported function per <c>pages/**/*.page</c> file.</summary>
    private sealed class PagesProvider : IFletGeneratedModuleProvider
    {
        private static readonly string[] Patterns = ["pages/**/*.page"];

        public string ModuleName => "routes";

        public int GenerateCount { get; private set; }

        public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
            FletGeneratedModuleInputs.FromFiles(context.RootDirectory, Patterns);

        public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context)
        {
            GenerateCount++;
            System.Text.StringBuilder source = new();
            foreach (string file in FletGeneratedModuleInputs.MatchFiles(context.RootDirectory, Patterns))
            {
                if (File.ReadAllText(Path.Combine(context.RootDirectory!, file)) == "FAIL")
                {
                    return FletGeneratedModuleResult.Failure([
                        new FletProviderDiagnostic("RT001", $"Page '{file}' cannot be routed.", new TextSpan(0, 0))
                    ]);
                }
                string route = "/" + file["pages/".Length..^".page".Length];
                string name = Path.GetFileNameWithoutExtension(file);
                source.Append($"export fun {name}(): String {{ return \"{route}\"; }}\n");
            }
            return FletGeneratedModuleResult.Success(source.ToString());
        }
    }

    private sealed record RecordedDirectives(IReadOnlyList<FletManifestDirective> Lines);

    private sealed class RecordingDirectiveProvider(string keyword) : IFletManifestDirectiveProvider
    {
        public string Keyword { get; } = keyword;

        public string? RejectWord { get; init; }

        public FletManifestDirectiveResult Parse(
            FletManifestDirectiveContext context,
            IReadOnlyList<FletManifestDirective> directives)
        {
            List<FletProviderDiagnostic> diagnostics = [];
            foreach (FletManifestDirective directive in directives)
            {
                FletManifestToken? rejected = directive.Arguments.FirstOrDefault(token => token.Text == RejectWord);
                if (rejected is not null)
                    diagnostics.Add(new FletProviderDiagnostic("LF3999", $"Unknown '{rejected.Text}'.", rejected.Span));
            }
            return new FletManifestDirectiveResult(new RecordedDirectives(directives), diagnostics);
        }
    }

    private sealed class TemporaryProject : IDisposable
    {
        public TemporaryProject()
        {
            RootPath = Path.Combine(Path.GetTempPath(), $"froglet-providers-{Guid.NewGuid():N}");
            Directory.CreateDirectory(RootPath);
        }

        public string RootPath { get; }

        public string Write(string relativePath, string source)
        {
            string filePath = Path.Combine(RootPath, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            File.WriteAllText(filePath, source);
            return filePath;
        }

        public void Dispose()
        {
            Directory.Delete(RootPath, recursive: true);
        }
    }
}
