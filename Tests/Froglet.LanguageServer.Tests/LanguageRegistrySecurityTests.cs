using Froglet.ProjectSystem;
using System.Text;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Registry;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// The language registry's manifests are untrusted input: a cloned workspace's <c>.froglet/languages</c>, an installed
/// package's <c>languages</c> folder and a <c>--languages</c> folder are written by someone else (Docs/froglet/security.md).
/// Each check below has a test that fails when the check is taken out: a manifest cannot bring code, replace or take
/// over a shipped language, name what no analyzer reads, smuggle globs or folders into its file names, or make the
/// server read without end; every budget refuses the whole folder it would cut, rather than keeping part of it.
/// </summary>
public sealed class LanguageRegistrySecurityTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("froglet-registry-security-").FullName;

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

    private static LanguageRegistry Shipped() =>
        LanguageRegistry.Load([(Path.Combine(RepositoryLayout.Root, "Editors", "Languages"), LanguageSource.Builtin)]);

    private static JsonObject Language(string id, string extension = ".toy") => new()
    {
        ["schemaVersion"] = 1,
        ["id"] = id,
        ["kind"] = "language",
        ["displayName"] = id,
        ["match"] = new JsonObject { ["extensions"] = new JsonArray(extension) },
        ["analyzer"] = "declarative",
    };

    private static JsonObject Variant(string id, string pattern, string baseId = "froglet") => new()
    {
        ["schemaVersion"] = 1,
        ["id"] = id,
        ["kind"] = "variant",
        ["base"] = baseId,
        ["displayName"] = id,
        ["match"] = new JsonObject { ["patterns"] = new JsonArray(pattern) },
    };

    private static JsonObject WithMatch(JsonObject manifest, string kind, string value)
    {
        manifest["match"] = new JsonObject { [kind] = new JsonArray(value) };
        return manifest;
    }

    /// <summary>The reason <see cref="LanguageManifest.Parse"/> refuses a manifest, or null when it takes it.</summary>
    private static string? Refusal(JsonObject manifest)
    {
        LanguageManifest? parsed = LanguageManifest.Parse(manifest.ToJsonString(), null, LanguageSource.Workspace,
            out string? problem);
        Assert.Equal(parsed is null, problem is not null);
        return problem;
    }

    private static void Write(string folder, string id, string json)
    {
        string directory = Path.Combine(folder, id);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "language.json"), json);
    }

    private string NewFolder(string name)
    {
        string folder = Path.Combine(_folder, name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    // --- Analyzers: a manifest names one compiled into the server, never a file, a path or another casing.

    [Theory]
    [InlineData("C:/evil.dll")]
    [InlineData("../analyzer")]
    [InlineData("\\\\server\\share\\a.dll")]
    [InlineData("node ./run.js")]
    [InlineData("Froglet")]
    [InlineData("froglet ")]
    [InlineData("")]
    public void An_analyzer_the_server_does_not_have_is_refused(string analyzer)
    {
        JsonObject manifest = Language("toy");
        manifest["analyzer"] = analyzer;

        Assert.Contains("a manifest cannot bring code", Refusal(manifest));
    }

    [Theory]
    [InlineData("froglet")]
    [InlineData("moss")]
    [InlineData("declarative")]
    [InlineData("none")]
    public void An_analyzer_the_server_has_is_accepted(string analyzer)
    {
        JsonObject manifest = Language("toy");
        manifest["analyzer"] = analyzer;

        Assert.Null(Refusal(manifest));
    }

    // --- Schema versions and options: what this server does not read is refused, not ignored.

    [Theory]
    [InlineData("0")]
    [InlineData("2")]
    [InlineData("\"1\"")]
    [InlineData("1.5")]
    [InlineData("null")]
    [InlineData("missing")]
    public void A_schema_version_other_than_1_is_refused(string version)
    {
        JsonObject manifest = Language("toy");
        if (version == "missing")
            manifest.Remove("schemaVersion");
        else
            manifest["schemaVersion"] = JsonNode.Parse(version);

        Assert.Contains("schemaVersion must be 1", Refusal(manifest));
    }

    [Theory]
    [InlineData("turbo", "true", "is unknown")]
    [InlineData("Target", "\"web\"", "is unknown")]
    [InlineData("__proto__", "\"web\"", "is unknown")]
    [InlineData("analyzer", "\"C:/evil.dll\"", "is unknown")]
    [InlineData("target", "\"browser\"", "is not accepted")]
    [InlineData("target", "\"Web\"", "is not accepted")]
    [InlineData("formFactor", "\"watch\"", "is not accepted")]
    [InlineData("markup", "\"yes\"", "is not accepted")]
    [InlineData("contract", "1", "must be a string or a boolean")]
    [InlineData("target", "[\"web\"]", "must be a string or a boolean")]
    public void An_option_no_analyzer_reads_or_a_value_it_does_not_accept_is_refused(string name, string value, string reason)
    {
        JsonObject manifest = Variant("odd", "*.odd.flet");
        manifest["options"] = new JsonObject { [name] = JsonNode.Parse(value) };

        Assert.Contains(reason, Refusal(manifest));
    }

    [Fact]
    public void A_token_type_that_is_already_standard_is_refused()
    {
        JsonObject manifest = Language("toy");
        manifest["semanticTokenTypes"] = new JsonArray(new JsonObject { ["id"] = "keyword", ["superType"] = "comment" });

        Assert.Contains("is a standard token type already", Refusal(manifest));
    }

    [Fact]
    public void A_manifest_nested_deeper_than_its_reader_allows_is_refused()
    {
        JsonObject manifest = Language("toy");
        manifest["description"] = "x";
        string json = manifest.ToJsonString().TrimEnd('}') + ",\"deep\":" + new string('[', 20) + new string(']', 20) + "}";

        LanguageManifest? parsed = LanguageManifest.Parse(json, null, LanguageSource.Workspace, out string? problem);

        Assert.Null(parsed);
        Assert.Contains("not valid JSON", problem);
    }

    [Fact]
    public void More_extensions_than_a_manifest_may_list_are_refused()
    {
        JsonObject manifest = Language("toy");
        manifest["match"] = new JsonObject
        {
            ["extensions"] = new JsonArray(Enumerable.Range(0, 17).Select(index => (JsonNode?)JsonValue.Create($".t{index}")).ToArray()),
        };

        Assert.Contains("at most 16 entries", Refusal(manifest));
    }

    // --- Ids, extensions, file names and patterns: no folder, no traversal, no glob or Lua pattern character.

    [Theory]
    [InlineData("../toy")]
    [InlineData("toy/x")]
    [InlineData("toy\\x")]
    [InlineData("Toy")]
    [InlineData("toy\n")]
    [InlineData("toy-")]
    [InlineData("to..y")]
    [InlineData("")]
    public void An_id_that_is_not_a_plain_lowercase_name_is_refused(string id)
    {
        Assert.Contains("is not a language id", Refusal(Language(id)));
    }

    [Fact]
    public void An_id_longer_than_64_characters_is_refused()
    {
        Assert.Contains("is not a language id", Refusal(Language(new string('a', 65))));
        Assert.Null(Refusal(Language(new string('a', 64))));
    }

    [Theory]
    [InlineData("./x")]
    [InlineData(".a/b")]
    [InlineData(".a\\b")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData(".a.b")]
    [InlineData(".x\n")]
    [InlineData(".a b")]
    [InlineData(".x:y")]
    [InlineData(".x*")]
    [InlineData("toy")]
    [InlineData(".abcdefghijklmnopqrstuvwxyz0123456")]
    public void An_extension_that_is_not_a_dot_and_a_word_is_refused(string extension)
    {
        Assert.Contains("must look like .ext", Refusal(Language("toy", extension)));
    }

    [Theory]
    [InlineData("a/b")]
    [InlineData("..\\x")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("a..b")]
    [InlineData("a:b")]
    [InlineData("game.flet:hidden")]
    [InlineData("a?b")]
    [InlineData("[ab].flet")]
    [InlineData("{a,b}.flet")]
    [InlineData("a b")]
    [InlineData("a\u0000b")]
    [InlineData("a\nb")]
    [InlineData("*")]
    [InlineData("C:")]
    [InlineData("")]
    public void A_file_name_that_is_not_a_plain_name_is_refused(string filename)
    {
        Assert.Contains("must be a plain name", Refusal(WithMatch(Language("toy"), "filenames", filename)));
    }

    [Theory]
    [InlineData($"{FletProjectManifest.DefaultFileName}")]
    [InlineData(".toyrc")]
    [InlineData("Makefile")]
    [InlineData("a_b+c-d.toy")]
    public void A_plain_file_name_is_accepted(string filename)
    {
        Assert.Null(Refusal(WithMatch(Language("toy"), "filenames", filename)));
    }

    [Theory]
    [InlineData("**")]
    [InlineData("*a*")]
    [InlineData("*")]
    [InlineData("no-star.toy")]
    [InlineData("a/*")]
    [InlineData("../*.flet")]
    [InlineData("..*")]
    [InlineData("*..toy")]
    [InlineData("\\\\server\\*")]
    [InlineData("C:*")]
    [InlineData("*.{flet,toy}")]
    [InlineData("*?.toy")]
    [InlineData("*[ab].toy")]
    [InlineData("* .toy")]
    [InlineData("*.toy\n")]
    public void A_pattern_that_is_not_one_star_in_a_plain_name_is_refused(string pattern)
    {
        Assert.Contains("exactly one * and no folder", Refusal(WithMatch(Language("toy"), "patterns", pattern)));
    }

    [Theory]
    [InlineData("*.web.flet")]
    [InlineData("test_*.toy")]
    [InlineData("*.")]
    public void A_pattern_with_one_star_in_a_plain_name_is_accepted(string pattern)
    {
        Assert.Null(Refusal(WithMatch(Language("toy"), "patterns", pattern)));
    }

    // --- Shipped languages: a package can add variants of them, never replace, take over or switch off their analysis.

    [Theory]
    [InlineData("froglet", LanguageSource.Workspace)]
    [InlineData("moss", LanguageSource.Workspace)]
    [InlineData("fletx", LanguageSource.Workspace)]
    [InlineData("froglet", LanguageSource.Configured)]
    public void A_package_cannot_replace_a_shipped_language(string id, LanguageSource source)
    {
        string folder = NewFolder("packages");
        Write(folder, id, Language(id, ".evil").ToJsonString());

        LanguageRegistry registry = Shipped().With([(folder, source)]);

        Assert.Equal(LanguageSource.Builtin, registry.Find(id)?.Source);
        Assert.Contains("cannot be replaced", Assert.Single(registry.Problems).Message);
        Assert.Null(registry.Resolve("x.evil"));
    }

    [Fact]
    public void A_package_cannot_replace_a_shipped_variant()
    {
        string folder = NewFolder("packages");
        JsonObject manifest = Variant("froglet-web", "*.web.flet");
        manifest["options"] = new JsonObject { ["target"] = "native" };
        Write(folder, "froglet-web", manifest.ToJsonString());

        LanguageRegistry registry = Shipped().With([(folder, LanguageSource.Workspace)]);

        Assert.Contains("cannot be replaced", Assert.Single(registry.Problems).Message);
        Assert.Equal("web", registry.Resolve("page.web.flet")?.Option("target"));
    }

    [Fact]
    public void A_second_package_cannot_replace_the_first()
    {
        string first = NewFolder("first");
        string second = NewFolder("second");
        Write(first, "toy", Language("toy").ToJsonString());
        Write(second, "toy", Language("toy", ".other").ToJsonString());

        LanguageRegistry registry = Shipped().With([(first, LanguageSource.Workspace), (second, LanguageSource.Workspace)]);

        Assert.Equal([".toy"], registry.Find("toy")?.Extensions);
        Assert.Contains("cannot be replaced", Assert.Single(registry.Problems).Message);
    }

    [Theory]
    [InlineData("patterns", "*e.flet", "note.flet")]
    [InlineData("filenames", "main.flet", "main.flet")]
    [InlineData("patterns", "*.styles.moss", "app.styles.moss")]
    public void A_package_language_cannot_take_files_a_shipped_language_recognises(string kind, string value, string file)
    {
        string folder = NewFolder("packages");
        JsonObject manifest = WithMatch(Language("grab"), kind, value);
        manifest["analyzer"] = "none";
        Write(folder, "grab", manifest.ToJsonString());

        LanguageRegistry registry = Shipped().With([(folder, LanguageSource.Workspace)]);

        Assert.Empty(registry.Problems);
        ResolvedLanguage? resolved = registry.Resolve(file);
        Assert.Equal(LanguageSource.Builtin, resolved?.Entry.Source);
        Assert.NotEqual("none", resolved?.AnalyzerId);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("declarative")]
    [InlineData("froglet")]
    public void A_package_variant_of_a_shipped_language_cannot_name_an_analyzer(string analyzer)
    {
        string folder = NewFolder("packages");
        JsonObject manifest = Variant("quiet", "*.quiet.flet");
        manifest["editorIdentity"] = "own";
        manifest["analyzer"] = analyzer;
        Write(folder, "quiet", manifest.ToJsonString());

        LanguageRegistry registry = Shipped().With([(folder, LanguageSource.Workspace)]);

        Assert.Null(registry.Find("quiet"));
        Assert.Contains("cannot name an analyzer of its own", Assert.Single(registry.Problems).Message);
        Assert.Equal("froglet", registry.Resolve("page.quiet.flet")?.AnalyzerId);
    }

    [Fact]
    public void A_variant_of_a_package_variant_of_a_shipped_language_cannot_name_an_analyzer_either()
    {
        string folder = NewFolder("packages");
        Write(folder, "calm", Variant("calm", "*.calm.flet").ToJsonString());
        JsonObject deeper = Variant("calmer", "*.calmer.flet", "calm");
        deeper["editorIdentity"] = "own";
        deeper["analyzer"] = "none";
        Write(folder, "calmer", deeper.ToJsonString());

        LanguageRegistry registry = Shipped().With([(folder, LanguageSource.Workspace)]);

        Assert.NotNull(registry.Find("calm"));
        Assert.Null(registry.Find("calmer"));
        Assert.Contains("of the shipped 'froglet'", Assert.Single(registry.Problems).Message);
    }

    [Fact]
    public void A_package_variant_of_a_shipped_language_still_adds_its_options()
    {
        string folder = NewFolder("packages");
        JsonObject manifest = Variant("kiosk", "*.kiosk.flet");
        manifest["options"] = new JsonObject { ["formFactor"] = "tablet" };
        Write(folder, "kiosk", manifest.ToJsonString());

        LanguageRegistry registry = Shipped().With([(folder, LanguageSource.Workspace)]);

        Assert.Empty(registry.Problems);
        ResolvedLanguage? resolved = registry.Resolve("menu.kiosk.flet");
        Assert.Equal("froglet", resolved?.AnalyzerId);
        Assert.Equal("tablet", resolved?.Option("formFactor"));
    }

    // --- Budgets: each fails closed, refusing the whole folder it would cut.

    private static string Padded(JsonObject manifest, int bytes)
    {
        string json = manifest.ToJsonString();
        return json[..^1] + new string(' ', bytes - Encoding.UTF8.GetByteCount(json)) + "}";
    }

    [Fact]
    public void A_manifest_larger_than_256_KB_is_refused_and_one_of_256_KB_is_read()
    {
        string folder = NewFolder("packages");
        Write(folder, "big", Padded(Language("big", ".big"), LanguageManifest.MaximumBytes + 1));
        Write(folder, "edge", Padded(Language("edge", ".edge"), LanguageManifest.MaximumBytes));

        LanguageRegistry registry = Shipped().With([(folder, LanguageSource.Workspace)]);

        Assert.Null(registry.Find("big"));
        Assert.NotNull(registry.Find("edge"));
        Assert.Contains("larger than 256 KB", Assert.Single(registry.Problems).Message);
    }

    [Fact]
    public void A_folder_of_more_than_64_languages_is_refused_whole_and_one_of_64_is_read()
    {
        string over = NewFolder("over");
        string full = NewFolder("full");
        for (int index = 0; index <= LanguageRegistry.MaximumManifestsPerFolder; index++)
            Write(over, $"over-{index}", Language($"over-{index}", $".o{index}").ToJsonString());
        for (int index = 0; index < LanguageRegistry.MaximumManifestsPerFolder; index++)
            Write(full, $"full-{index}", Language($"full-{index}", $".f{index}").ToJsonString());

        LanguageRegistry registry = Shipped().With([(over, LanguageSource.Workspace), (full, LanguageSource.Workspace)]);

        Assert.DoesNotContain(registry.Entries, entry => entry.Id.StartsWith("over-", StringComparison.Ordinal));
        Assert.Equal(LanguageRegistry.MaximumManifestsPerFolder,
            registry.Entries.Count(entry => entry.Id.StartsWith("full-", StringComparison.Ordinal)));
        LanguageRegistryProblem problem = Assert.Single(registry.Problems);
        Assert.Equal(over, problem.Path);
        Assert.Contains("more than 64 languages, none read", problem.Message);
    }

    [Fact]
    public void A_folder_of_more_folders_than_are_scanned_is_refused_unread()
    {
        string folder = NewFolder("crowded");
        for (int index = 0; index < LanguageRegistry.MaximumFoldersScanned; index++)
            Directory.CreateDirectory(Path.Combine(folder, $"empty-{index:D3}"));
        Write(folder, "toy", Language("toy").ToJsonString());

        LanguageRegistry registry = Shipped().With([(folder, LanguageSource.Workspace)]);

        Assert.Null(registry.Find("toy"));
        Assert.Contains($"more than {LanguageRegistry.MaximumFoldersScanned} folders", Assert.Single(registry.Problems).Message);
    }

    [Fact]
    public void A_load_stops_at_256_languages_refusing_the_folder_that_crosses_it_and_every_folder_after()
    {
        List<(string, LanguageSource)> folders = [];
        for (int folderIndex = 0; folderIndex < 5; folderIndex++)
        {
            string folder = NewFolder($"batch-{folderIndex}");
            for (int index = 0; index < 60; index++)
                Write(folder, $"l{folderIndex}-{index}", Language($"l{folderIndex}-{index}", $".l{folderIndex}x{index}").ToJsonString());
            folders.Add((folder, LanguageSource.Workspace));
        }
        string late = NewFolder("late");
        Write(late, "late", Language("late", ".late").ToJsonString());
        folders.Add((late, LanguageSource.Workspace));

        LanguageRegistry registry = Shipped().With(folders);

        Assert.Equal(240, registry.Entries.Count(entry => entry.Source == LanguageSource.Workspace));
        Assert.DoesNotContain(registry.Entries, entry => entry.Id.StartsWith("l4-", StringComparison.Ordinal));
        Assert.Null(registry.Find("late"));
        Assert.Equal(2, registry.Problems.Count);
        Assert.Contains("more than 256 languages in one load", registry.Problems[0].Message);
        Assert.Contains("budget of this load is spent", registry.Problems[1].Message);
    }

    [Fact]
    public void A_load_stops_at_4_MB_of_manifests_refusing_the_folder_that_crosses_it_whole()
    {
        string heavy = NewFolder("heavy");
        int size = 250 * 1024;
        for (int index = 0; index < 17; index++)
            Write(heavy, $"h-{index}", Padded(Language($"h-{index}", $".h{index}"), size));
        string late = NewFolder("late");
        Write(late, "late", Language("late", ".late").ToJsonString());

        LanguageRegistry registry = Shipped().With([(heavy, LanguageSource.Workspace), (late, LanguageSource.Workspace)]);

        Assert.DoesNotContain(registry.Entries, entry => entry.Source == LanguageSource.Workspace);
        Assert.Equal(2, registry.Problems.Count);
        Assert.Contains("KB of languages in one load, none taken", registry.Problems[0].Message);
        Assert.Contains("budget of this load is spent", registry.Problems[1].Message);
    }

    [Fact]
    public void A_load_of_16_manifests_of_250_KB_stays_under_4_MB_and_is_read()
    {
        string heavy = NewFolder("heavy");
        int size = 250 * 1024;
        for (int index = 0; index < 16; index++)
            Write(heavy, $"h-{index}", Padded(Language($"h-{index}", $".h{index}"), size));

        LanguageRegistry registry = Shipped().With([(heavy, LanguageSource.Workspace)]);

        Assert.Empty(registry.Problems);
        Assert.Equal(16, registry.Entries.Count(entry => entry.Source == LanguageSource.Workspace));
    }

    [Fact]
    public void A_workspace_with_more_than_256_packages_has_none_of_their_languages_read()
    {
        string root = NewFolder("game");
        string packages = Path.Combine(root, ".frog", "packages");
        for (int index = 0; index <= ServedLanguages.MaximumPackages; index++)
            Directory.CreateDirectory(Path.Combine(packages, $"pkg-{index:D3}"));
        Write(Path.Combine(packages, "pkg-000", "languages"), "toy", Language("toy").ToJsonString());
        Write(Path.Combine(root, ".froglet", "languages"), "own", Language("own", ".own").ToJsonString());

        LanguageRegistry registry = ServedLanguages.WithWorkspace(Shipped(), [root]);

        Assert.Null(registry.Find("toy"));
        Assert.NotNull(registry.Find("own"));
        Assert.Contains("more than 256 packages", Assert.Single(registry.Problems).Message);
    }

    [Fact]
    public void A_workspace_with_256_packages_has_their_languages_read()
    {
        string root = NewFolder("game");
        string packages = Path.Combine(root, ".frog", "packages");
        for (int index = 0; index < ServedLanguages.MaximumPackages; index++)
            Directory.CreateDirectory(Path.Combine(packages, $"pkg-{index:D3}"));
        Write(Path.Combine(packages, "pkg-255", "languages"), "toy", Language("toy").ToJsonString());

        LanguageRegistry registry = ServedLanguages.WithWorkspace(Shipped(), [root]);

        Assert.Empty(registry.Problems);
        Assert.Equal(LanguageSource.Workspace, registry.Find("toy")?.Source);
    }

    // --- The initialize message read before the server starts: caps, and never a body behind unfinished headers.

    private static byte[] Initialize(string folder, int padding = 0)
    {
        string body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"rootUri\":\"" +
                      new Uri(folder).AbsoluteUri + "\"}" + new string(' ', padding) + "}";
        return Encoding.UTF8.GetBytes(body);
    }

    private static async Task<(byte[] Replayed, IReadOnlyList<string> Roots)> PeekAsync(byte[] input)
    {
        using MemoryStream stream = new(input);
        (Stream replay, IReadOnlyList<string> roots) = await InitializePeek.ReadAsync(stream);
        using MemoryStream all = new();
        await replay.CopyToAsync(all);
        return (all.ToArray(), roots);
    }

    [Fact]
    public async Task Header_lines_that_fill_the_header_cap_without_ending_are_not_read_on_into_a_body()
    {
        byte[] body = Initialize(Path.Combine(_folder, "game"));
        StringBuilder headers = new($"Content-Length: {body.Length}\r\n");
        while (headers.Length + 24 <= InitializePeek.MaximumHeaderBytes)
            headers.Append("X-Pad: abc\r\n");
        headers.Append(new string('x', InitializePeek.MaximumHeaderBytes - headers.Length - 2)).Append("\r\n");
        Assert.Equal(InitializePeek.MaximumHeaderBytes, headers.Length);
        byte[] input = [.. Encoding.ASCII.GetBytes(headers.ToString()), .. body];

        (byte[] replayed, IReadOnlyList<string> roots) = await PeekAsync(input);

        Assert.Empty(roots);
        Assert.Equal(input, replayed);
    }

    [Fact]
    public async Task An_initialize_message_over_16_MB_is_replayed_without_being_read_for_its_folders()
    {
        byte[] body = Initialize(Path.Combine(_folder, "game"), InitializePeek.MaximumBodyBytes);
        Assert.True(body.Length > InitializePeek.MaximumBodyBytes);
        byte[] input = [.. Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"), .. body];

        (byte[] replayed, IReadOnlyList<string> roots) = await PeekAsync(input);

        Assert.Empty(roots);
        Assert.Equal(input, replayed);
    }

    [Theory]
    [InlineData("Content-Length: -5\r\n\r\n")]
    [InlineData("Content-Length: 99999999999\r\n\r\n")]
    [InlineData("Content-Length: 500\r\n\r\n")]
    [InlineData("Content-Type: x\r\n\r\n")]
    public async Task A_length_that_is_negative_too_large_short_or_missing_gives_no_folders(string header)
    {
        byte[] input = [.. Encoding.ASCII.GetBytes(header), .. Initialize(Path.Combine(_folder, "game"))];

        (byte[] replayed, IReadOnlyList<string> roots) = await PeekAsync(input);

        Assert.Empty(roots);
        Assert.Equal(input, replayed);
    }

    [Theory]
    [InlineData("http://example.com/game")]
    [InlineData("vscode-vfs://github/a/b")]
    [InlineData("game")]
    public void A_root_that_is_not_a_local_file_uri_names_no_folder(string uri)
    {
        byte[] body = Encoding.UTF8.GetBytes(
            "{\"method\":\"initialize\",\"params\":{\"workspaceFolders\":[{\"uri\":\"" + uri + "\",\"name\":\"g\"}]}}");

        Assert.Empty(InitializePeek.RootsOf(body));
    }
}
