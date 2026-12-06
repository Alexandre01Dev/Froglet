using Froglet.ProjectSystem;
using System.Diagnostics;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// Foreign libraries through the real <c>frog</c>: <c>frog add</c> of a package that carries C sources says what it
/// built, under which licence and from which upstream; <c>frog list</c> shows the same; <c>frog run</c> calls the
/// built library on the VM, the IL tier and natively with the same answer; and <c>frog add git+file://…@tag</c> takes a
/// Froglet package from a Git repository. Every run has its own <c>FROG_HOME</c>; nothing reaches the network.
/// </summary>
public sealed class FrogForeignLibraryCliTests : IDisposable
{
    private const int Timeout = 180_000;

    private const string FnvC = """
        #include <stddef.h>
        #include <stdint.h>
        __attribute__((visibility("default")))
        int64_t fnv1a64(const int64_t *values, size_t count) {
            uint64_t hash = 14695981039346656037ull;
            for (size_t index = 0; index < count; index++)
                for (int shift = 0; shift < 64; shift += 8) {
                    hash ^= ((uint64_t)values[index] >> shift) & 0xffu;
                    hash *= 1099511628211ull;
                }
            return (int64_t)hash;
        }
        """;

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = Timeout)]
    public async Task AddingANativePackageSaysWhatItBuiltAndRunGivesTheSameAnswerOnEveryTier()
    {
        if (OperatingSystem.IsWindows() || !HasTool("cc"))
            return;
        _folder.Write($"fnv/{FletProjectManifest.DefaultFileName}", """
            name fnv
            version 1.0.0
            froglet 0.1
            license MIT
            description FNV-1a hashing in C
            upstream https://example.org/fnv 1.0.0
            capabilities ffi
            include std
            native fnv source csrc fnv1a.c
            """);
        _folder.Write("fnv/LICENSE", "MIT License\n");
        _folder.Write("fnv/csrc/fnv1a.c", FnvC);
        _folder.Write("fnv/fnv.flet", """
            extern "fnv" fun fnv1a64(values: List<Int>): Int
            export fun hash(values: List<Int>): Int { return fnv1a64(values); }
            """);
        FrogRun publish = await Frog("fnv", "publish");
        Assert.True(publish.ExitCode == 0, publish.Output + publish.Error);

        _folder.Write($"app/{FletProjectManifest.DefaultFileName}", "include std\n");
        // A local list: the C backend does not take a list literal as a direct argument yet (FLETC1501).
        _folder.Write("app/main.flet",
            "import fnv.{hash};\nfun main(): Int {\n    List<Int> values = [1, 2, 3];\n    return hash(values);\n}\n");
        // The IL tier of frog run starts on top-level code, not on a named function.
        _folder.Write("app/il.flet", "import fnv.{hash};\nprint(hash([1, 2, 3]));\n");
        FrogRun add = await Frog("app", "add", "fnv");
        Assert.True(add.ExitCode == 0, add.Output + add.Error);
        Assert.Contains("granted: fnv 1.0.0 may use ffi", add.Output);
        Assert.Contains("native: fnv fnv", add.Output);
        Assert.Contains("built from 1 C file with", add.Output);
        Assert.Contains("fnv: license MIT · upstream https://example.org/fnv 1.0.0 · native: C/C++ sources", add.Output);

        FrogRun list = await Frog("app", "list");
        Assert.Contains("license MIT · upstream https://example.org/fnv 1.0.0", list.Output);

        string expected = Fnv(1, 2, 3).ToString();
        foreach (string[] command in (string[][])[["run", "--entry", "main", "--vm"], ["run", "--entry", "main", "--native"],
                     ["run", "il.flet", "--il"], ["run", "il.flet", "--vm"]])
        {
            string tier = string.Join(' ', command);
            FrogRun run = await Frog("app", command);
            Assert.True(run.ExitCode == 0, tier + ": " + run.Output + run.Error);
            Assert.Equal(expected, run.Output.Split('\n').Last(line => line.Length > 0).Trim());
        }

        // Without a compiler the error names the one that was asked for.
        Directory.Delete(_folder.Full("app/.frog"), recursive: true);
        FrogRun missing = await Frog("app", "install", "--cc", "/no/such/cc");
        Assert.Equal(1, missing.ExitCode);
        Assert.Contains("'/no/such/cc' named by --cc was not found", missing.Error);
    }

    [Fact(Timeout = Timeout)]
    public async Task AddTakesAFrogletPackageFromAGitTag()
    {
        if (!HasTool("git"))
            return;
        _folder.Write($"work/{FletProjectManifest.DefaultFileName}", "name gitlib\nversion 1.0.0\nfroglet 0.1\nlicense MIT\ninclude std\n");
        _folder.Write("work/gitlib.flet", "export fun greet(): String { return \"hello from git\"; }\n");
        string work = _folder.Full("work");
        Git(work, "init", "-q", "-b", "main");
        Git(work, "add", "-A");
        Git(work, "commit", "-q", "-m", "first");
        Git(work, "tag", "v1.0.0");
        Git(_folder.Path, "clone", "-q", "--bare", work, _folder.Full("gitlib.git"));
        string spec = "git+" + new Uri(_folder.Full("gitlib.git")).AbsoluteUri + "@v1.0.0";

        _folder.Write($"app/{FletProjectManifest.DefaultFileName}", "include std\nstartup main.flet root\n");
        _folder.Write("app/main.flet", "import gitlib.{greet};\nprint(greet());\n");

        FrogRun range = await Frog("app", "add", spec.Replace("@v1.0.0", "@^1.0", StringComparison.Ordinal));
        Assert.Equal(64, range.ExitCode);
        Assert.Contains("never a range", range.Error);

        FrogRun add = await Frog("app", "add", spec);
        Assert.True(add.ExitCode == 0, add.Output + add.Error);
        Assert.Contains("Added gitlib " + spec, add.Output);
        Assert.Contains($"dependency gitlib {spec}", _folder.Read($"app/{FletProjectManifest.DefaultFileName}"));
        string lockText = _folder.Read("app/frog.lock");
        Assert.Contains($"\"source\": \"{spec}\"", lockText);
        Assert.Contains("\"commit\": \"", lockText);
        Assert.Equal("hello from git", (await Frog("app", "run")).Output.Split('\n').Last(line => line.Length > 0));

        Directory.Delete(_folder.Full("app/.frog"), recursive: true);
        FrogRun frozen = await Frog("app", "install", "--frozen");
        Assert.True(frozen.ExitCode == 0, frozen.Output + frozen.Error);
    }

    [Fact(Timeout = Timeout)]
    public async Task AddWithABadVersionPrintsTheParseErrorNotAStackTrace()
    {
        _folder.Write($"app/{FletProjectManifest.DefaultFileName}", "include std\nstartup main.flet root\n");
        _folder.Write("app/main.flet", "print(\"hi\");\n");
        string manifest = _folder.Read($"app/{FletProjectManifest.DefaultFileName}");

        // A range bound past the largest version number used to throw out of FletVersionRange.TryParse.
        FrogRun tooLarge = await Frog("app", "add", "gitlib@^2147483647");
        Assert.Equal(64, tooLarge.ExitCode);
        Assert.Contains("invalid version range for gitlib: '^2147483647' has no upper bound: 2147483647 is the largest version number.",
            tooLarge.Error);
        AssertNoStackTrace(tooLarge);

        FrogRun malformed = await Frog("app", "add", "gitlib@1.x.3");
        Assert.Equal(64, malformed.ExitCode);
        Assert.Contains("invalid version range for gitlib: '1.x.3' is not a version.", malformed.Error);
        AssertNoStackTrace(malformed);

        FrogRun gitRange = await Frog("app", "add", "git+https://example.com/gitlib.git@^2147483647");
        Assert.Equal(64, gitRange.ExitCode);
        Assert.Contains("'^2147483647' is a version range", gitRange.Error);
        AssertNoStackTrace(gitRange);

        Assert.Equal(manifest, _folder.Read($"app/{FletProjectManifest.DefaultFileName}"));
    }

    private static void AssertNoStackTrace(FrogRun run)
    {
        Assert.DoesNotContain("Unhandled exception", run.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", run.Error, StringComparison.Ordinal);
    }

    [Fact(Timeout = Timeout)]
    public async Task TheHelpExplainsTheNativeAndGitOptions()
    {
        string install = (await Frog(null, "help", "install")).Output;
        Assert.Contains("--from-source", install);
        Assert.Contains("--allow-network-build", install);
        Assert.Contains("--cc", install);
        string add = (await Frog(null, "help", "add")).Output;
        Assert.Contains("git+https://", add);
        Assert.Contains("github:", add);
        FrogRun both = await Frog(null, "install", "--from-source", "--prebuilt");
        Assert.Equal(64, both.ExitCode);
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private sealed record FrogRun(int ExitCode, string Output, string Error);

    private static long Fnv(params long[] values)
    {
        ulong hash = 14695981039346656037;
        foreach (long value in values)
        {
            for (int shift = 0; shift < 64; shift += 8)
            {
                hash ^= ((ulong)value >> shift) & 0xff;
                hash *= 1099511628211;
            }
        }
        return (long)hash;
    }

    private static bool HasTool(string name)
    {
        try
        {
            using Process process = Process.Start(new ProcessStartInfo(name, "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true
            })!;
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static void Git(string directory, params string[] arguments)
    {
        ProcessStartInfo start = new("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in (string[])["-c", "user.name=Frog Tests", "-c", "user.email=frog@example.org",
                     "-c", "commit.gpgsign=false", "-c", "tag.gpgsign=false", .. arguments])
            start.ArgumentList.Add(argument);
        using Process git = Process.Start(start)!;
        string error = git.StandardError.ReadToEnd();
        git.WaitForExit();
        Assert.True(git.ExitCode == 0, $"git {string.Join(' ', arguments)}: {error}");
    }

    private async Task<FrogRun> Frog(string? folder, params string[] arguments)
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            WorkingDirectory = folder is null ? _folder.Path : _folder.Full(folder)
        };
        start.ArgumentList.Add(RepositoryLayout.FrogAssemblyPath);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        start.ArgumentList.Add("--plain");
        start.Environment["FROG_HOME"] = _folder.Full("frog-home");
        start.Environment.Remove("FROG_REGISTRY");
        start.Environment.Remove("FROG_TOKEN");

        using Process frog = Process.Start(start)!;
        frog.StandardInput.Close();
        Task<string> output = frog.StandardOutput.ReadToEndAsync();
        Task<string> error = frog.StandardError.ReadToEndAsync();
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(120));
        try
        {
            await frog.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            frog.Kill(entireProcessTree: true);
            throw new TimeoutException($"frog {string.Join(' ', arguments)} did not finish within 120 s.");
        }
        return new FrogRun(frog.ExitCode, (await output).Replace("\r\n", "\n"), (await error).Replace("\r\n", "\n"));
    }
}
