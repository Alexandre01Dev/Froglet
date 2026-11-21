using System.Diagnostics;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Packages;

/// <summary>One test: a <c>test…</c> function, or a whole test file that declares none.</summary>
/// <param name="File">The test file's full path.</param>
/// <param name="Name">The function's name; null when the file's top-level code is the test.</param>
/// <param name="Error">Why it failed (a runtime error, often a <c>throw</c>); null when it passed.</param>
/// <param name="Output">What the test printed, captured so a passing test stays quiet.</param>
/// <param name="Elapsed">Its run time, module initialization included.</param>
public sealed record FrogTestCase(string File, string? Name, FletRuntimeError? Error, string Output, TimeSpan Elapsed)
{
    public bool Passed => Error is null;
}

/// <summary>Everything one test file produced.</summary>
/// <param name="File">The test file's full path.</param>
/// <param name="Diagnostics">Every compiler diagnostic, warnings included.</param>
/// <param name="Cases">The tests that ran; empty when the file does not compile.</param>
/// <param name="Skipped">Functions named like tests that cannot be one (they take parameters).</param>
public sealed record FrogTestFileResult(
    string File,
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyList<FrogTestCase> Cases,
    IReadOnlyList<string> Skipped)
{
    public bool Compiled => Diagnostics.All(diagnostic => diagnostic.Severity != FletDiagnosticSeverity.Error);

    public bool Passed => Compiled && Cases.All(test => test.Passed);
}

/// <summary>What <see cref="FrogTestRunner.RunFile"/> needs from its caller.</summary>
public sealed class FrogTestOptions
{
    /// <summary>
    /// The instruction budget of each test. Large enough for real work, small enough that a runaway loop
    /// fails in seconds instead of hanging the run.
    /// </summary>
    public const long DefaultInstructionBudget = 1_000_000_000;

    public long InstructionBudget { get; init; } = DefaultInstructionBudget;

    /// <summary>Called with each machine before it runs, so a host module can attach to it (http does).</summary>
    public Action<FletVirtualMachine>? Attach { get; init; }

    /// <summary>Called as soon as each test finishes, for streaming output.</summary>
    public Action<FrogTestCase>? Finished { get; init; }
}

/// <summary>
/// <c>frog test</c>: finds the project's <c>*_test.flet</c> files and runs them on the VM. In a test file,
/// every top-level function whose name starts with <c>test</c> and takes no parameter is a test; each one
/// runs on a fresh machine after the file's top-level code, so tests never see each other's state. A test
/// fails when it raises an error — the standard library has no <c>assert</c> yet, so tests <c>throw</c>.
/// A test file that declares no test function is itself one test: its top-level code.
/// </summary>
public static class FrogTestRunner
{
    public const string FileSuffix = "_test.flet";

    /// <summary>Folders never searched for tests: installed packages, build output, version control.</summary>
    private static readonly HashSet<string> IgnoredFolders = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "node_modules" };

    public static bool IsTestFile(string path) =>
        Path.GetFileName(path).EndsWith(FileSuffix, StringComparison.OrdinalIgnoreCase) &&
        Path.GetFileName(path).Length > FileSuffix.Length;

    /// <summary>
    /// <c>test</c>, <c>testSaluer</c>, <c>test_saluer</c>, <c>test2</c> are test names; <c>testament</c> is not.
    /// </summary>
    public static bool IsTestFunctionName(string name)
    {
        if (!name.StartsWith("test", StringComparison.Ordinal))
            return false;
        if (name.Length == 4)
            return true;
        char next = name[4];
        return char.IsAsciiLetterUpper(next) || char.IsAsciiDigit(next) || next == '_';
    }

    /// <summary>
    /// Every test file under <paramref name="root"/>, sorted by relative path. Hidden folders
    /// (<c>.frog</c>, <c>.git</c>) and build output are skipped.
    /// </summary>
    public static IReadOnlyList<string> Discover(string root)
    {
        List<string> found = [];
        Walk(Path.GetFullPath(root));
        found.Sort(StringComparer.Ordinal);
        return found;

        void Walk(string directory)
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*.flet"))
            {
                if (IsTestFile(file))
                    found.Add(file);
            }
            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                string name = Path.GetFileName(child);
                if (name.StartsWith('.') || IgnoredFolders.Contains(name))
                    continue;
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                    continue;
                Walk(child);
            }
        }
    }

    /// <summary>
    /// The test functions declared by the entry file of <paramref name="module"/> itself, in declaration
    /// order — functions imported from other modules are linked into the same module and are not tests.
    /// </summary>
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
    /// Compiles <paramref name="path"/> with <paramref name="host"/> and runs its tests. The host's output
    /// must be <paramref name="output"/>: what each test prints is captured there and attached to its result.
    /// </summary>
    public static FrogTestFileResult RunFile(string path, FletHost host, FrogCapturedOutput output, FrogTestOptions? options = null)
    {
        options ??= new FrogTestOptions();
        string fullPath = Path.GetFullPath(path);
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(fullPath, Encoding.UTF8), fullPath).Compile(host);
        output.Take();
        if (!compilation.IsSuccess)
            return new FrogTestFileResult(fullPath, compilation.Diagnostics, [], []);

        BytecodeModule module = compilation.Module!;
        IReadOnlyList<FletFunction> functions = TestFunctions(module, out IReadOnlyList<string> skipped);
        FletExecutionOptions execution = new() { InstructionBudget = options.InstructionBudget };
        List<FrogTestCase> cases = [];
        if (functions.Count == 0)
        {
            cases.Add(Run(null));
        }
        else
        {
            foreach (FletFunction function in functions)
                cases.Add(Run(function.Name));
        }
        return new FrogTestFileResult(fullPath, compilation.Diagnostics, cases, skipped);

        FrogTestCase Run(string? name)
        {
            Stopwatch clock = Stopwatch.StartNew();
            FletRuntimeError? error;
            using (FletVirtualMachine machine = new(module, host))
            {
                options.Attach?.Invoke(machine);
                FletExecutionResult result = machine.Execute(execution);
                if (result.IsSuccess && name is not null)
                    result = machine.InvokeFunction(name, ReadOnlySpan<FletValue>.Empty, execution);
                error = result.Error;
            }
            FrogTestCase test = new(fullPath, name, error, output.Take(), clock.Elapsed);
            options.Finished?.Invoke(test);
            return test;
        }
    }
}

/// <summary>A writer that keeps what it is given until <see cref="Take"/> collects it.</summary>
public sealed class FrogCapturedOutput : TextWriter
{
    private readonly StringBuilder _text = new();
    private readonly Lock _gate = new();

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        lock (_gate)
            _text.Append(value);
    }

    public override void Write(string? value)
    {
        lock (_gate)
            _text.Append(value);
    }

    public override void Write(char[] buffer, int index, int count)
    {
        lock (_gate)
            _text.Append(buffer, index, count);
    }

    /// <summary>Returns everything written since the previous call, and forgets it.</summary>
    public string Take()
    {
        lock (_gate)
        {
            string text = _text.ToString();
            _text.Clear();
            return text;
        }
    }
}
