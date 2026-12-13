using Froglet.ProjectSystem;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Registry;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// The language registry (LILYFRAME_FLETX_MOSS_PLAN.md §4.1): the shipped manifests load, every file name resolves to
/// the language, analyzer and options its variants give, and a manifest that would bring code, replace a language or
/// name an option nobody reads is refused with its reason.
/// </summary>
public sealed class LanguageRegistryTests : IDisposable
{
    private readonly string _folder = TempPaths.CreateDirectory("froglet-registry-");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void ProjectGrammarResolvesWithoutALanguageManifest()
    {
        string path = Path.Combine(RepositoryLayout.Root, "Examples", "modular", "mini-c", "math.monc");
        var resolved = Assert.IsType<ResolvedLanguage>(Shipped().Resolve(path));
        Assert.Equal("workbench", resolved.AnalyzerId);
        Assert.Equal("minic.fgram", resolved.Entry.WorkbenchGrammar);
    }

    [Fact]
    public void ProjectRegistrationDoesNotClaimUnrelatedJson()
    {
        string root = Path.Combine(RepositoryLayout.Root, "Examples", "modular", "interop.json");
        var registry = ServedLanguages.WithWorkspace(Shipped(), [root]);
        Assert.Contains("**/*.json", registry.DocumentPatterns());
        Assert.Equal("workbench", registry.Resolve(Path.Combine(root, "skills.json"), "json")?.AnalyzerId);
        Assert.Null(registry.Resolve(Path.Combine(_folder, "settings.json"), "project-json"));
    }

    private static string ShippedFolder => Path.Combine(RepositoryLayout.Root, "Editors", "Languages");

    private static LanguageRegistry Shipped() =>
        LanguageRegistry.Load([(ShippedFolder, LanguageSource.Builtin)]);

    private string WritePackage(string id, string json)
    {
        string directory = Path.Combine(_folder, id);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "language.json"), json);
        return _folder;
    }

    [Fact]
    public void The_shipped_registry_loads_without_a_problem()
    {
        LanguageRegistry registry = Shipped();

        Assert.Empty(registry.Problems);
        Assert.Equal(
            ["dialogue", "fletx", "froglet", "froglet-desktop", "froglet-interface", "froglet-mobile", "froglet-native",
             "froglet-project", "froglet-tablet", "froglet-web", "froglet-workbench", "moss"],
            registry.Entries.Select(entry => entry.Id).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("main.flet", "froglet", "froglet", "")]
    [InlineData("logic.web.flet", "froglet", "froglet", "target=web")]
    [InlineData("logic.native.flet", "froglet", "froglet", "target=native")]
    [InlineData("TreeItem.mobile.flet", "froglet", "froglet", "formFactor=mobile")]
    [InlineData("Card.fletx", "fletx", "froglet", "markup=true")]
    [InlineData("Card.web.fletx", "fletx", "froglet", "markup=true;target=web")]
    [InlineData("Card.tablet.fletx", "fletx", "froglet", "formFactor=tablet;markup=true")]
    [InlineData("std.fleti", "froglet-interface", "froglet", "contract=true")]
    [InlineData("app.moss", "moss", "moss", "")]
    [InlineData($"{FletProjectManifest.DefaultFileName}", "froglet-project", "froglet-project", "")]
    [InlineData("MAIN.FLET", "froglet", "froglet", "")]
    public void A_file_name_resolves_to_its_language_analyzer_and_options(
        string fileName, string language, string analyzer, string options)
    {
        ResolvedLanguage? resolved = Shipped().Resolve(Path.Combine("C:", "work", fileName));

        Assert.NotNull(resolved);
        Assert.Equal(language, resolved.Entry.Id);
        Assert.Equal(analyzer, resolved.AnalyzerId);
        Assert.Equal(options, string.Join(';', resolved.Options.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}={pair.Value}")));
    }

    [Fact]
    public void A_file_the_registry_does_not_know_is_not_resolved_unless_its_editor_names_a_language()
    {
        LanguageRegistry registry = Shipped();

        Assert.Null(registry.Resolve("notes.txt"));
        Assert.Equal("moss", registry.Resolve("untitled-1", "moss")?.Entry.Id);
    }

    [Fact]
    public void The_options_reach_the_froglet_analyzer_as_a_target_a_form_and_markup()
    {
        LanguageRegistry registry = Shipped();
        LanguageAnalyzers languages = new(new FrogletAnalyzer(), () => registry);

        Assert.Equal(Froglet.Hosting.FletBuildTarget.Web, languages.FrogletOptionsFor("a/logic.web.flet").Target);
        Assert.Equal(Froglet.Hosting.FletBuildTarget.Native, languages.FrogletOptionsFor("a/logic.flet").Target);
        Assert.Equal("mobile", languages.FrogletOptionsFor("a/Row.mobile.flet").FormFactor);
        Assert.True(languages.FrogletOptionsFor("a/Row.web.fletx").Markup);
        Assert.Equal(Froglet.Hosting.FletBuildTarget.Web, languages.FrogletOptionsFor("a/Row.web.fletx").Target);
        Assert.True(languages.IsFroglet("a/Row.fletx"));
        Assert.False(languages.IsFroglet("a/app.moss"));
    }

    [Fact]
    public void The_document_selector_holds_every_served_file_name_the_manifest_included()
    {
        IReadOnlyList<string> patterns = Shipped().DocumentPatterns();

        Assert.Contains("**/*.flet", patterns);
        Assert.Contains("**/*.fleti", patterns);
        Assert.Contains("**/*.fletx", patterns);
        Assert.Contains("**/*.moss", patterns);
        Assert.Contains("**/*.web.flet", patterns);
        // The manifest is analysed since the project block (Docs/MANIFEST.md §8).
        Assert.Contains($"**/{FletProjectManifest.DefaultFileName}", patterns);
    }

    [Fact]
    public void The_token_legend_keeps_the_server_order_and_appends_the_declared_types()
    {
        IReadOnlyList<string> legend = Shipped().TokenLegend(["keyword", "string"]);

        Assert.Equal(["keyword", "string"], legend.Take(2));
        Assert.Contains("styleName", legend);
        Assert.Contains("designToken", legend);
        Assert.Equal("class", Shipped().SuperTypeOf("styleName"));
    }

    [Fact]
    public void A_package_adds_a_language_with_a_declarative_analyzer()
    {
        string folder = WritePackage("toy", """
            {
              "schemaVersion": 1,
              "id": "toy",
              "kind": "language",
              "displayName": "Toy",
              "match": { "extensions": [".toy"] },
              "analyzer": "declarative",
              "semanticTokenTypes": [ { "id": "toyRune", "superType": "keyword", "description": "A rune." } ],
              "lexical": { "keywords": ["when", "then"], "lineComment": "#", "strings": ["\""] }
            }
            """);

        LanguageRegistry registry = Shipped().With([(folder, LanguageSource.Workspace)]);

        Assert.Empty(registry.Problems);
        ResolvedLanguage? toy = registry.Resolve("story.toy");
        Assert.Equal("declarative", toy?.AnalyzerId);
        Assert.Equal(LanguageSource.Workspace, toy?.Entry.Source);
        Assert.Contains("**/*.toy", registry.DocumentPatterns());
        Assert.Contains("toyRune", registry.TokenLegend([]));
    }

    [Theory]
    [InlineData("""{ "schemaVersion": 1, "id": "evil", "kind": "language", "displayName": "E", "match": { "extensions": [".evil"] }, "analyzer": "C:/evil.dll" }""",
        "a manifest cannot bring code")]
    [InlineData("""{ "schemaVersion": 2, "id": "later", "kind": "language", "displayName": "L", "match": { "extensions": [".l"] }, "analyzer": "none" }""",
        "schemaVersion must be 1")]
    [InlineData("""{ "schemaVersion": 1, "id": "orphan", "kind": "variant", "base": "nothing", "displayName": "O", "match": { "patterns": ["*.o.flet"] } }""",
        "which is not registered")]
    [InlineData("""{ "schemaVersion": 1, "id": "odd", "kind": "variant", "base": "froglet", "displayName": "O", "match": { "patterns": ["*.odd.flet"] }, "options": { "turbo": true } }""",
        "option 'turbo' is unknown")]
    [InlineData("""{ "schemaVersion": 1, "id": "deep", "kind": "variant", "base": "froglet", "displayName": "D", "match": { "patterns": ["../*.flet"] } }""",
        "no folder")]
    [InlineData("""{ "schemaVersion": 1, "id": "web2", "kind": "variant", "base": "froglet", "displayName": "W", "match": { "patterns": ["*.w.flet"] }, "options": { "target": "browser" } }""",
        "is not accepted")]
    public void A_manifest_that_cannot_be_trusted_or_understood_is_refused_with_its_reason(string json, string reason)
    {
        string id = System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("id").GetString()!;
        string folder = WritePackage(id, json);

        LanguageRegistry registry = Shipped().With([(folder, LanguageSource.Workspace)]);

        Assert.Null(registry.Find(id));
        LanguageRegistryProblem problem = Assert.Single(registry.Problems);
        Assert.Contains(reason, problem.Message);
    }

    [Fact]
    public void A_workspace_cannot_replace_a_shipped_language()
    {
        string folder = WritePackage("froglet", """
            { "schemaVersion": 1, "id": "froglet", "kind": "language", "displayName": "Mine",
              "match": { "extensions": [".flet"] }, "analyzer": "declarative" }
            """);

        LanguageRegistry registry = Shipped().With([(folder, LanguageSource.Workspace)]);

        Assert.Equal("Froglet", registry.Find("froglet")?.DisplayName);
        Assert.Contains("cannot be replaced", Assert.Single(registry.Problems).Message);
    }

    [Fact]
    public void A_folder_named_otherwise_than_its_language_is_refused()
    {
        string directory = Path.Combine(_folder, "wrong-name");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "language.json"), """
            { "schemaVersion": 1, "id": "toy", "kind": "language", "displayName": "Toy",
              "match": { "extensions": [".toy"] }, "analyzer": "declarative" }
            """);

        LanguageRegistry registry = LanguageRegistry.Load([(_folder, LanguageSource.Workspace)]);

        Assert.Empty(registry.Entries);
        Assert.Contains("must be named toy", Assert.Single(registry.Problems).Message);
    }

    [Theory]
    [InlineData("toy", ".toy")]
    [InlineData("my-dsl", ".dsl")]
    public void A_package_made_by_frog_new_language_is_accepted_and_its_corpus_resolves(string id, string extension)
    {
        string folder = Path.Combine(_folder, id);
        foreach (Froglet.Cli.LanguagePackageFile file in Froglet.Cli.LanguagePackageTemplate.Files(id, extension))
        {
            string path = Path.Combine(folder, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file.Content);
        }

        LanguageRegistry registry = Shipped().With([(_folder, LanguageSource.Workspace)]);

        Assert.Empty(registry.Problems);
        ResolvedLanguage? example = registry.Resolve(Path.Combine(folder, "corpus", "example" + extension));
        Assert.Equal(id, example?.Entry.Id);
        Assert.Equal("declarative", example?.AnalyzerId);
        Assert.Contains($"**/*{extension}", registry.DocumentPatterns());
    }

    [Theory]
    [InlineData("Toy", ".toy")]
    [InlineData("froglet-x", ".x")]
    [InlineData("toy", "toy")]
    [InlineData("toy\n", ".toy")]
    [InlineData("toy", ".toy\n")]
    [InlineData("../toy", ".toy")]
    public void Frog_new_language_refuses_an_id_or_extension_the_registry_would_refuse(string id, string extension)
    {
        Assert.Throws<ArgumentException>(() => Froglet.Cli.LanguagePackageTemplate.Files(id, extension));
    }

    [Fact]
    public async Task The_initialize_message_is_read_for_its_folders_and_handed_back_unchanged()
    {
        string folder = Path.Combine(_folder, "game");
        string body = $$$"""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"rootUri":null,"workspaceFolders":[{"uri":"{{{new Uri(folder).AbsoluteUri}}}","name":"game"}]}}""";
        byte[] message = System.Text.Encoding.UTF8.GetBytes($"Content-Length: {System.Text.Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");
        byte[] next = System.Text.Encoding.UTF8.GetBytes("Content-Length: 2\r\n\r\n{}");
        using MemoryStream input = new([.. message, .. next]);

        (Stream replay, IReadOnlyList<string> roots) = await InitializePeek.ReadAsync(input);

        Assert.Equal([Path.GetFullPath(folder)], roots);
        using MemoryStream all = new();
        await replay.CopyToAsync(all);
        Assert.Equal([.. message, .. next], all.ToArray());
    }

    [Fact]
    public async Task Input_that_is_not_an_initialize_message_is_handed_back_without_folders()
    {
        byte[] garbage = System.Text.Encoding.UTF8.GetBytes("hello\r\nthere");
        using MemoryStream input = new(garbage);

        (Stream replay, IReadOnlyList<string> roots) = await InitializePeek.ReadAsync(input);

        Assert.Empty(roots);
        using MemoryStream all = new();
        await replay.CopyToAsync(all);
        Assert.Equal(garbage, all.ToArray());
    }

    [Fact]
    public void The_declarative_analyzer_colours_words_comments_strings_and_numbers()
    {
        string folder = WritePackage("toy", """
            { "schemaVersion": 1, "id": "toy", "kind": "language", "displayName": "Toy",
              "match": { "extensions": [".toy"] }, "analyzer": "declarative",
              "lexical": { "keywords": ["when"], "types": ["Rune"], "lineComment": "#", "strings": ["\""], "operators": "=" } }
            """);
        LanguageRegistry registry = LanguageRegistry.Load([(folder, LanguageSource.Workspace)]);
        ResolvedLanguage toy = registry.Resolve("a.toy")!;
        const string text = "when x = \"hi\" # note\nRune 42\n";
        Documents.TextDocumentState document = new("file:///a.toy", "a.toy", "toy", 1, text, Documents.PositionEncoding.Utf16);

        IReadOnlyList<LanguageToken> tokens = new DeclarativeDocumentAnalyzer().Tokens(document, toy);

        Assert.Equal(
            ["keyword:when", "operator:=", "string:\"hi\"", "comment:# note", "type:Rune", "number:42"],
            tokens.Select(token => $"{token.Type}:{text.Substring(token.Span.Start, token.Span.Length)}"));
    }
}
