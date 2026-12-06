using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;

namespace Froglet.LanguageServer.Mcp.Engine;

/// <summary>One test and how it went.</summary>
internal sealed record TestCaseOutcome(string File, string? Name, RunOutcome Run);

/// <summary>One test file: its diagnostics, and its tests when it compiled.</summary>
internal sealed record TestFileOutcome(
    string File,
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyList<TestCaseOutcome> Cases,
    IReadOnlyList<string> Skipped)
{
    public bool Compiled => Diagnostics.All(diagnostic => diagnostic.Severity != FletDiagnosticSeverity.Error);
}

/// <summary>
/// A project's tests, with the conventions of <c>frog test</c>: files named <c>*_test.flet</c>; in each, every
/// top-level function named <c>test</c>, <c>testSomething</c> or <c>test_something</c> that takes no
/// parameter is a test, run on a fresh VM after the file's top-level code; a test fails when it raises an
/// error. A test file that declares no test function is one test: its top-level code.
/// </summary>
/// <remarks>
/// Which files and functions are tests is <see cref="FletTestConventions"/>, the rules <c>frog test</c>'s runner
/// (<c>FrogTestRunner</c>) reads too; this class runs them with the server's own host, filter and limits.
/// </remarks>
internal static class ProjectTests
{
    /// <summary>Each test's instruction budget: real work fits, a runaway loop fails in seconds.</summary>
    public const long DefaultInstructionBudget = 1_000_000_000;

    /// <summary>The most a client may ask for one test: about a minute of VM time, never hours.</summary>
    public const long MaxInstructionBudget = 10_000_000_000;

    /// <summary>
    /// Compiles one test file and runs the tests whose name contains <paramref name="filter"/>, with native libraries only
    /// when <paramref name="allowNative"/> (the server's <c>--allow-native</c>): a test of a cloned repository must not
    /// load the libraries it names.
    /// </summary>
    public static TestFileOutcome RunFile(
        string path,
        string? filter,
        long instructionBudget,
        int outputLimit,
        bool allowNative,
        CancellationToken cancellationToken)
    {
        CapturedOutput output = new(outputLimit);
        FletProjectManifest? manifest = FletProjectManifest.Discover(path).Manifest;
        FletHost host = ProgramRunner.CreateHost(output, manifest, allowNative);
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(path, Encoding.UTF8), path).Compile(host);
        output.Take();
        if (!compilation.IsSuccess)
            return new TestFileOutcome(path, compilation.Diagnostics, [], []);

        BytecodeModule module = compilation.Module!;
        IReadOnlyList<FletFunction> functions = FletTestConventions.TestFunctions(module, out IReadOnlyList<string> skipped);
        List<TestCaseOutcome> cases = [];
        IEnumerable<string?> names = functions.Count == 0 ? [null] : functions.Select(function => (string?)function.Name);
        foreach (string? name in names)
        {
            if (filter is not null && !(name ?? Path.GetFileName(path)).Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;
            cancellationToken.ThrowIfCancellationRequested();
            RunOutcome run = ProgramRunner.Run(module, host, output, instructionBudget, name);
            cases.Add(new TestCaseOutcome(path, name, run));
        }
        return new TestFileOutcome(path, compilation.Diagnostics, cases, skipped);
    }
}
