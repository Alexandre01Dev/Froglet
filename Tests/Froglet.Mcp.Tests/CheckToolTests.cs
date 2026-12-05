using Froglet.ProjectSystem;
using System.Text.Json.Nodes;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.LanguageServer.Mcp;
using Froglet.Mcp.Tests.Harness;
using Froglet.Syntax;
using Froglet.Text;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>frog_check and frog_fix, through the protocol, on real files.</summary>
public sealed class CheckToolTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private McpTestClient Client(Action<FletHostBuilder>? configure = null) =>
        McpTestClient.InProcess(FrogletMcpServer.Create(new FrogletMcpOptions
        {
            WorkingDirectory = _folder.Path,
            ConfigureAnalysisHost = configure,
        }));

    [Fact]
    public async Task AFileWithAnErrorReportsItsCodeAndExactSpan()
    {
        string file = _folder.Write("broken.flet", "fun add(a: Int, b: Int): Int {\n    return a + b\n}\nprint(add(1))\n");
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject result = await client.CallToolStructuredAsync("frog_check", new JsonObject { ["path"] = "broken.flet" });

        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Equal(1, result["errorCount"]!.GetValue<int>());
        JsonObject diagnostic = (JsonObject)result["diagnostics"]![0]!;
        Assert.Equal("FLET1205", diagnostic["code"]!.GetValue<string>());
        Assert.Equal("error", diagnostic["severity"]!.GetValue<string>());
        Assert.Equal(file, diagnostic["file"]!.GetValue<string>());
        Assert.Equal(4, diagnostic["line"]!.GetValue<int>());
        Assert.Equal(7, diagnostic["column"]!.GetValue<int>());
        Assert.Equal(4, diagnostic["endLine"]!.GetValue<int>());
        Assert.Equal(13, diagnostic["endColumn"]!.GetValue<int>());
        Assert.Equal("print(add(1))", diagnostic["lineText"]!.GetValue<string>());
        Assert.Contains("expects 2 argument", diagnostic["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task ACleanFileIsOk()
    {
        _folder.Write("clean.flet", "print(\"hello\")\n");
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject result = await client.CallToolStructuredAsync("frog_check", new JsonObject { ["path"] = "clean.flet" });
        Assert.True(result["ok"]!.GetValue<bool>());
        Assert.Empty(result["diagnostics"]!.AsArray());
        Assert.Equal("No diagnostics in 1 file.", result["summary"]!.GetValue<string>());
    }

    [Fact]
    public async Task AProjectIsCheckedFileByFileWithImportsResolvedAndNoDuplicates()
    {
        _folder.Write($"{FletProjectManifest.DefaultFileName}", "include std\n");
        _folder.Write("game/math.flet", "export fun isOdd(value: Int): Bool {\n    return value % 2 != 0\n}\n");
        _folder.Write("main.flet", "import game.math.isOdd\nprint(isOdd(3))\nprint(missing)\n");
        _folder.Write("other.flet", "Int total = \"three\"\n");
        _folder.Write("bin/ignored.flet", "this is not Froglet\n");
        _folder.Write(".hidden/ignored.flet", "neither is this\n");
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject result = await client.CallToolStructuredAsync("frog_check", new JsonObject());

        Assert.Equal(3, result["filesChecked"]!.GetValue<int>());
        string[] codes = result["diagnostics"]!.AsArray().Select(item => item!["code"]!.GetValue<string>()).Order().ToArray();
        Assert.Equal(["FLET1202", "FLET1215"], codes);
    }

    [Fact]
    public async Task UnsavedSourceIsCheckedInsteadOfTheDisk()
    {
        _folder.Write("draft.flet", "print(1)\n");
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject result = await client.CallToolStructuredAsync("frog_check", new JsonObject
        {
            ["path"] = "draft.flet",
            ["source"] = "var x = 1\nvar x = 2\n",
        });
        JsonObject diagnostic = (JsonObject)result["diagnostics"]![0]!;
        Assert.Equal("FLET1201", diagnostic["code"]!.GetValue<string>());
        Assert.Equal(2, diagnostic["line"]!.GetValue<int>());
        Assert.Equal("var x = 2", diagnostic["lineText"]!.GetValue<string>());
        Assert.Equal("print(1)\n", _folder.Read("draft.flet"));
    }

    [Fact]
    public async Task ASyntaxErrorIsReported()
    {
        _folder.Write("open.flet", "print(\"hello\"\n");
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolStructuredAsync("frog_check", new JsonObject { ["path"] = "open.flet" });
        Assert.Equal("FLET1103", result["diagnostics"]![0]!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task AMissingFileIsAToolError()
    {
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolAsync("frog_check", new JsonObject { ["path"] = "nowhere.flet" });
        Assert.True(result["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task FixesArePreviewedThenAppliedOnlyWhenAsked()
    {
        string file = _folder.Write("names.flet", "var oldName = 1\nprint(oldName)\n");
        await using McpTestClient client = Client(builder => builder.AddAnalyzer(new RenameAnalyzer()));
        await client.InitializeAsync();

        JsonObject check = await client.CallToolStructuredAsync("frog_check", new JsonObject { ["path"] = "names.flet" });
        JsonObject warning = (JsonObject)check["diagnostics"]![0]!;
        Assert.Equal("FLET2790", warning["code"]!.GetValue<string>());
        Assert.Equal("warning", warning["severity"]!.GetValue<string>());
        Assert.Equal("Rename to newName", warning["fixes"]![0]!["title"]!.GetValue<string>());
        Assert.Equal(2, check["warningCount"]!.GetValue<int>());

        JsonObject preview = await client.CallToolStructuredAsync("frog_fix", new JsonObject { ["path"] = "names.flet" });
        Assert.False(preview["applied"]!.GetValue<bool>());
        Assert.Equal(2, preview["fixes"]!.AsArray().Count);
        string diff = preview["files"]![0]!["diff"]!.GetValue<string>();
        Assert.Contains("-var oldName = 1", diff);
        Assert.Contains("+var newName = 1", diff);
        Assert.Contains("+print(newName)", diff);
        Assert.Equal("var oldName = 1\nprint(oldName)\n", File.ReadAllText(file));

        JsonObject applied = await client.CallToolStructuredAsync("frog_fix", new JsonObject
        {
            ["path"] = "names.flet",
            ["apply"] = true,
        });
        Assert.True(applied["applied"]!.GetValue<bool>());
        Assert.Equal("var newName = 1\nprint(newName)\n", File.ReadAllText(file));
        Assert.Equal(0, applied["remainingWarnings"]!.GetValue<int>());
        Assert.Equal(0, applied["remainingErrors"]!.GetValue<int>());

        JsonObject again = await client.CallToolStructuredAsync("frog_fix", new JsonObject { ["path"] = "names.flet", ["apply"] = true });
        Assert.Equal("Nothing to fix.", again["summary"]!.GetValue<string>());
    }

    [Fact]
    public async Task FixesCanBeLimitedToSomeCodes()
    {
        _folder.Write("names.flet", "var oldName = 1\nprint(oldName)\n");
        await using McpTestClient client = Client(builder => builder.AddAnalyzer(new RenameAnalyzer()));
        await client.InitializeAsync();

        JsonObject none = await client.CallToolStructuredAsync("frog_fix", new JsonObject
        {
            ["path"] = "names.flet",
            ["codes"] = new JsonArray("FLET2799"),
        });
        Assert.Empty(none["fixes"]!.AsArray());
    }

    [Fact]
    public async Task OverlappingFixesAreSkippedNotMerged()
    {
        _folder.Write("names.flet", "var oldName = 1\n");
        await using McpTestClient client = Client(builder => builder
            .AddAnalyzer(new RenameAnalyzer())
            .AddAnalyzer(new RenameAnalyzer("FLET2791", "otherName")));
        await client.InitializeAsync();

        JsonObject preview = await client.CallToolStructuredAsync("frog_fix", new JsonObject { ["path"] = "names.flet" });
        Assert.Single(preview["fixes"]!.AsArray());
        JsonObject skipped = (JsonObject)preview["skipped"]![0]!;
        Assert.Contains("overlaps", skipped["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task DiagnosticsWithoutFixesAreCounted()
    {
        _folder.Write("broken.flet", "print(missing)\n");
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject preview = await client.CallToolStructuredAsync("frog_fix", new JsonObject { ["path"] = "broken.flet" });
        Assert.Equal(1, preview["withoutFix"]!.GetValue<int>());
        Assert.Contains("none", preview["summary"]!.GetValue<string>());
    }

    /// <summary>A host analyzer that flags every <c>oldName</c> token and offers to rename it.</summary>
    private sealed class RenameAnalyzer(string code = "FLET2790", string replacement = "newName") : IFletAnalyzer
    {
        public IReadOnlyList<FletAnalyzerDiagnostic> Analyze(FletAnalyzerContext context)
        {
            string text = context.SyntaxTree.Text.ToString();
            List<FletAnalyzerDiagnostic> found = [];
            int at = text.IndexOf("oldName", StringComparison.Ordinal);
            while (at >= 0)
            {
                TextSpan span = new(at, "oldName".Length);
                found.Add(new FletAnalyzerDiagnostic(code, "Prefer a newer name.", span,
                    FletDiagnosticSeverity.Warning,
                    Fixes: [new FletDiagnosticFix($"Rename to {replacement}", [new FletDiagnosticEdit(context.SyntaxTree.Text.FilePath, span, replacement)])]));
                at = text.IndexOf("oldName", at + 1, StringComparison.Ordinal);
            }
            return found;
        }
    }
}
