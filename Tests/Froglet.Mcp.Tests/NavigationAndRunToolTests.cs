using Froglet.ProjectSystem;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Mcp;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>frog_definition, frog_references, frog_hover, frog_test and frog_verify_snippet, through the protocol.</summary>
public sealed class NavigationAndRunToolTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private McpTestClient Client() =>
        McpTestClient.InProcess(FrogletMcpServer.Create(new FrogletMcpOptions { WorkingDirectory = _folder.Path }));

    private void WriteProject()
    {
        _folder.Write($"{FletProjectManifest.DefaultFileName}", "include std\n");
        _folder.Write("game/math.flet",
            "/// True when the value is odd.\nexport fun isOdd(value: Int): Bool {\n    return value % 2 != 0\n}\n");
        _folder.Write("main.flet", "import game.math.isOdd\nvar total = 3\nprint(isOdd(total))\nprint(isOdd(4), total)\n");
    }

    [Fact]
    public async Task DefinitionFindsALocalDeclaration()
    {
        WriteProject();
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        // `total` on line 3, column 13.
        JsonObject result = await client.CallToolStructuredAsync("frog_definition", new JsonObject
        {
            ["file"] = "main.flet", ["line"] = 3, ["column"] = 14,
        });
        Assert.True(result["found"]!.GetValue<bool>());
        Assert.Equal("total", result["symbol"]!.GetValue<string>());
        JsonObject definition = (JsonObject)result["definitions"]![0]!;
        Assert.Equal(_folder.Full("main.flet"), definition["file"]!.GetValue<string>());
        Assert.Equal(2, definition["line"]!.GetValue<int>());
        Assert.Equal(5, definition["column"]!.GetValue<int>());
    }

    [Fact]
    public async Task DefinitionCrossesFilesInTheProject()
    {
        WriteProject();
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject result = await client.CallToolStructuredAsync("frog_definition", new JsonObject
        {
            ["file"] = _folder.Full("main.flet"), ["line"] = 3, ["column"] = 7,
        });
        JsonObject definition = (JsonObject)result["definitions"]!.AsArray()
            .Single(item => item!["file"]!.GetValue<string>() == _folder.Full("game/math.flet"))!;
        Assert.Equal(2, definition["line"]!.GetValue<int>());
        Assert.Contains("isOdd", definition["lineText"]!.GetValue<string>());
    }

    [Fact]
    public async Task DefinitionOfALibraryFunctionOpensItsContract()
    {
        WriteProject();
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolStructuredAsync("frog_definition", new JsonObject
        {
            ["file"] = "main.flet", ["line"] = 3, ["column"] = 2,
        });
        // NativeNavigationToolTests covers natives in depth; here, only that `print` is not a dead end any more.
        JsonObject definition = (JsonObject)Assert.Single(result["definitions"]!.AsArray())!;
        Assert.Equal("contract", definition["origin"]!.GetValue<string>());
        Assert.EndsWith("std.fleti", definition["file"]!.GetValue<string>());
        Assert.Contains("native fun print(", definition["lineText"]!.GetValue<string>());
    }

    [Fact]
    public async Task ReferencesSpanTheProject()
    {
        WriteProject();
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject result = await client.CallToolStructuredAsync("frog_references", new JsonObject
        {
            ["file"] = "main.flet", ["line"] = 3, ["column"] = 8,
        });
        Assert.Equal("isOdd", result["symbol"]!.GetValue<string>());
        string[] files = result["references"]!.AsArray().Select(item => item!["file"]!.GetValue<string>()).Distinct().Order().ToArray();
        Assert.Equal([_folder.Full("game/math.flet"), _folder.Full("main.flet")], files);
        int all = result["count"]!.GetValue<int>();

        JsonObject withoutDeclaration = await client.CallToolStructuredAsync("frog_references", new JsonObject
        {
            ["file"] = "main.flet", ["line"] = 3, ["column"] = 8, ["includeDeclaration"] = false,
        });
        Assert.Equal(all - 1, withoutDeclaration["count"]!.GetValue<int>());
    }

    [Fact]
    public async Task HoverDescribesProjectAndLibrarySymbols()
    {
        WriteProject();
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject function = await client.CallToolStructuredAsync("frog_hover", new JsonObject
        {
            ["file"] = "game/math.flet", ["line"] = 2, ["column"] = 13,
        });
        Assert.True(function["found"]!.GetValue<bool>());
        Assert.Contains("isOdd", function["signature"]!.GetValue<string>());
        Assert.Contains("Int", function["signature"]!.GetValue<string>());

        JsonObject library = await client.CallToolStructuredAsync("frog_hover", new JsonObject
        {
            ["file"] = "main.flet", ["line"] = 3, ["column"] = 3,
        });
        Assert.True(library["found"]!.GetValue<bool>());
        Assert.Contains("print", library["signature"]!.GetValue<string>());
    }

    [Fact]
    public async Task NavigationReadsUnsavedSource()
    {
        WriteProject();
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolStructuredAsync("frog_definition", new JsonObject
        {
            ["file"] = "main.flet", ["line"] = 2, ["column"] = 7,
            ["source"] = "var first = 1\nprint(first)\n",
        });
        Assert.Equal("first", result["symbol"]!.GetValue<string>());
        Assert.Equal(1, result["definitions"]![0]!["line"]!.GetValue<int>());
    }

    [Fact]
    public async Task APositionOutsideTheFileIsAToolError()
    {
        WriteProject();
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolAsync("frog_hover", new JsonObject
        {
            ["file"] = "main.flet", ["line"] = 99, ["column"] = 1,
        });
        Assert.True(result["isError"]!.GetValue<bool>());
        Assert.Contains("outside the file", result["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task TestsRunWithTheirOutputsAndFailures()
    {
        _folder.Write($"{FletProjectManifest.DefaultFileName}", "include std\n");
        _folder.Write("math_test.flet",
            "fun testAdds() {\n    print(\"adding\")\n    if (1 + 1 != 2) {\n        throw Error(\"MATH\", \"broken\")\n    }\n}\n" +
            "fun test_fails() {\n    throw Error(\"EXPECTED\", \"this one fails\")\n}\n" +
            "fun helper(n: Int): Int {\n    return n\n}\n" +
            "fun testWithParameter(n: Int) {\n}\n");
        _folder.Write("script_test.flet", "print(\"top level\")\n");
        _folder.Write("broken_test.flet", "print(missing)\n");
        _folder.Write("main.flet", "print(\"not a test\")\n");
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject result = await client.CallToolStructuredAsync("frog_test", new JsonObject());

        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Equal(3, result["files"]!.GetValue<int>());
        Assert.Equal(2, result["passed"]!.GetValue<int>());
        Assert.Equal(1, result["failed"]!.GetValue<int>());
        JsonArray tests = result["tests"]!.AsArray();
        JsonObject adds = (JsonObject)tests.Single(test => test!["name"]!.GetValue<string>() == "testAdds")!;
        Assert.True(adds["passed"]!.GetValue<bool>());
        Assert.Equal("adding\n", adds["output"]!.GetValue<string>());
        JsonObject fails = (JsonObject)tests.Single(test => test!["name"]!.GetValue<string>() == "test_fails")!;
        Assert.False(fails["passed"]!.GetValue<bool>());
        Assert.Contains("this one fails", fails["error"]!["message"]!.GetValue<string>());
        Assert.Equal(8, fails["error"]!["line"]!.GetValue<int>());
        Assert.Contains(tests, test => test!["name"]!.GetValue<string>() == "script_test.flet");
        Assert.DoesNotContain(tests, test => test!["name"]!.GetValue<string>() == "helper");
        Assert.Equal("testWithParameter", result["skipped"]![0]!["name"]!.GetValue<string>());
        JsonObject broken = (JsonObject)result["compileErrors"]![0]!;
        Assert.EndsWith("broken_test.flet", broken["file"]!.GetValue<string>());
        Assert.Equal("FLET1202", broken["diagnostics"]![0]!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task TestsCanBeFilteredAndAimedAtOneFile()
    {
        _folder.Write("math_test.flet", "fun testOne() {\n}\nfun testTwo() {\n    throw Error(\"NO\", \"no\")\n}\n");
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject result = await client.CallToolStructuredAsync("frog_test", new JsonObject
        {
            ["path"] = "math_test.flet", ["filter"] = "one",
        });
        Assert.True(result["ok"]!.GetValue<bool>());
        Assert.Equal("testOne", Assert.Single(result["tests"]!.AsArray())!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task AFolderWithoutTestsSaysSo()
    {
        _folder.Write("main.flet", "print(1)\n");
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolStructuredAsync("frog_test", new JsonObject());
        Assert.True(result["ok"]!.GetValue<bool>());
        Assert.StartsWith("No test file", result["summary"]!.GetValue<string>());
    }

    [Fact]
    public async Task ASnippetRunsAndReturnsWhatItPrinted()
    {
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolStructuredAsync("frog_verify_snippet", new JsonObject
        {
            ["source"] = "List<Int> numbers = [1, 2, 3]\nfor (n in numbers) {\n    print(\"n =\", n)\n}\n",
        });
        Assert.True(result["ok"]!.GetValue<bool>());
        Assert.Equal("n = 1\nn = 2\nn = 3\n", result["output"]!.GetValue<string>());
        Assert.True(result["instructionsExecuted"]!.GetValue<long>() > 0);
    }

    [Fact]
    public async Task ASnippetThatDoesNotCompileReturnsDiagnosticsOnTheSnippet()
    {
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolStructuredAsync("frog_verify_snippet", new JsonObject
        {
            ["source"] = "print(\"before\")\nprint(count)\n",
        });
        Assert.False(result["compiled"]!.GetValue<bool>());
        Assert.False(result["ran"]!.GetValue<bool>());
        Assert.Equal("", result["output"]!.GetValue<string>());
        JsonObject diagnostic = (JsonObject)result["diagnostics"]![0]!;
        Assert.Equal("<snippet>", diagnostic["file"]!.GetValue<string>());
        Assert.Equal("FLET1202", diagnostic["code"]!.GetValue<string>());
        Assert.Equal(2, diagnostic["line"]!.GetValue<int>());
        Assert.Equal("print(count)", diagnostic["lineText"]!.GetValue<string>());
    }

    [Fact]
    public async Task ASnippetRuntimeErrorKeepsTheOutputBeforeIt()
    {
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolStructuredAsync("frog_verify_snippet", new JsonObject
        {
            ["source"] = "print(\"first\")\nList<Int> items = [1]\nprint(items[3])\n",
        });
        Assert.True(result["compiled"]!.GetValue<bool>());
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Equal("first\n", result["output"]!.GetValue<string>());
        Assert.Equal("FLET2501", result["error"]!["code"]!.GetValue<string>());
        Assert.Equal("<snippet>", result["error"]!["file"]!.GetValue<string>());
        Assert.Equal(3, result["error"]!["line"]!.GetValue<int>());
    }

    [Fact]
    public async Task ARunawaySnippetStopsAtItsBudget()
    {
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolStructuredAsync("frog_verify_snippet", new JsonObject
        {
            ["source"] = "var i = 0\nwhile (true) {\n    i = i + 1\n}\n",
            ["maxInstructions"] = 5000,
        });
        Assert.True(result["budgetExceeded"]!.GetValue<bool>());
        Assert.Equal("FLET5001", result["error"]!["code"]!.GetValue<string>());
        Assert.Equal(5000, result["instructionBudget"]!.GetValue<long>());
    }

    [Fact]
    public async Task ASnippetEntryFunctionReturnsItsResult()
    {
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolStructuredAsync("frog_verify_snippet", new JsonObject
        {
            ["source"] = "fun fib(n: Int): Int {\n    if (n < 2) {\n        return n\n    }\n    return fib(n - 1) + fib(n - 2)\n}\n" +
                         "fun main(): Int {\n    return fib(20)\n}\n",
            ["entry"] = "main",
        });
        Assert.True(result["ok"]!.GetValue<bool>());
        Assert.Equal("6765", result["result"]!.GetValue<string>());
    }

    [Fact]
    public async Task ASnippetCannotLoadNativeLibraries()
    {
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolStructuredAsync("frog_verify_snippet", new JsonObject
        {
            ["source"] = "extern \"c\" fun abs(value: Int32): Int32\nprint(abs(-3))\n",
        });
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.False(result["compiled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ASnippetsOutputIsCapped()
    {
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        JsonObject result = await client.CallToolStructuredAsync("frog_verify_snippet", new JsonObject
        {
            ["source"] = "var i = 0\nwhile (i < 20000) {\n    print(\"0123456789\")\n    i = i + 1\n}\n",
        });
        Assert.True(result["outputTruncated"]!.GetValue<bool>());
        Assert.Equal(64 * 1024, result["output"]!.GetValue<string>().Length);
    }
}
