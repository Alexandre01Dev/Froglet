using Froglet.Packages;
using Xunit;

namespace Froglet.CodeRun.Tests;

/// <summary>
/// The Canon examples a reader can run in the browser, checked as <c>frog publish</c> checks them before it publishes
/// (Tools/FrogCli/Cli.Registry.cs, <c>CheckRunnableExamples</c>): the package packed as it would be published, the
/// browser's verdict on it and on the Canon packages it uses (<see cref="FrogRunnableWorkspace.WhyNotRunnable"/>), its
/// README's <c>```froglet run</c> blocks read by <see cref="CodeRunExampleReader"/> and run by the page's runner
/// (<see cref="CodeRunner"/>: its workspace, budgets, virtual clock, no network, files nor processes), each output
/// compared as publish compares it. Every block of Canon's documentation also runs on the three tiers over frogsys
/// (Tests/Froglet.Tests/CanonExampleTests.cs); this is the browser's half, for the packages a browser can run.
/// </summary>
public sealed class CanonBrowserExampleTests
{
    public static TheoryData<string> Packages()
    {
        TheoryData<string> data = new();
        foreach (string folder in Directory.EnumerateDirectories(Path.Combine(RepositoryRoot(), "Packages", "canon")).Order(StringComparer.Ordinal))
            data.Add(Path.GetFileName(folder));
        return data;
    }

    [Theory]
    [MemberData(nameof(Packages))]
    public void ARunBlockPassesFrogPublishsCheck_AndOnlyWhereABrowserRunsIt(string package)
    {
        string root = RepositoryRoot();
        string readme = Path.Combine(root, "Packages", "canon", package, "README.md");
        List<CodeRunExampleRead> reads = [.. CodeRunExampleReader.ReadMarkdown("README.md", File.ReadAllText(readme))];
        List<FrogRunnablePackage> closure = [];
        Closure(root, package, closure);
        string? reason = closure
            .Select(packed => FrogRunnableWorkspace.WhyNotRunnable(packed.Name, FrogFolderRegistry.Describe(packed.Archive, out _)))
            .FirstOrDefault(why => why is not null);
        if (reason is not null)
        {
            Assert.True(reads.Count == 0,
                $"canon.{package}: a browser cannot run it ({reason}), so its README's blocks are ```froglet, without run.");
            return;
        }
        Assert.True(reads.Count > 0, $"canon.{package} runs in a browser: its README's examples are ```froglet run blocks.");

        string workspace = Path.Combine(Path.GetTempPath(), "canon-browser-" + Guid.NewGuid().ToString("N"));
        try
        {
            CodeRunner runner = new(workspace, closure);
            foreach (CodeRunExampleRead read in reads)
            {
                Assert.True(read.Example is not null, $"canon.{package} README {read.Origin}: {read.Error}");
                CodeRunExample example = read.Example!;
                Assert.True(example.Runs, $"canon.{package} README {read.Origin} is not run.");
                // The VM, as the page runs it; frog publish adds the IL tier through frog's own executor, and the
                // three tiers are CanonExampleTests'.
                CodeRunResult result = runner.Run(example.ToRequest());
                Assert.True(example.Expect.Mismatch(result) is null,
                    $"canon.{package} README {read.Origin}: {example.Expect.Mismatch(result)}\n{result.Stderr}");
            }
        }
        finally
        {
            if (Directory.Exists(workspace))
                Directory.Delete(workspace, recursive: true);
        }
    }

    /// <summary>The package packed as <c>frog publish</c> packs it, then the Canon packages it uses, once each.</summary>
    private static void Closure(string root, string package, List<FrogRunnablePackage> closure)
    {
        FrogProject project = FrogProject.LoadExact(Path.Combine(root, "Packages", "canon", package));
        FrogPublisher.FrogPackPreview packed = FrogPublisher.Pack(project);
        if (closure.Any(known => known.Name == packed.Name))
            return;
        closure.Add(new FrogRunnablePackage(packed.Name, packed.Version, packed.Integrity, packed.Archive));
        foreach (string dependency in project.Package.Dependencies.Select(dependency => dependency.Name))
        {
            if (dependency.StartsWith("canon.", StringComparison.Ordinal))
                Closure(root, dependency["canon.".Length..], closure);
        }
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Froglet.sln was not found above the test output.");
    }
}
