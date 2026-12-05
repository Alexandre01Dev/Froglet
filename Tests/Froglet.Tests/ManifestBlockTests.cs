using Froglet.Diagnostics;
using Froglet.ProjectSystem;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

/// <summary>The project block of froglet.fletproj (Docs/MANIFEST.md): parsing, positions, lowering, migration.</summary>
public sealed class ManifestBlockTests
{
    private static string Format(IEnumerable<Diagnostic> diagnostics) =>
        string.Join("\n", diagnostics.Select(diagnostic => $"{diagnostic.Code} {diagnostic.Position.Line}:{diagnostic.Position.Column} {diagnostic.Message}"));

    private static FletProjectManifest ParseOk(string text, IReadOnlyList<IFletManifestDirectiveProvider>? providers = null)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text, "froglet.fletproj", providers);
        Assert.True(result.IsSuccess, Format(result.Diagnostics));
        Assert.Equal(FletManifestFormat.Block, result.Format);
        return result.Manifest!;
    }

    private static Diagnostic ParseError(string text, string code)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text);
        Assert.False(result.IsSuccess);
        return Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    /// <summary>The text a diagnostic underlines.</summary>
    private static string Underlined(string text, Diagnostic diagnostic) => text.Substring(diagnostic.Span.Start, diagnostic.Span.Length);

    private sealed class Recorder(string keyword) : IFletManifestDirectiveProvider
    {
        public List<FletManifestDirective> Lines { get; } = [];

        public string Keyword { get; } = keyword;

        public FletManifestDirectiveResult Parse(FletManifestDirectiveContext context, IReadOnlyList<FletManifestDirective> directives)
        {
            Lines.AddRange(directives);
            return new FletManifestDirectiveResult(directives.Count);
        }
    }

    [Fact]
    public void TheDecisionsExampleReads()
    {
        const string text = """
            project ecs {
                version     = "0.1.0"
                froglet     = "0.1"
                description = "An entity-component-system in pure Froglet"
                dependencies { json = "^1.2.0" }
                forbid net, process
            }
            """;
        // forbid's meaning belongs to session froglet-caps-mods; here a host stands in for it, to show what it receives.
        Recorder forbid = new("forbid");
        FletProjectManifest manifest = ParseOk(text, [forbid]);

        Assert.Equal(FletManifestFormat.Block, manifest.Format);
        Assert.Equal("ecs", manifest.Package.Name);
        Assert.Equal("0.1.0", manifest.Package.Version!.ToString());
        Assert.Equal(new Version(0, 1), manifest.Package.FrogletVersion);
        Assert.Equal("An entity-component-system in pure Froglet", manifest.Package.Description);
        FletProjectDependency json = Assert.Single(manifest.Dependencies);
        Assert.Equal(("json", "^1.2.0"), (json.Name, json.Range.Text));
        Assert.Equal(5, json.Line);

        FletManifestDirective line = Assert.Single(forbid.Lines);
        Assert.Equal(["forbid", "net", "process"], line.Tokens.Select(token => token.Text));
        Assert.Equal("process", text.Substring(line.Tokens[2].Span.Start, line.Tokens[2].Span.Length));
        Assert.Equal(6, line.Line);
    }

    [Fact]
    public void EverySettingOfTheLineFormatHasAPlace()
    {
        const string block = """
            // A file header comment.
            project weather {
                version      = "1.2.0"
                froglet      = "0.1"
                description  = "Weather forecasts for your games"
                license      = "MIT"
                authors      = ["Ada Lovelace", "Grace Hopper"]
                repository   = "https://example.org/weather"
                keywords     = ["weather", "game"]
                registry     = "http://localhost:4873"
                edition      = strict
                capabilities net, ffi
                upstream { url = "https://sqlite.org/2024/sqlite-amalgamation-3460000.zip", version = "3.46.0" }

                include std, core
                features { core.ecs = [runtime, compiler], core.ui = [] }
                extensions = ["ext/units"]
                startup { file = "Scripts/Game.flet", function = main }
                blackbox { enabled = true, hitch = 33.4 }

                dependencies {
                    json = "^1.2.0"
                    text = ">=0.3.0 <0.5.0"
                    tools = "git+https://example.org/tools.git@v1.0.0"
                }

                native m, kernel32
                native sqlite3 {
                    osx-arm64 = "native/osx-arm64/libsqlite3.dylib"
                    win-x64   = "native/win-x64/sqlite3.dll"
                    linux-x64 { url = "https://example.org/libsqlite3.so", sha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef" }
                }
                native fnv { source = "csrc", files = ["fnv1a.c", "extra.cpp"], defines = ["FNV_WIDE=1", "FAST"] }
                native rfnv { cargo = "crate" }

                platforms desktop, mobile
                capability location "Shows the weather where you are." approximate
                capability process
                app { id = "dev.froglet.weather", title = "Weather", orientation = [portrait, landscape], scheme = ["weather", "wx"] }
                android { min-os = 30 }
            }
            """;
        const string lines = """
            name weather
            version      1.2.0
            froglet      0.1
            description  Weather forecasts for your games
            license      MIT
            author       Ada Lovelace
            author       Grace Hopper
            repository   https://example.org/weather
            keywords     weather game
            registry     http://localhost:4873
            edition strict
            capabilities net ffi
            upstream https://sqlite.org/2024/sqlite-amalgamation-3460000.zip 3.46.0
            include std
            include core
            feature core.ecs runtime compiler
            feature core.ui
            package ext/units
            startup Scripts/Game.flet function main
            blackbox on hitch 33.4
            dependency json ^1.2.0
            dependency text >=0.3.0 <0.5.0
            dependency tools git+https://example.org/tools.git@v1.0.0
            native m
            native kernel32
            native sqlite3 osx-arm64 native/osx-arm64/libsqlite3.dylib
            native sqlite3 win-x64 native/win-x64/sqlite3.dll
            native sqlite3 linux-x64 https://example.org/libsqlite3.so sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef
            native fnv source csrc fnv1a.c extra.cpp -DFNV_WIDE=1 -DFAST
            native rfnv cargo crate
            platforms desktop mobile
            capability location "Shows the weather where you are." approximate
            capability process
            app id dev.froglet.weather
            app title "Weather"
            app orientation portrait landscape
            app scheme weather
            app scheme wx
            android min-os 30
            """;
        FletProjectManifest fromBlock = ParseOk(block);
        FletProjectManifestResult fromLines = FletProjectManifest.Parse(lines);
        Assert.True(fromLines.IsSuccess, Format(fromLines.Diagnostics));
        Assert.Equal(FletManifestFormat.Lines, fromLines.Format);
        Assert.Equal(FletManifestMigration.Fingerprint(fromLines.Manifest!), FletManifestMigration.Fingerprint(fromBlock));
        Assert.Equal("weather", fromBlock.Package.Name);
        Assert.Equal(["std", "core"], fromBlock.AutoIncludes);
        Assert.Equal(33.4, fromBlock.Blackbox.HitchMs);
        Assert.Equal("Shows the weather where you are.", fromBlock.Platforms.FindCapability("location")!.Reason);
        Assert.Equal(["weather", "wx"], fromBlock.Platforms.SettingValues("app", "scheme"));
    }

    [Fact]
    public void ProjectWithoutANameIsAnApplication()
    {
        FletProjectManifest manifest = ParseOk("project {\n    include std\n    startup = \"main.flet\"\n}\n");
        Assert.Null(manifest.Package.Name);
        Assert.Equal(["std"], manifest.AutoIncludes);
        Assert.Equal(FletProjectStartupKind.Root, manifest.Startup!.Kind);
    }

    [Fact]
    public void CommentsBlankLinesAndSeparatorsAreAccepted()
    {
        FletProjectManifest manifest = ParseOk("""
            /* header */
            project demo { // trailing
                version = "1.0.0"; froglet = "0.1"

                /* a block comment */ include std
                dependencies {
                    json = "^1.2.0",  // a comma
                    text = "~0.3"
                }
                keywords = [
                    "a",
                    "b",
                ]
            }
            // after
            """);
        Assert.Equal(["json", "text"], manifest.Dependencies.Select(dependency => dependency.Name));
        Assert.Equal(["a", "b"], manifest.Package.Keywords);
    }

    [Theory]
    [InlineData("project demo {\n    version = 1.2.0\n}", "FLET1524", "1.2.0")]
    [InlineData("project demo {\n    version = \"x.y\"\n}", "FLET1514", "\"x.y\"")]
    [InlineData("project demo {\n    dependencies { json = \"^^1\" }\n}", "FLET1516", "\"^^1\"")]
    [InlineData("project demo {\n    froglet = 0.1\n}", "FLET1524", "0.1")]
    [InlineData("project demo {\n    description = \"x ${1 + 1}\"\n}", "FLET1522", "\"x ${1 + 1}\"")]
    [InlineData("project demo {\n    # old comment\n}", "FLET1522", "#")]
    [InlineData("project demo {\n    version = \"1.0.0\" froglet = \"0.1\"\n}", "FLET1522", "froglet")]
    [InlineData("project demo {\n    dependencies = { json = \"1\" }\n}", "FLET1522", "{")]
    [InlineData("project demo {\n    dependency json \"^1.2.0\"\n}", "FLET1524", "dependency")]
    [InlineData("project demo {\n    name = \"x\"\n}", "FLET1524", "name")]
    [InlineData("project demo {\n    include std\n}\ninclude core", "FLET1522", "include")]
    [InlineData("project demo {\n    native sqlite3 { mars-x64 = \"a.so\" }\n}", "FLET1512", "\"a.so\"")]
    [InlineData("project demo {\n    include std\n    include std\n}", "FLET1502", "std")]
    [InlineData("project demo {\n    mystery = 1\n}", "FLET1501", "mystery")]
    [InlineData("project demo {\n    startup { file = \"a.flet\", function = f, event = e }\n}", "FLET1524", "event")]
    [InlineData("project demo {\n    native fnv { files = [\"a.c\"] }\n}", "FLET1524", "files")]
    [InlineData("project demo {\n    native lib { win-x64 { url = \"https://x/a.dll\" } }\n}", "FLET1524", "win-x64")]
    [InlineData("project demo {\n    capability camera\n    platforms ios\n    app { orientation = [sideways] }\n}", "FLET4211", "sideways")]
    public void ErrorsPointAtTheValue(string text, string code, string underlined)
    {
        Diagnostic diagnostic = ParseError(text, code);
        Assert.Equal(underlined, Underlined(text, diagnostic));
    }

    [Fact]
    public void AMissingBraceIsReportedAtTheOpeningBrace()
    {
        const string text = "project demo {\n    dependencies {\n        json = \"1.0.0\"\n";
        Diagnostic diagnostic = ParseError(text, "FLET1522");
        Assert.Equal(2, diagnostic.Position.Line);
        Assert.Equal("{", Underlined(text, diagnostic));
    }

    [Fact]
    public void BlocksNestAtMostEightDeep()
    {
        string text = "project demo {\n    web " + string.Concat(Enumerable.Repeat("a { ", 8)) + string.Concat(Enumerable.Repeat("} ", 8)) + "\n}";
        ParseError(text, "FLET1525");
    }

    [Fact]
    public void AnOversizedManifestIsRefusedBeforeLexing()
    {
        string text = "project demo {\n    description = \"" + new string('a', FletManifestSyntax.MaxTextLength) + "\"\n}";
        ParseError(text, "FLET1525");
    }

    [Fact]
    public void AnOversizedListIsRefused()
    {
        string text = "project demo {\n    keywords = [" + string.Join(", ", Enumerable.Repeat("\"a\"", FletManifestSyntax.MaxListItems + 1)) + "]\n}";
        ParseError(text, "FLET1525");
    }

    [Fact]
    public void HostWordsReachTheirProviderAsLines()
    {
        Recorder web = new("web");
        ParseOk("""
            project site {
                web route "/" index
                web { target = static, port = 8080 }
                web = "single"
            }
            """, [web]);
        Assert.Equal(
            ["web route / index", "web target static", "web port 8080", "web single"],
            web.Lines.Select(line => string.Join(' ', line.Tokens.Select(token => token.Text))));
    }

    [Fact]
    public void TolerantReadingSkipsHostWordsOfAPackage()
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest("project lib {\n    web route \"/\" index\n}");
        Assert.True(result.IsSuccess, Format(result.Diagnostics));
    }

    [Theory]
    [InlineData("project demo {}", true)]
    [InlineData("  // c\n# c\n/* c */ project{}", true)]
    [InlineData("project\n{\n}", true)]
    [InlineData("projectx {}", false)]
    [InlineData("include std", false)]
    [InlineData("", false)]
    public void TheFormatIsToldApartByItsFirstWord(string text, bool block) =>
        Assert.Equal(block, FletManifestSyntax.IsBlock(text));

    [Fact]
    public void ProjectCannotBeClaimedByAHost()
    {
        Assert.False(FletProjectManifestLoader.IsClaimableKeyword("project"));
        Assert.False(FletProjectManifestLoader.IsClaimableKeyword("dependencies"));
    }

    // ---------------------------------------------------------------- migration

    [Fact]
    public void MigrationKeepsCommentsAndGroupsLines()
    {
        const string old = """
            # froglet.fletproj — a header.
            name        weather       # the import root
            version     1.2.0
            froglet     0.1
            description Weather forecasts for your games

            include std
            startup main.flet root

            # Dependencies, added by 'frog add <package>':
            dependency json   ^1.2.0  # parser
            # text helpers
            dependency text   >=0.3.0 <0.5.0
            native sqlite3 osx-arm64  native/osx-arm64/libsqlite3.dylib
            native sqlite3 win-x64    native/win-x64/sqlite3.dll
            blackbox off
            """;
        FletManifestMigrationResult result = FletManifestMigration.Migrate(old);
        Assert.True(result.IsSuccess, result.Error + Format(result.Diagnostics));
        Assert.True(result.Changed);
        Assert.Equal("""
            // froglet.fletproj — a header.
            project weather {  // the import root
                version     = "1.2.0"
                froglet     = "0.1"
                description = "Weather forecasts for your games"

                include std
                startup = "main.flet"

                // Dependencies, added by 'frog add <package>':
                dependencies {
                    json = "^1.2.0"  // parser
                    // text helpers
                    text = ">=0.3.0 <0.5.0"
                }
                native sqlite3 {
                    osx-arm64 = "native/osx-arm64/libsqlite3.dylib"
                    win-x64   = "native/win-x64/sqlite3.dll"
                }
                blackbox { enabled = false }
            }

            """.ReplaceLineEndings("\n"), result.Text!.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void MigrationKeepsCrLfAndIsIdempotent()
    {
        FletManifestMigrationResult first = FletManifestMigration.Migrate("include std\r\ndependency json 1.0.0\r\n");
        Assert.True(first.IsSuccess, first.Error);
        Assert.Contains("\r\n", first.Text!);
        Assert.DoesNotContain("\n", first.Text!.Replace("\r\n", ""));
        FletManifestMigrationResult second = FletManifestMigration.Migrate(first.Text!);
        Assert.False(second.Changed);
        Assert.Equal(first.Text, second.Text);
    }

    [Fact]
    public void MigrationRefusesAnInvalidManifest()
    {
        FletManifestMigrationResult result = FletManifestMigration.Migrate("version not-a-version\n");
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1514");
    }

    [Fact]
    public void MigrationQuotesWhatIsNotAName()
    {
        FletManifestMigrationResult result = FletManifestMigration.Migrate(
            "description Paths like C:\\x and \"quotes\" and ${braces}\nweb route /api/{id} handler.run 8080\nnative \"libs/mylib.so\"\n");
        Assert.True(result.IsSuccess, result.Error + Format(result.Diagnostics));
        Assert.Contains("description = \"Paths like C:\\\\x and \\\"quotes\\\" and \\${braces}\"", result.Text);
        Assert.Contains("web route \"/api/{id}\" handler.run 8080", result.Text);
    }

    [Fact]
    public void TheLineFormatWarningPointsAtTheFirstDirective()
    {
        const string text = "# header\n\ninclude std\n";
        Diagnostic warning = FletManifestMigration.LineFormatWarning(text, "froglet.fletproj")!;
        Assert.Equal("FLET1523", warning.Code);
        Assert.Equal(FletDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal("include std", Underlined(text, warning));
        Assert.Null(FletManifestMigration.LineFormatWarning("project {}", "froglet.fletproj"));
    }

    /// <summary>Every manifest of this repository converts, and reads back as the same manifest.</summary>
    [Fact]
    public void EveryManifestOfTheRepositoryMigrates()
    {
        string root = RepositoryRoot();
        List<string> failures = [];
        int converted = 0;
        foreach (string path in Directory.EnumerateFiles(root, "froglet.fletproj", SearchOption.AllDirectories))
        {
            if (path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
                path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                path.Contains("node_modules"))
                continue;
            string text = File.ReadAllText(path);
            FletManifestMigrationResult result = FletManifestMigration.Migrate(text, path);
            if (!result.IsSuccess)
            {
                // A conformance case may hold a manifest that is wrong on purpose; it must be wrong before too.
                if (result.Diagnostics.Count > 0 && path.Contains("Conformance"))
                    continue;
                failures.Add($"{Path.GetRelativePath(root, path)}: {result.Error} {Format(result.Diagnostics)}");
                continue;
            }
            converted++;
            int comments = text.Split('\n').Count(line => line.Contains('#'));
            int kept = result.Text!.Split('\n').Count(line => line.Contains("//"));
            if (kept < comments)
                failures.Add($"{Path.GetRelativePath(root, path)}: {comments} comments before, {kept} after");
            Assert.False(FletManifestMigration.Migrate(result.Text, path).Changed);
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
        Assert.True(converted > 20, $"only {converted} manifests found under {root}");
    }

    // ───────────────────────────── frog add / frog remove on the block ─────────────────────────────

    [Theory]
    [InlineData("project app {\n    dependencies { }\n}\n", "project app {\n    dependencies { json = \"^1.2.0\" }\n}\n")]
    [InlineData("project app {\n    dependencies {}\n}\n", "project app {\n    dependencies { json = \"^1.2.0\" }\n}\n")]
    [InlineData("project app {\n    dependencies { text = \"1.0.0\" }\n}\n",
        "project app {\n    dependencies { text = \"1.0.0\", json = \"^1.2.0\" }\n}\n")]
    [InlineData("project app {\n    dependencies {\n        text = \"1.0.0\"  // ui\n    }\n}\n",
        "project app {\n    dependencies {\n        text = \"1.0.0\"  // ui\n        json = \"^1.2.0\"\n    }\n}\n")]
    [InlineData("project app {\n    version = \"1.0.0\"\n}\n",
        "project app {\n    version = \"1.0.0\"\n    dependencies { json = \"^1.2.0\" }\n}\n")]
    [InlineData("project app { version = \"1.0.0\" }", "project app { version = \"1.0.0\"\n    dependencies { json = \"^1.2.0\" }\n}")]
    [InlineData("project app {\r\n    dependencies {\r\n        json = \"^1.0.0\" // parser\r\n    }\r\n}\r\n",
        "project app {\r\n    dependencies {\r\n        json = \"^1.2.0\" // parser\r\n    }\r\n}\r\n")]
    public void AddingADependencyEditsTheBlockInPlace(string before, string after)
    {
        string edited = Packages.FrogManifestEditor.SetDependency(before, "json", "^1.2.0");
        Assert.Equal(after, edited);
        Assert.Equal("^1.2.0", ParseOk(edited).Package.Dependencies.Single(dependency => dependency.Name == "json").Range.ToString());
    }

    [Theory]
    [InlineData("project app {\n    dependencies { json = \"^1.2.0\" }\n}\n", "project app {\n    dependencies { }\n}\n")]
    [InlineData("project app {\n    dependencies { json = \"^1.2.0\", text = \"1.0.0\" }\n}\n",
        "project app {\n    dependencies { text = \"1.0.0\" }\n}\n")]
    [InlineData("project app {\n    dependencies { text = \"1.0.0\", json = \"^1.2.0\" }\n}\n",
        "project app {\n    dependencies { text = \"1.0.0\" }\n}\n")]
    [InlineData("project app {\n    dependencies {\n        json = \"^1.2.0\"  // parser\n        text = \"1.0.0\"\n    }\n}\n",
        "project app {\n    dependencies {\n        text = \"1.0.0\"\n    }\n}\n")]
    public void RemovingADependencyKeepsTheRest(string before, string after)
    {
        string edited = Packages.FrogManifestEditor.RemoveDependency(before, "json", out bool removed);
        Assert.True(removed);
        Assert.Equal(after, edited);
        ParseOk(edited);
        Assert.Equal(edited, Packages.FrogManifestEditor.RemoveDependency(edited, "json", out bool again));
        Assert.False(again);
    }

    [Fact]
    public void ABlockWithErrorsIsNotEdited() =>
        Assert.Throws<Packages.FrogPackageException>(() =>
            Packages.FrogManifestEditor.SetDependency("project app {\n    dependencies { json = }\n", "json", "1.0.0"));

    internal static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Froglet.sln not found above the tests.");
    }

    /// <summary>
    /// Every manifest the documentation shows in a <c>froglet</c> fence reads as a project block: a whole manifest as it
    /// is, a fragment inside <c>project {</c> … <c>}</c>. Only the block's own codes are checked: the examples abridge
    /// hashes and URLs on purpose.
    /// </summary>
    [Theory]
    [InlineData("Docs/PACKAGES.md")]
    [InlineData("Docs/MANIFEST.md")]
    [InlineData("FROGLET_SPEC.md")]
    public void TheManifestsOfTheDocumentationAreProjectBlocks(string document)
    {
        string text = File.ReadAllText(Path.Combine(RepositoryRoot(), document)).Replace("\r\n", "\n", StringComparison.Ordinal);
        int examples = 0;
        foreach (System.Text.RegularExpressions.Match fence in System.Text.RegularExpressions.Regex.Matches(
                     text, "^```froglet\n(.*?)^```", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.Singleline))
        {
            string example = fence.Groups[1].Value;
            if (example.Contains("fun ", StringComparison.Ordinal))
                continue;
            string manifest = FletManifestSyntax.IsBlock(example) ? example : "project {\n" + example + "}\n";
            FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(manifest);
            Assert.Equal(FletManifestFormat.Block, result.Format);
            Diagnostic[] block = result.Diagnostics
                .Where(diagnostic => diagnostic.Code is FletManifestSyntax.SyntaxCode or FletManifestSyntax.ShapeCode or FletManifestSyntax.LimitCode)
                .ToArray();
            Assert.True(block.Length == 0, $"{document}:\n{example}\n{Format(block)}");
            examples++;
        }
        Assert.True(examples > 0, $"no froglet.fletproj example in {document}");
    }
}
