using System.Diagnostics;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// The native runtime's code name, CCMEL, through the real <c>frog</c>: <c>frog --version</c> names it, and the
/// hidden <c>--ccmel</c> option is exactly <c>--native</c>.
/// </summary>
public sealed class FrogNativeRuntimeNameTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task FrogVersionNamesTheNativeRuntime()
    {
        (int exitCode, string output, string error) = await RunFrog("--version", "--plain");
        Assert.True(exitCode == 0, output + error);
        Assert.Contains("native runtime: CCMEL (CCMEL's Chocolate Milk Execution Layer)", output);
    }

    [Fact]
    public async Task CcmelIsTheNativeTierAndCannotBeCombinedWithAnotherTier()
    {
        _folder.Write("square.flet", "fun square(n: Int): Int {\n    return n * n\n}\nprint(\"square\", square(7))\n");

        (int exitCode, string output, string error) = await RunFrog("run", "--plain", "--ccmel", "square.flet");
        if (exitCode != 0 && error.Contains("No C compiler", StringComparison.OrdinalIgnoreCase))
            return; // a machine without clang or gcc: --native would refuse the same way
        Assert.True(exitCode == 0, output + error);
        Assert.Contains("square 49", output);
        Assert.Contains("natively", output + error);

        (int both, _, string bothError) = await RunFrog("run", "--plain", "--ccmel", "--native", "square.flet");
        Assert.Equal(0, both); // the same tier twice is not a conflict
        (int conflict, _, string conflictError) = await RunFrog("run", "--plain", "--ccmel", "--il", "square.flet");
        Assert.NotEqual(0, conflict);
        Assert.Contains("single execution tier", conflictError + bothError);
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
        // A frog home of its own: "compiled natively" is printed only when the binary is not in the native cache
        // yet, and the user's ~/.frog/cache keeps it from the previous run, which made the test pass only once.
        start.Environment["FROG_HOME"] = _folder.Full(".frog-home");
        start.ArgumentList.Add(RepositoryLayout.FrogAssemblyPath);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process frog = Process.Start(start)!;
        Task<string> output = frog.StandardOutput.ReadToEndAsync();
        Task<string> error = frog.StandardError.ReadToEndAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(2));
        await frog.WaitForExitAsync(timeout.Token);
        return (frog.ExitCode, await output, await error);
    }
}
