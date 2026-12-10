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

        (int exitCode, string output, string error) = await RunFrog("run", "--plain", "--native", "--entry", "main", "globals.flet");
        if (exitCode != 0 && error.Contains("No C compiler", StringComparison.OrdinalIgnoreCase))
            return;
        Assert.True(exitCode == 0, output + error);
        Assert.Equal("42", output.ReplaceLineEndings("\n").Trim().Split('\n')[^1]);
    }

    [Fact]
    public async Task ANativeProgramCutIntoPartsGivesTheAnswerAndAnEditCompilesOnlyItsPart()
    {
        // Five functions, each in a part of its own once parts are cut to a kilobyte (FROGLET_NATIVE_PART_KB).
        static string Program(int step) =>
            "Int base = 40\n" +
            "fun one(n: Int): Int { return n + 1 }\n" +
            $"fun two(n: Int): Int {{ return one(n) * {step} }}\n" +
            "fun three(n: Int): Int { return two(n) - 3 }\n" +
            "fun four(n: Int): Int { return three(n) + base }\n" +
            "fun main(): Int { return four(2) }\n";
        _folder.Write("parts.flet", Program(2));
        Dictionary<string, string> whole = new() { ["FROGLET_NATIVE_JOBS"] = "1" };
        Dictionary<string, string> cut = new() { ["FROGLET_NATIVE_JOBS"] = "4", ["FROGLET_NATIVE_PART_KB"] = "1" };

        // Cut: every part and the runtime compiled, the VM's answer ((2 + 1) * 2 - 3 + 40).
        (int exitCode, string output, string error) = await RunFrog(cut, "run", "--plain", "--native", "--entry", "main", "parts.flet");
        if (exitCode != 0 && error.Contains("No C compiler", StringComparison.OrdinalIgnoreCase))
            return;
        Assert.True(exitCode == 0, output + error);
        Assert.Equal("43", output.ReplaceLineEndings("\n").Trim().Split('\n')[^1]);
        System.Text.RegularExpressions.Match first =
            System.Text.RegularExpressions.Regex.Match(error, @"\(release, (\d+) units, (\d+) compiled\)");
        Assert.True(first.Success, error);
        int units = int.Parse(first.Groups[1].Value);
        Assert.True(units >= 3, error);
        Assert.Equal(units + 1, int.Parse(first.Groups[2].Value));

        // Whole (one compiler at a time): one unit compiled, the runtime's object reused.
        _folder.Write("parts.flet", Program(4));
        (exitCode, output, error) = await RunFrog(whole, "run", "--plain", "--native", "--entry", "main", "parts.flet");
        Assert.True(exitCode == 0, output + error);
        Assert.Equal("49", output.ReplaceLineEndings("\n").Trim().Split('\n')[^1]);
        Assert.Contains("(release, 1 unit, 1 compiled)", error);

        // One function edited: one part compiled again, the others and the runtime reused.
        _folder.Write("parts.flet", Program(3));
        (exitCode, output, error) = await RunFrog(cut, "run", "--plain", "--native", "--entry", "main", "parts.flet");
        Assert.True(exitCode == 0, output + error);
        Assert.Equal("46", output.ReplaceLineEndings("\n").Trim().Split('\n')[^1]);
        Assert.Contains($"(release, {units} units, 1 compiled)", error);

        // --dev is another set of flags: nothing of the release objects is reused.
        (exitCode, output, error) = await RunFrog(cut, "run", "--plain", "--native", "--dev", "--entry", "main", "parts.flet");
        Assert.True(exitCode == 0, output + error);
        Assert.Equal("46", output.ReplaceLineEndings("\n").Trim().Split('\n')[^1]);
        Assert.Contains($"(dev, {units} units, {units + 1} compiled)", error);
    }

    [Fact]
    public async Task ANativeProgramIsBuiltOnMimallocForWindowsUnlessToldOtherwise()
    {
        // allocator = auto (Docs/froglet/memory.md): a program built for Windows gets mimalloc, faster there; elsewhere
        // the C library's malloc. --malloc and the manifest's allocator line choose otherwise, the command line first.
        _folder.Write("globals.flet", "Int base = 40\nfun main(): Int {\n    return base + Int(2.9)\n}\nprint(main())\n");
        bool? auto = await BuildsOnMimalloc("run", "--plain", "--native", "globals.flet");
        if (auto is null)
            return;
        Assert.Equal(OperatingSystem.IsWindows(), auto);
        Assert.False(await BuildsOnMimalloc("run", "--plain", "--native", "--malloc", "malloc", "globals.flet"));
        Assert.False(await BuildsOnMimalloc("run", "--plain", "--native", "--malloc", "system", "globals.flet"));
        Assert.True(await BuildsOnMimalloc("run", "--plain", "--native", "--malloc", "mimalloc", "globals.flet"));
        _folder.Write("project.pad", "project {\n    include std\n    allocator = malloc\n}\n");
        Assert.False(await BuildsOnMimalloc("run", "--plain", "--native", "globals.flet"));
        Assert.True(await BuildsOnMimalloc("run", "--plain", "--native", "--malloc", "mimalloc", "globals.flet"));
        _folder.Write("project.pad", "project {\n    include std\n    allocator = mimalloc\n}\n");
        Assert.True(await BuildsOnMimalloc("run", "--plain", "--native", "globals.flet"));
        Assert.False(await BuildsOnMimalloc("run", "--plain", "--native", "--malloc", "malloc", "globals.flet"));

        (int exitCode, string output, string error) = await RunFrog("run", "--plain", "--native", "--malloc", "tcmalloc",
            "globals.flet");
        Assert.Equal(64, exitCode);
        Assert.Contains("--malloc 'tcmalloc' is not an allocator", output + error);
    }

    /// <summary>
    /// Runs frog on an empty native cache, so that it builds; the program must print 42. Whether mimalloc is in the
    /// program it built (its option names, <c>mimalloc_…</c>, which the C library's malloc has no reason to hold), or
    /// null without a C compiler.
    /// </summary>
    private async Task<bool?> BuildsOnMimalloc(params string[] arguments)
    {
        string cache = Path.Combine(_folder.Path, ".frog-home", "cache", "native");
        if (Directory.Exists(cache))
            Directory.Delete(cache, recursive: true);
        (int exitCode, string output, string error) = await RunFrog(arguments);
        if (exitCode != 0 && error.Contains("No C compiler", StringComparison.OrdinalIgnoreCase))
            return null;
        Assert.True(exitCode == 0, output + error);
        Assert.Equal("42", output.ReplaceLineEndings("\n").Trim().Split('\n')[^1]);
        string program = Path.Combine(Assert.Single(Directory.EnumerateDirectories(cache)),
            OperatingSystem.IsWindows() ? "program.exe" : "program");
        return System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(program)).Contains("mimalloc_", StringComparison.Ordinal);
    }

    private Task<(int ExitCode, string Output, string Error)> RunFrog(params string[] arguments) =>
        RunFrog(new Dictionary<string, string>(), arguments);

    private async Task<(int ExitCode, string Output, string Error)> RunFrog(IReadOnlyDictionary<string, string> environment,
        params string[] arguments)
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
        foreach ((string name, string value) in environment)
            start.Environment[name] = value;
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
