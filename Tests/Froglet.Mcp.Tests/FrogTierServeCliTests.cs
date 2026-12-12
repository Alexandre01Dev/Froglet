using System.Diagnostics;
using Froglet.Mcp.Tests.Harness;
using Froglet.Tiering;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// <c>frog tier --serve</c> through the real <c>frog</c>: the warm frog FletVm keeps beside a page
/// (Tools/FletVm/Host/NativeTier.flet) builds what a separate <c>frog tier</c> builds, ends a request it cannot build
/// with the folder's failure file, drops a cancelled request, and ends with its input.
/// </summary>
public sealed class FrogTierServeCliTests : IDisposable
{
    private const string Logic = """
        fun fib(n: Int): Int {
            if (n < 2) {
                return n;
            }
            return fib(n - 1) + fib(n - 2);
        }
        print(str(fib(20)));
        """;

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = 180_000)]
    public async Task TheWarmFrogBuildsWhatFrogTierBuildsAndEndsWithItsInput()
    {
        _folder.Write("page/logic.flet", Logic);
        Assert.Equal(0, (await Frog(null, "build", "--bytecode", "logic.flet")).ExitCode);
        string module = _folder.Full("page/build/logic.fletbc");
        Assert.True(File.Exists(module));

        string once = _folder.Full("once"), served = _folder.Full("served"), missing = _folder.Full("missing");
        string cancelled = _folder.Full("cancelled");
        (int exitCode, string output, _) = await Frog(null, "tier", module, "-o", once);
        bool built = File.Exists(Path.Combine(once, FletModuleTier.ManifestFileName));
        Assert.True(built == (exitCode == 0), $"frog tier exited with {exitCode} and built {built}: {output}");

        // The warm request takes the server's first compilations, long enough for the cancel line to reach the queue
        // before the request it cancels is taken.
        string input =
            $"warm\t{module}\n" +
            $"{module}\t{cancelled}\n" +
            $"cancel\t{cancelled}\n" +
            $"{module}\t{served}\n" +
            $"{_folder.Full("page/build/none.fletbc")}\t{missing}\n" +
            "not a request\n";
        (int serveExit, string log, string error) = await Frog(input, "tier", "--serve");

        Assert.True(serveExit == 0, $"frog tier --serve exited with {serveExit}: {error}");
        Assert.Contains("warmed in", log);
        Assert.False(Directory.Exists(cancelled), log);
        Assert.Equal(built, File.Exists(Path.Combine(served, FletModuleTier.ManifestFileName)));
        if (built)
            Assert.Equal(Entries(once), Entries(served));
        else
            Assert.True(File.Exists(Path.Combine(served, FletModuleTier.FailureFileName)), log);
        Assert.True(File.Exists(Path.Combine(missing, FletModuleTier.FailureFileName)), log);
        Assert.Equal(3, log.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    /// <summary>The entry lines of a folder's manifest: what functions its library holds, in order.</summary>
    private static string[] Entries(string folder) =>
        File.ReadAllLines(Path.Combine(folder, FletModuleTier.ManifestFileName))
            .Where(line => line.StartsWith("entry", StringComparison.Ordinal))
            .ToArray();

    /// <summary>Runs the built frog in the test's page folder, with <paramref name="input"/> as its standard input.</summary>
    private async Task<(int ExitCode, string Output, string Error)> Frog(string? input, params string[] arguments)
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            WorkingDirectory = _folder.Full("page"),
        };
        start.ArgumentList.Add(RepositoryLayout.FrogAssemblyPath);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        start.Environment["FROG_HOME"] = _folder.Full("frog-home");

        using Process frog = Process.Start(start)!;
        Task<string> output = frog.StandardOutput.ReadToEndAsync();
        Task<string> error = frog.StandardError.ReadToEndAsync();
        if (input is not null)
            await frog.StandardInput.WriteAsync(input);
        frog.StandardInput.Close();
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(150));
        try
        {
            await frog.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            frog.Kill(entireProcessTree: true);
            throw new TimeoutException($"frog {string.Join(' ', arguments)} did not finish within 150 s.");
        }
        return (frog.ExitCode, (await output).Replace("\r\n", "\n"), (await error).Replace("\r\n", "\n"));
    }
}
