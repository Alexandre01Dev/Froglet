using System.Diagnostics;
using System.Text.Json;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// The language workbench through the real <c>frog</c> (Docs/DESIGN-LANG-WORKBENCH.md): the dialogue language ships
/// beside frog, <c>frog lower</c> prints what a .dlg file becomes or its source map, and <c>frog run</c> runs a .flet
/// file that includes one.
/// </summary>
public sealed class FrogLowerTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private string Example(string name) =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, "Examples", "Froglet", "dialogue", name));

    [Fact]
    public async Task FrogLowerPrintsTheTypedModuleADialogueBecomes()
    {
        _folder.Write("tavern.dlg", Example("tavern.dlg"));

        (int exitCode, string output, string error) = await RunFrog("lower", "--plain", "tavern.dlg");

        Assert.True(exitCode == 0, output + error);
        string expected = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "Editors", "Languages", "dialogue", "corpus", "expected", "tavern.flet"));
        Assert.Equal(expected.ReplaceLineEndings("\n"), output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task FrogLowerMapListsWhereEachGeneratedPieceComesFrom()
    {
        string source = Example("tavern.dlg");
        _folder.Write("tavern.dlg", source);

        (int exitCode, string output, string error) = await RunFrog("lower", "--plain", "--map", "tavern.dlg");

        Assert.True(exitCode == 0, output + error);
        using JsonDocument map = JsonDocument.Parse(output);
        JsonElement[] verbatim = map.RootElement.GetProperty("segments").EnumerateArray()
            .Where(segment => segment.GetProperty("verbatim").GetBoolean()).ToArray();
        Assert.Contains(verbatim, segment => source.Substring(segment.GetProperty("sourceStart").GetInt32(),
            segment.GetProperty("sourceLength").GetInt32()) == "gold >= 5");
    }

    [Fact]
    public async Task FrogLowerReportsAnUnresolvedSceneInTheDialogueFile()
    {
        _folder.Write("broken.dlg", "dialogue broken()\n\nscene intro\n    choice \"Leave\" -> outsde\nend\n");

        (int exitCode, string output, string error) = await RunFrog("lower", "--plain", "broken.dlg");

        Assert.Equal(1, exitCode);
        string all = output + error;
        Assert.Contains("FLW1101", all);
        Assert.Contains("broken.dlg:4:23", all);
    }

    [Fact]
    public async Task FrogRunRunsAFletFileThatIncludesADialogue()
    {
        _folder.Write("tavern.dlg", Example("tavern.dlg"));
        _folder.Write("main.flet", Example("main.flet"));

        (int exitCode, string output, string error) = await RunFrog("run", "--plain", "main.flet");

        Assert.True(exitCode == 0, output + error);
        Assert.Equal(Example("expected-output.txt").ReplaceLineEndings("\n"), output.ReplaceLineEndings("\n"));
    }

    private async Task<(int ExitCode, string Output, string Error)> RunFrog(params string[] arguments)
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = _folder.Path,
        };
        start.Environment["FROG_HOME"] = Path.Combine(_folder.Path, ".frog-home");
        start.Environment.Remove("FROGLET_LANGUAGES");
        start.ArgumentList.Add(RepositoryLayout.FrogAssemblyPath);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process frog = Process.Start(start)!;
        Task<string> output = frog.StandardOutput.ReadToEndAsync();
        Task<string> error = frog.StandardError.ReadToEndAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(2));
        try
        {
            await frog.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            frog.Kill(entireProcessTree: true);
            throw;
        }
        return (frog.ExitCode, await output, await error);
    }
}
