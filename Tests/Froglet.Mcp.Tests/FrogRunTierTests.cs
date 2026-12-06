using System.Diagnostics;
using System.Text.RegularExpressions;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// <c>frog run</c> on the typed tiers, through the real <c>frog</c>: the native tier's refusal names the backend's own
/// reason, the IL tier starts on an entry function, and the native program's entry function sees its globals.
/// </summary>
public sealed partial class FrogRunTierTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task ANativeRefusalNamesTheBackendsCodeAndWhereItStopped()
    {
        // A bare SortedSet has no element type, which the native collections need (FLETC1513). The program also
        // prints text, which once made frog blame strings instead.
        _folder.Write("refused.flet",
            "fun count(): Int {\n    var set = SortedSet()\n    set.add(3)\n    return set.length\n}\nprint(\"count\", count())\n");

        (int exitCode, string output, string error) = await RunFrog("run", "--plain", "--native", "refused.flet");

        Assert.NotEqual(0, exitCode);
        string all = output + error;
        Assert.Contains("FLETC1513: The C backend does not emit a SortedSet", all);
        // The message is wrapped to the terminal's width, so it is read with its whitespace collapsed.
        Assert.Contains("in 'count' at line 2", Whitespace().Replace(all, " "));
        Assert.Contains("frog explain FLETC1513", all);
        Assert.DoesNotContain("no strings", all);
        Assert.DoesNotContain("strings and print are not", all);
    }

    [Fact]
    public async Task TheIlTierStartsOnAnEntryFunctionAfterTheTopLevelCode()
    {
        _folder.Write("entry.flet", "Int base = 40\nfun main(): Int {\n    return base + Int(2.9)\n}\nprint(\"top level\")\n");

        (int exitCode, string output, string error) = await RunFrog("run", "--plain", "--il", "--entry", "main",
            "entry.flet");
        Assert.True(exitCode == 0, output + error);
        Assert.Equal(["top level", "42"], output.ReplaceLineEndings("\n").Trim().Split('\n'));

        // A failure in the entry function ends the run as on the VM: its code, exit code 2.
        _folder.Write("fails.flet", "fun main(): Int {\n    return check(1)\n}\nfun check(n: Int): Int { panic(\"boom\") }\n");
        (int failed, string failedOutput, string failedError) = await RunFrog("run", "--plain", "--il", "--entry",
            "main", "fails.flet");
        Assert.Equal(2, failed);
        Assert.Contains("FLET2010", failedOutput + failedError);
    }

    [Fact]
    public async Task ANativeEntryFunctionSeesTheGlobalsTheTopLevelCodeSet()
    {
        _folder.Write("globals.flet", "Int base = 40\nfun main(): Int {\n    return base + Int(2.9)\n}\n");

        (int exitCode, string output, string error) = await RunFrog("run", "--plain", "--native", "globals.flet");
        if (exitCode != 0 && error.Contains("No C compiler", StringComparison.OrdinalIgnoreCase))
            return;
        Assert.True(exitCode == 0, output + error);
        Assert.Equal("42", output.ReplaceLineEndings("\n").Trim().Split('\n')[^1]);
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
        // A home of its own, so the native cache of the user's ~/.frog is left alone.
        start.Environment["FROG_HOME"] = Path.Combine(_folder.Path, ".frog-home");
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

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
