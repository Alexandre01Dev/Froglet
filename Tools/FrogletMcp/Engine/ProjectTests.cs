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
/// The same rules as the runner of the one-CLI branch (<c>FrogTestRunner</c>, lf/frog-one-cli, not merged
/// when this was written); once it is, this class should give way to it.
/// </remarks>
internal static class ProjectTests
{
    public const string FileSuffix = "_test.flet";

    /// <summary>Each test's instruction budget: real work fits, a runaway loop fails in seconds.</summary>
    public const long DefaultInstructionBudget = 1_000_000_000;

    /// <summary>The most a client may ask for one test: about a minute of VM time, never hours.</summary>
    public const long MaxInstructionBudget = 10_000_000_000;

    public static bool IsTestFile(string path)
    {
        string name = Path.GetFileName(path);
        return name.EndsWith(FileSuffix, StringComparison.OrdinalIgnoreCase) && name.Length > FileSuffix.Length;
    }

    /// <summary><c>test</c>, <c>testGreeting</c>, <c>test_greeting</c>, <c>test2</c> are test names; <c>testament</c> is not.</summary>
    public static bool IsTestFunctionName(string name)
    {
        if (!name.StartsWith("test", StringComparison.Ordinal))
            return false;
        if (name.Length == 4)
            return true;
        char next = name[4];
        return char.IsAsciiLetterUpper(next) || char.IsAsciiDigit(next) || next == '_';
    }

    /// <summary>The test functions the file itself declares (imported functions are linked in too, and are not tests).</summary>
    public static IReadOnlyList<FletFunction> TestFunctions(BytecodeModule module, out IReadOnlyList<string> skipped)
    {
        List<FletFunction> tests = [];
        List<string> refused = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (FletFunction function in module.Functions.OrderBy(function => function.EntryPoint))
        {
            if (!IsTestFunctionName(function.Name) || !seen.Add(function.Name))
                continue;
            if (function.EntryPoint < 0 || function.EntryPoint >= module.Instructions.Count ||
                module.Instructions[function.EntryPoint].SourceIndex != 0)
            {
                continue;
            }
            if (function.ParameterCount != 0)
            {
                refused.Add(function.Name);
                continue;
            }
            tests.Add(function);
        }
        skipped = refused;
        return tests;
    }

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
        IReadOnlyList<FletFunction> functions = TestFunctions(module, out IReadOnlyList<string> skipped);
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
