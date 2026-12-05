using Froglet.ProjectSystem;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>The real <c>frog</c>: <c>frog mcp</c> as a child process, and the <c>.mcp.json</c> <c>frog ai skills</c> writes.</summary>
public sealed class EndToEndTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private McpTestClient StartFrogMcp() =>
        McpTestClient.StartProcess("dotnet", [RepositoryLayout.FrogAssemblyPath, "mcp"], _folder.Path);

    [Fact]
    public async Task FrogMcpListsItsToolsChecksAFileAndRunsASnippet()
    {
        _folder.Write("broken.flet", "fun add(a: Int, b: Int): Int {\n    return a + b\n}\nprint(add(1))\n");
        await using (McpTestClient client = StartFrogMcp())
        {
            JsonObject initialized = await client.InitializeAsync("2025-06-18");
            Assert.Equal("2025-06-18", initialized["protocolVersion"]!.GetValue<string>());
            Assert.Equal("froglet", initialized["serverInfo"]!["name"]!.GetValue<string>());

            JsonObject list = await client.RequestAsync("tools/list");
            Assert.Equal(8, list["result"]!["tools"]!.AsArray().Count);

            JsonObject check = await client.CallToolStructuredAsync("frog_check", new JsonObject { ["path"] = "broken.flet" });
            Assert.Equal("FLET1205", check["diagnostics"]![0]!["code"]!.GetValue<string>());
            Assert.Equal(4, check["diagnostics"]![0]!["line"]!.GetValue<int>());

            JsonObject snippet = await client.CallToolStructuredAsync("frog_verify_snippet", new JsonObject
            {
                ["source"] = "var name = \"frog\"\nprint(\"Hello,\", name)\n",
            });
            Assert.Equal("Hello, frog\n", snippet["output"]!.GetValue<string>());

            // Nothing but protocol on standard output: the snippet's print was captured, not written there.
            Assert.Empty(client.UnparsedLines);
            await client.DisposeAsync();
            Assert.Equal(0, client.ExitCode);
        }
    }

    [Fact]
    public async Task TheMcpJsonThatFrogAiSkillsWritesStartsAWorkingServer()
    {
        _folder.Write($"{FletProjectManifest.DefaultFileName}", "include std\n");
        _folder.Write("main.flet", "print(missing)\n");

        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = _folder.Path,
        };
        foreach (string argument in new[] { RepositoryLayout.FrogAssemblyPath, "ai", "skills", "--plain" })
            start.ArgumentList.Add(argument);
        using (Process frog = Process.Start(start)!)
        {
            string output = await frog.StandardOutput.ReadToEndAsync();
            string error = await frog.StandardError.ReadToEndAsync();
            await frog.WaitForExitAsync();
            Assert.True(frog.ExitCode == 0, output + error);
            Assert.Contains("created .agents/skills/froglet/SKILL.md", output);
            Assert.Contains("created .mcp.json", output);
        }

        // Started exactly as an MCP client starts it: the command and arguments of .mcp.json, in the project.
        JsonObject entry = (JsonObject)JsonNode.Parse(_folder.Read(".mcp.json"))!["mcpServers"]!["froglet"]!;
        string command = entry["command"]!.GetValue<string>();
        string[] arguments = entry["args"]!.AsArray().Select(argument => argument!.GetValue<string>()).ToArray();
        Assert.Equal(["mcp"], arguments);
        if (command == "frog")
        {
            // This frog is the one on PATH; start the built one the same way.
            command = RepositoryLayout.FrogExecutablePath;
        }
        Assert.True(File.Exists(command), $"'{command}' does not exist");

        await using McpTestClient client = McpTestClient.StartProcess(command, arguments, _folder.Path);
        await client.InitializeAsync();
        JsonObject check = await client.CallToolStructuredAsync("frog_check", new JsonObject());
        Assert.Equal("FLET1202", check["diagnostics"]![0]!["code"]!.GetValue<string>());
        Assert.Equal(_folder.Full("main.flet"), check["diagnostics"]![0]!["file"]!.GetValue<string>());
    }

    [Fact]
    public async Task FrogHelpListsTheAiCommands()
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            WorkingDirectory = _folder.Path,
        };
        foreach (string argument in new[] { RepositoryLayout.FrogAssemblyPath, "help", "mcp", "--plain" })
            start.ArgumentList.Add(argument);
        using Process frog = Process.Start(start)!;
        string output = await frog.StandardOutput.ReadToEndAsync();
        await frog.WaitForExitAsync();
        Assert.Equal(0, frog.ExitCode);
        Assert.Contains("frog_verify_snippet", output);
    }
}
