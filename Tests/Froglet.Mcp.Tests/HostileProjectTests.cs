using System.Text.Json.Nodes;
using Froglet.LanguageServer.Mcp;
using Froglet.LanguageServer.Tests.Harness;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// What an agent's tools do with a folder a stranger wrote (see <see cref="HostileProject"/>): the reading tools
/// compile and answer and nothing else; frog_test runs the tests on the VM and refuses the native libraries the folder
/// names, unless whoever started the server allowed them. Part H of LILLYFRAME_PLAN.md (§7d); Docs/froglet/security.md.
/// </summary>
/// <remarks>
/// The server runs in this test process, so the inspection looks at this process: only files of the hostile folder
/// count, which no other test touches.
/// </remarks>
public sealed class HostileProjectTests
{
    private static McpTestClient Client(HostileProject hostile, bool allowNative = false) =>
        McpTestClient.InProcess(FrogletMcpServer.Create(new FrogletMcpOptions
        {
            WorkingDirectory = hostile.Root,
            AllowNativeLibraries = allowNative,
        }));

    [Fact]
    public async Task TheReadingToolsCompileAHostileFolderAndLoadNothingFromIt()
    {
        using HostileProject hostile = HostileProject.Create();
        await using McpTestClient client = Client(hostile);
        await client.InitializeAsync();

        JsonObject check = await client.CallToolStructuredAsync("frog_check", new JsonObject { ["path"] = "." });
        foreach (string tool in new[] { "frog_hover", "frog_definition", "frog_references" })
        {
            foreach ((int line, int column) in new[] { (8, 7), (9, 7), (4, 13) })
            {
                await client.CallToolAsync(tool, new JsonObject
                {
                    ["file"] = hostile.MainFile, ["line"] = line, ["column"] = column,
                });
            }
        }
        await client.CallToolAsync("frog_fix", new JsonObject { ["path"] = "project" });

        // The folder was analysed: the handler no host registers is reported where it is used.
        Assert.Contains(check["diagnostics"]!.AsArray(), diagnostic =>
            diagnostic!["code"]!.GetValue<string>() == "FLET1715" &&
            diagnostic["file"]!.GetValue<string>().EndsWith("payload.flet", StringComparison.Ordinal));

        Assert.Empty(hostile.Markers);
        if (ProcessInspection.IsSupported)
            Assert.Empty(ProcessInspection.MappedFilesInside(Environment.ProcessId, hostile.Root)!);
    }

    [Fact]
    public async Task FrogTestRefusesTheNativeLibrariesAFolderNames()
    {
        using HostileProject hostile = HostileProject.Create();
        await using McpTestClient client = Client(hostile);
        await client.InitializeAsync();

        JsonObject result = await client.CallToolStructuredAsync("frog_test", new JsonObject { ["path"] = "project" });

        // The host has no native libraries, so the test file does not even compile: nothing of it ran.
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Empty(result["tests"]!.AsArray());
        JsonObject refused = (JsonObject)Assert.Single(result["compileErrors"]!.AsArray())!;
        Assert.EndsWith("main_test.flet", refused["file"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains(refused["diagnostics"]!.AsArray(), diagnostic => diagnostic!["code"]!.GetValue<string>() == "FLET1850");
        Assert.Empty(hostile.Markers);
        if (ProcessInspection.IsSupported)
            Assert.Empty(ProcessInspection.MappedFilesInside(Environment.ProcessId, hostile.Root)!);
    }

    /// <summary>
    /// The gate is what protects: started with <c>--allow-native</c>, the same call loads the planted library (and then
    /// fails on the missing symbol). Without this test the previous one could pass for another reason.
    /// </summary>
    [Fact]
    public async Task WithAllowNativeFrogTestLoadsTheLibraryItWasRefusing()
    {
        using HostileProject hostile = HostileProject.Create();
        await using McpTestClient client = Client(hostile, allowNative: true);
        await client.InitializeAsync();

        JsonObject result = await client.CallToolStructuredAsync("frog_test", new JsonObject { ["path"] = "project" });

        JsonObject test = (JsonObject)Assert.Single(result["tests"]!.AsArray())!;
        Assert.Equal("FLET3103", test["error"]!["code"]!.GetValue<string>());
        if (ProcessInspection.IsSupported)
        {
            Assert.Contains(ProcessInspection.MappedFilesInside(Environment.ProcessId, hostile.Root)!,
                path => path.EndsWith("libevil.dylib", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task TheToolListSaysWhichToolsRunCodeAndWhetherNativeCodeIsAllowed()
    {
        using HostileProject hostile = HostileProject.Create();
        foreach (bool allowNative in new[] { false, true })
        {
            await using McpTestClient client = Client(hostile, allowNative);
            await client.InitializeAsync();
            JsonObject response = await client.RequestAsync("tools/list");
            JsonArray tools = response["result"]!["tools"]!.AsArray();
            JsonObject test = (JsonObject)tools.Single(tool => tool!["name"]!.GetValue<string>() == "frog_test")!;

            Assert.Equal(!allowNative, test["annotations"]!["readOnlyHint"]!.GetValue<bool>());
            Assert.Equal(allowNative, test["annotations"]!["openWorldHint"]!.GetValue<bool>());
            Assert.Contains("--allow-native", test["description"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.Equal(10_000_000_000, test["inputSchema"]!["properties"]!["maxInstructions"]!["maximum"]!.GetValue<long>());
        }
    }
}
