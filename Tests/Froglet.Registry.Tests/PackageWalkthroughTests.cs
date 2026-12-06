using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// The package walkthroughs under <c>Examples/FrogPackages/walkthroughs</c>, one per feature (publish, add, lock, yank),
/// run as written: every <c>$ frog …</c> line of their <c>console</c> blocks runs with the real <c>frog</c> against a
/// frogpkg started here, in a copy of <c>Examples/FrogPackages</c>, and must print the lines written under it, in order,
/// and end with the exit code written after it (<c># exits 1</c>; 0 otherwise).
/// </summary>
public sealed partial class PackageWalkthroughTests
{
    /// <summary>Every walkthrough, in the order the walkthroughs README lists them.</summary>
    public static readonly string[] Names = ["publish", "add", "lock", "yank"];

    public static TheoryData<string> Walkthroughs => new(Names);

    [Theory]
    [MemberData(nameof(Walkthroughs))]
    public async Task TheWalkthroughRunsAsWritten(string name)
    {
        string examples = Path.Combine(Root, "Examples", "FrogPackages");
        IReadOnlyList<Step> steps = Parse(File.ReadAllText(Path.Combine(examples, "walkthroughs", name + ".md")));
        Assert.Contains(steps, step => step.Command[0] == "frog");

        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        string work = Path.Combine(registry.Root, "work");
        foreach (string folder in new[] { "libraries", "weather", "walkthroughs" })
            CopyFolder(Path.Combine(examples, folder), Path.Combine(work, folder));
        Dictionary<string, string> environment = new()
        {
            ["FROG_HOME"] = Path.Combine(registry.Root, "home"),
            ["FROG_REGISTRY"] = registry.Address.ToString().TrimEnd('/'),
            ["FROG_TOKEN"] = token,
            ["NO_COLOR"] = "1",
        };

        string directory = work;
        StringBuilder transcript = new();
        foreach (Step step in steps)
        {
            transcript.Append("$ ").AppendLine(string.Join(' ', step.Command));
            (int exit, string output, directory) = await Execute(step.Command, work, directory, environment);
            transcript.AppendLine(output);
            Assert.True(exit == step.Exit,
                $"{name}.md, line {step.Line}: '{string.Join(' ', step.Command)}' exited with {exit}, not {step.Exit}.\n{transcript}");
            string? missing = FirstMissing(step.Expected, output);
            Assert.True(missing is null,
                $"{name}.md, line {step.Line}: '{string.Join(' ', step.Command)}' did not print \"{missing}\" (in order).\n{transcript}");
        }
    }

    [Fact]
    public void TheWalkthroughsReadmeListsEveryWalkthrough_AndTheyUseOnlyCommandsTheTestKnows()
    {
        string folder = Path.Combine(Root, "Examples", "FrogPackages", "walkthroughs");
        string[] files = Directory.GetFiles(folder, "*.md").Select(Path.GetFileNameWithoutExtension).Where(file => file != "README").Order().ToArray()!;
        Assert.Equal(Names.Order(), files);
        string readme = File.ReadAllText(Path.Combine(folder, "README.md"));
        foreach (string name in Names)
            Assert.Contains($"[{name}.md]({name}.md)", readme);
        foreach (string name in Names)
        {
            foreach (Step step in Parse(File.ReadAllText(Path.Combine(folder, name + ".md"))))
                Assert.Contains(step.Command[0], new[] { "frog", "cd", "cat", "rm" });
        }
    }

    [Fact]
    public void TheParser_ReadsCommands_TheirOutput_AndTheirExitCode()
    {
        IReadOnlyList<Step> steps = Parse("""
            Text, then a block in another language is ignored:

            ```bash
            $ frog nothing
            ```

            ```console
            $ cd weather
            $ frog add json   # exits 1
            error: json 1.0.0 is too new
              frog add json@1.0.0

            $ frog run
            { "city": "Lyon" }
            ```
            """);
        Assert.Equal(3, steps.Count);
        Assert.Equal(["cd", "weather"], steps[0].Command);
        Assert.Empty(steps[0].Expected);
        Assert.Equal(["frog", "add", "json"], steps[1].Command);
        Assert.Equal(1, steps[1].Exit);
        Assert.Equal(["error: json 1.0.0 is too new", "frog add json@1.0.0"], steps[1].Expected);
        Assert.Equal(0, steps[2].Exit);
        Assert.Equal(13, steps[2].Line);

        Assert.Null(FirstMissing(["a", "c"], "a\nb\nc\n"));
        Assert.Equal("a", FirstMissing(["c", "a"], "a\nb\nc\n"));
        Assert.Equal("d", FirstMissing(["a", "d"], "a\nb\nc\n"));
    }

    /// <summary>One <c>$ …</c> line: the command, the line it is on, the exit code it must end with, the lines it must print.</summary>
    private sealed record Step(string[] Command, int Line, int Exit, IReadOnlyList<string> Expected);

    [GeneratedRegex(@"\s+#\s*exits\s+(\d+)\s*$")]
    private static partial Regex ExitComment();

    private static IReadOnlyList<Step> Parse(string markdown)
    {
        List<Step> steps = [];
        string[] lines = markdown.ReplaceLineEndings("\n").Split('\n');
        bool inConsole = false;
        bool inOther = false;
        string[]? command = null;
        int commandLine = 0;
        int exit = 0;
        List<string> expected = [];
        void Flush()
        {
            if (command is not null)
                steps.Add(new Step(command, commandLine, exit, expected.ToArray()));
            command = null;
            expected.Clear();
        }
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index].Trim();
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                if (inConsole || inOther)
                {
                    Flush();
                    inConsole = inOther = false;
                }
                else if (line == "```console")
                    inConsole = true;
                else
                    inOther = true;
                continue;
            }
            if (!inConsole)
                continue;
            if (line.StartsWith("$ ", StringComparison.Ordinal))
            {
                Flush();
                string text = line[2..];
                Match comment = ExitComment().Match(text);
                exit = comment.Success ? int.Parse(comment.Groups[1].Value) : 0;
                if (comment.Success)
                    text = text[..comment.Index];
                command = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                commandLine = index + 1;
            }
            else if (command is not null && line.Length > 0)
                expected.Add(line);
        }
        return steps;
    }

    /// <summary>The first expected line not found in the output after the previous one (null when all are).</summary>
    private static string? FirstMissing(IReadOnlyList<string> expected, string output)
    {
        string[] lines = output.ReplaceLineEndings("\n").Split('\n');
        int at = 0;
        foreach (string wanted in expected)
        {
            while (at < lines.Length && !lines[at].Contains(wanted, StringComparison.Ordinal))
                at++;
            if (at == lines.Length)
                return wanted;
            at++;
        }
        return null;
    }

    /// <summary>Runs one command in <paramref name="directory"/>: its exit code, what it printed, the folder it leaves.</summary>
    private static async Task<(int Exit, string Output, string Directory)> Execute(string[] command, string work, string directory,
        Dictionary<string, string> environment)
    {
        switch (command[0])
        {
            case "cd":
                string target = Inside(work, Path.Combine(directory, command[1]));
                Assert.True(Directory.Exists(target), "no folder " + target);
                return (0, "", target);
            case "cat":
                return (0, File.ReadAllText(Inside(work, Path.Combine(directory, command[1]))), directory);
            case "rm":
                Assert.Equal("-r", command[1]);
                Directory.Delete(Inside(work, Path.Combine(directory, command[2])), recursive: true);
                return (0, "", directory);
            case "frog":
                (int exit, string output) = await Frog(command[1..], directory, environment);
                return (exit, output, directory);
            default:
                throw new InvalidOperationException("The walkthroughs run frog, cd, cat and rm -r only: " + command[0]);
        }
    }

    private static string Inside(string work, string path)
    {
        string full = Path.GetFullPath(path);
        Assert.StartsWith(Path.GetFullPath(work), full);
        return full;
    }

    internal static async Task<(int Exit, string Output)> Frog(string[] arguments, string directory, Dictionary<string, string> environment)
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            WorkingDirectory = directory,
            // frog writes UTF-8 (FrogCommandLine); the default is the console's code page, which mangles ✓ and ✗ on Windows.
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach ((string key, string value) in environment)
            start.Environment[key] = value;
        start.ArgumentList.Add(FrogAssembly);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process frog = Process.Start(start)!;
        frog.StandardInput.Close();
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
        return (frog.ExitCode, await output + await error);
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (string folder in Directory.GetDirectories(from))
        {
            string name = Path.GetFileName(folder);
            if (name is not (".frog" or "bin" or "obj"))
                CopyFolder(folder, Path.Combine(to, name));
        }
    }

    private static readonly Lazy<string> RootLazy = new(() =>
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("No Froglet.sln above " + AppContext.BaseDirectory);
    });

    private static string Root => RootLazy.Value;

    /// <summary>The frog the test project builds first (a project reference that is not linked), in the same configuration.</summary>
    private static string FrogAssembly
    {
        get
        {
#if DEBUG
            const string configuration = "Debug";
#else
            const string configuration = "Release";
#endif
            string path = Path.Combine(Root, "Tools", "FrogCli", "bin", configuration, "net10.0", "frog.dll");
            Assert.True(File.Exists(path), $"frog was not built at '{path}'.");
            return path;
        }
    }
}
