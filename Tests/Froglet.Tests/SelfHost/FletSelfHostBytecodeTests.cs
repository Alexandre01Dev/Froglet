using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Platforms;
using Froglet.Extensions;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Froglet.Text;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.Tests.SelfHost;

/// <summary>
/// The self-hosted bytecode compiler (Tools/FletSelfHost/Compilation) against the C# one. Both compile the same file
/// the same way, against the same host: what <c>FletCompilation</c> does for a file with no project manifest, on the
/// compilation platform's pass (<c>CompilePlatform</c>) — the entry parsed; the extension pipeline over the host's
/// (empty) package set; the platform selection of a project with no 'platforms' line; the module graph
/// (<see cref="SourceModuleGraphBuilder"/>) with the default standard library; then <see cref="BytecodeCompiler"/> in the
/// gradual edition. Their canonical dumps (<see cref="FletSelfHostModuleDump"/>) must be equal, diagnostics included;
/// a program the port compiled then runs on the C# virtual machine, read back from its dump, and must print what the
/// C# compiler's module prints.
/// </summary>
/// <remarks>
/// A file is skipped, and counted as such, when it needs what the port leaves out: the Froglet side reports one of the
/// FLETSH diagnostics (extension lowering, platform constructs, synthesized source, module providers). Left out on
/// both sides: the manifest, the other targeted platforms' passes and their merge, and host analyzers (the host has
/// none).
/// </remarks>
public sealed class FletSelfHostBytecodeTests(ITestOutputHelper log)
{
    /// <summary>The compilation the port reproduces, in C#: its module (null when it fails) and diagnostics.</summary>
    public static (BytecodeModule? Module, IReadOnlyList<Diagnostic> Diagnostics) Compile(string path, FletHost host)
    {
        SourceText text = SourceText.From(File.ReadAllText(path, Encoding.UTF8), path);
        SyntaxTree parsed = SyntaxTree.Parse(text);
        FletProjectSettings settings = FletProjectSettings.WithDefaultStandardLibrary(text);
        DiagnosticBag packageDiagnostics = new();
        FletPackageSet packageSet = FletPackageResolver.Resolve(
            [.. host.Packages], packageDiagnostics, text, new TextSpan(0, 0));
        if (packageDiagnostics.Count > 0)
            return (null, packageDiagnostics.ToArray());
        if (parsed.Diagnostics.Count > 0 && packageSet.Features.Count == 0)
            return (null, parsed.Diagnostics);

        FletPlatformSet targeted = FletProjectPlatforms.None(path).TargetedFor(host.Platform);
        FletPlatformSelection selection = new(targeted, host.Platform, explicitTargets: false);
        FletPlatformPassResults passes = new(targeted);
        selection.BeginPass(host.Platform);
        FletExtensionPipeline pipeline = new(packageSet, settings, host.LoweringHandlers);
        DiagnosticBag loweringDiagnostics = new();
        SourceText selectedEntry = selection.Select(text, pipeline.ParseWithSyntaxes);
        SyntaxTree entryTree = ReferenceEquals(selectedEntry, text)
            ? pipeline.ReparseAndLowerEntry(parsed, loweringDiagnostics)
            : pipeline.ParseAndLower(selectedEntry, loweringDiagnostics);
        if (entryTree.Diagnostics.Count > 0)
            return (null, entryTree.Diagnostics);
        if (loweringDiagnostics.Count > 0)
            return (null, loweringDiagnostics.ToArray());
        if (FletSourceSynthesis.Generate(entryTree, host.BuildTarget) is { } decoders)
        {
            entryTree = pipeline.ParseAndLower(entryTree.Text.Append("\n" + decoders), loweringDiagnostics);
            if (loweringDiagnostics.Count > 0)
                return (null, loweringDiagnostics.ToArray());
        }
        if (entryTree.Diagnostics.Count > 0)
            return (null, entryTree.Diagnostics);

        SourceModuleGraphResult graph = SourceModuleGraphBuilder.Build(entryTree, host, settings, pipeline, selection);
        if (!graph.IsSuccess)
            return (null, [.. graph.Diagnostics, .. pipeline.AllowDiagnostics]);
        BytecodeCompiler compiler = new(graph.Graph!, host, FletEdition.Gradual)
        {
            TypeProbes = passes.ArmProbes(selection),
            SelectedPlatform = selection.Platform
        };
        FletCompilationResult result = compiler.Compile();
        return (result.Module, [.. result.Diagnostics, .. pipeline.AllowDiagnostics]);
    }

    /// <summary>The dump of <see cref="Compile"/>.</summary>
    public static string Reference(string path, FletHost host)
    {
        (BytecodeModule? module, IReadOnlyList<Diagnostic> diagnostics) = Compile(path, host);
        return FletSelfHostModuleDump.Write(module, diagnostics);
    }

    /// <summary>The port's FletHost.load reads every entry of the surface the C# host's tables hold.</summary>
    [Fact]
    public void TheHostSurfaceReadsBack()
    {
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost-host").FullName;
        try
        {
            FletHost host = FletSelfHostHostSurface.CreateHost(TextWriter.Null);
            string surfacePath = Path.Combine(directory, "host-surface.txt");
            string summaryPath = Path.Combine(directory, "summary.txt");
            File.WriteAllText(surfacePath, FletSelfHostHostSurface.Write(host), new UTF8Encoding(false));
            long exitCode = FletSelfHostPaths.RunDriver(
                "hostSurfaceSummary", [FletValue.FromString(surfacePath), FletValue.FromString(summaryPath)], out string output);
            Assert.True(exitCode == 0, $"hostSurfaceSummary returned {exitCode}: {output}");
            Assert.Equal(FletSelfHostHostSurface.Summary(host), File.ReadAllText(summaryPath, Encoding.UTF8));
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    /// <summary>
    /// The dump holds the whole module: read back, it is written again identically, and the module read back prints
    /// what the compiled one prints. Checks the format alone, with the C# compiler on both sides.
    /// </summary>
    [Fact]
    public void TheModuleDumpRoundTrips()
    {
        string root = FletSelfHostPaths.RepositoryRoot();
        List<string> failures = [];
        int count = 0;
        foreach (string path in Directory.EnumerateFiles(Path.Combine(root, "Tests", "Froglet.Corpus", "programs"), "*.flet")
                     .OrderBy(file => file, StringComparer.Ordinal))
        {
            FletHost host = FletSelfHostHostSurface.CreateHost(TextWriter.Null);
            string written = Reference(path, host);
            BytecodeModule? module = FletSelfHostModuleDump.Read(written);
            if (module is null)
                continue;
            count++;
            string diagnostics = written[written.IndexOf("diagnostics ", StringComparison.Ordinal)..];
            string again = FletSelfHostModuleDump.Write(module, []);
            again = again[..again.IndexOf("diagnostics ", StringComparison.Ordinal)] + diagnostics;
            if (again != written)
            {
                failures.Add(FirstDifference(path, written, again));
                continue;
            }
            string? mismatch = CompareRuns(path, module);
            if (mismatch is not null)
                failures.Add(mismatch);
        }
        log.WriteLine($"{count} module(s) round-tripped.");
        Assert.True(count > 0);
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(10)));
    }

    /// <summary>Every program of the differential corpus (Tests/Froglet.Corpus/programs), compiled and run.</summary>
    [Fact]
    public void TheCorpusProgramsCompileAndRunAsInCSharp()
    {
        string root = FletSelfHostPaths.RepositoryRoot();
        List<string> files = Directory.EnumerateFiles(Path.Combine(root, "Tests", "Froglet.Corpus", "programs"), "*.flet")
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToList();
        AssertParity(files, run: true);
    }

    /// <summary>Every .flet file of the repository outside build outputs, compiled (not run).</summary>
    [Fact]
    public void EveryFletFileOfTheRepositoryCompilesAsInCSharp()
    {
        string root = FletSelfHostPaths.RepositoryRoot();
        string separator = Path.DirectorySeparatorChar.ToString();
        List<string> files = Directory.EnumerateFiles(root, "*.flet", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{separator}bin{separator}") && !file.Contains($"{separator}obj{separator}"))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToList();
        AssertParity(files, run: false);
    }

    private void AssertParity(IReadOnlyList<string> files, bool run)
    {
        Assert.NotEmpty(files);
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost-bc").FullName;
        try
        {
            FletHost host = FletSelfHostHostSurface.CreateHost(TextWriter.Null);
            string surfacePath = Path.Combine(directory, "host-surface.txt");
            File.WriteAllText(surfacePath, FletSelfHostHostSurface.Write(host), new UTF8Encoding(false));

            StringBuilder list = new();
            for (int index = 0; index < files.Count; index++)
                list.Append(files[index]).Append('\t').Append(Path.Combine(directory, $"compile-{index}.txt")).Append('\n');
            string listPath = Path.Combine(directory, "compile-list.txt");
            File.WriteAllText(listPath, list.ToString());

            long exitCode = FletSelfHostPaths.RunDriver(
                "runCompileList", [FletValue.FromString(listPath), FletValue.FromString(surfacePath)], out string output);
            Assert.True(exitCode == 0, $"runCompileList returned {exitCode}: {output}");

            List<string> differences = [];
            List<string> skipped = [];
            List<string> runs = [];
            int same = 0;
            for (int index = 0; index < files.Count; index++)
            {
                string expected = Reference(files[index], host);
                string actual = File.ReadAllText(Path.Combine(directory, $"compile-{index}.txt"), Encoding.UTF8);
                string? portSkip = actual.Split('\n').FirstOrDefault(line => line.StartsWith("diag FLETSH", StringComparison.Ordinal));
                if (portSkip is not null)
                {
                    skipped.Add($"{files[index]}: {portSkip}");
                    continue;
                }
                if (expected != actual)
                {
                    differences.Add(FirstDifference(files[index], expected, actual));
                    continue;
                }
                same++;
                if (run && FletSelfHostModuleDump.Read(actual) is { } module)
                {
                    string? mismatch = CompareRuns(files[index], module);
                    if (mismatch is not null)
                        runs.Add(mismatch);
                }
            }

            log.WriteLine($"{files.Count} file(s): {same} identical, {differences.Count} different, {skipped.Count} skipped, " +
                          $"{runs.Count} run(s) differ.");
            foreach (string skip in skipped)
                log.WriteLine("skipped " + skip);
            Assert.True(differences.Count == 0 && runs.Count == 0,
                $"{differences.Count} of {files.Count} dumps differ, {runs.Count} run(s) differ:\n" +
                string.Join("\n", differences.Take(10).Concat(runs.Take(10))));
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    /// <summary>Runs the port's module and the C# compiler's module of the same file; null when they print the same.</summary>
    private static string? CompareRuns(string path, BytecodeModule portModule)
    {
        (string Output, string? Error) Run(BytecodeModule module, StringWriter output, FletHost host)
        {
            using FletVirtualMachine machine = new(module, host);
            FletExecutionResult execution = machine.Execute();
            return (output.ToString().ReplaceLineEndings("\n"), execution.Error?.Code);
        }

        StringWriter referenceOutput = new();
        FletHost referenceHost = FletSelfHostHostSurface.CreateHost(referenceOutput);
        (BytecodeModule? reference, _) = Compile(path, referenceHost);
        (string Output, string? Error) expected = Run(reference!, referenceOutput, referenceHost);

        StringWriter portOutput = new();
        (string Output, string? Error) actual = Run(portModule, portOutput, FletSelfHostHostSurface.CreateHost(portOutput));
        if (expected == actual)
            return null;
        return $"run {path}: C# printed {expected.Output.Length} chars (error {expected.Error ?? "none"}), the port's module " +
               $"{actual.Output.Length} chars (error {actual.Error ?? "none"})" +
               FirstDifference("", expected.Output, actual.Output);
    }

    private static string FirstDifference(string path, string expected, string actual)
    {
        string[] expectedLines = expected.Split('\n');
        string[] actualLines = actual.Split('\n');
        int line = 0;
        while (line < expectedLines.Length && line < actualLines.Length && expectedLines[line] == actualLines[line])
            line++;
        string expectedLine = line < expectedLines.Length ? expectedLines[line] : "<end>";
        string actualLine = line < actualLines.Length ? actualLines[line] : "<end>";
        // A source line holds a whole file: show where in it the two part, not its start.
        int column = 0;
        while (column < expectedLine.Length && column < actualLine.Length && expectedLine[column] == actualLine[column])
            column++;
        return $"{path} line {line + 1}, column {column + 1}:\n  C#:      " + Window(expectedLine, column) +
               "\n  Froglet: " + Window(actualLine, column);
    }

    private static string Window(string line, int column)
    {
        int start = Math.Max(0, column - 80);
        int end = Math.Min(line.Length, column + 120);
        return (start > 0 ? "..." : "") + line[start..end] + (end < line.Length ? "..." : "");
    }
}
