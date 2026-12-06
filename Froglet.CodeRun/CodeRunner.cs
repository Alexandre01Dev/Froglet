using System.Diagnostics;
using System.Text;
using Froglet.Compilation;
using Froglet.Debugging;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Text;

namespace Froglet.CodeRun;

/// <summary>
/// Compiles and runs examples in one workspace: a folder holding a project that includes the standard library and,
/// when the examples use packages, depends on each of them (<see cref="FrogRunnableWorkspace"/>: every archive checked
/// against its integrity first). Each run writes the example's files next to the project, so <c>import util;</c>
/// resolves as in a real project, and nothing above the folder is read: its own manifest stops the search.
/// </summary>
/// <remarks>
/// <para>
/// The host offers the standard library (its output captured and capped), <c>readLine()</c> over the example's
/// standard input, and a virtual clock (<see cref="FletTestClock"/>): <c>now()</c> starts at zero and <c>sleep</c>
/// jumps the clock instead of waiting, so timed code prints the same thing every time. It offers no module that
/// reaches outside the program (files, network, processes, environment, native code): an example that declares one of
/// those capabilities is reported <see cref="CodeRunReasons.NotRunnable"/> without being compiled or run.
/// </para>
/// <para>
/// The browser's runtime keeps the workspace in .NET's in-memory file system; the CLI in a temporary folder of its
/// own. A runner is not thread safe: one run at a time.
/// </para>
/// </remarks>
public sealed class CodeRunner
{
    /// <summary>The host module that gives examples <c>readLine()</c>; every workspace includes it.</summary>
    private const string StandardInputModuleName = "io";

    private readonly CapturedOutput _output = new();
    private readonly StandardInputModule _input = new();
    private readonly List<string> _written = [];

    /// <summary>Makes the workspace under <paramref name="root"/>, which is emptied first and must be this runner's alone.</summary>
    /// <param name="root">The workspace folder.</param>
    /// <param name="packages">The packages the examples may import, with their whole closure; none by default.</param>
    /// <exception cref="FrogPackageException">A package is refused (integrity, closure, capabilities, native code).</exception>
    public CodeRunner(string root, IReadOnlyList<FrogRunnablePackage>? packages = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        if (packages is { Count: > 0 })
        {
            EntryPath = FrogRunnableWorkspace.Prepare(root, packages, [StandardInputModuleName]);
            Root = Path.GetDirectoryName(EntryPath)!;
            Packages = [.. packages.Select(package => package.Name + "@" + package.Version)];
        }
        else
        {
            Root = Path.GetFullPath(root);
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
            Directory.CreateDirectory(Root);
            // A project of its own, so the manifest search stops here, and so the build is project-governed: it reaches
            // the standard library and nothing it does not include.
            File.WriteAllText(Path.Combine(Root, FletProjectManifest.DefaultFileName),
                "project example {\n    version = \"0.0.0\"\n    include std\n    include " + StandardInputModuleName + "\n}\n");
            EntryPath = Path.Combine(Root, CodeRunLimits.EntryFileName);
            File.WriteAllText(EntryPath, "");
            Packages = [];
        }
    }

    /// <summary>The workspace folder.</summary>
    public string Root { get; }

    /// <summary>Where <c>main.flet</c> is written: the path the compiler, and a language server, see.</summary>
    public string EntryPath { get; }

    /// <summary>The packages of the workspace, as <c>name@version</c>.</summary>
    public IReadOnlyList<string> Packages { get; }

    /// <summary>
    /// Adds what a code run offers beyond the standard library: <c>readLine()</c>. A language server's host goes through
    /// here too, so an editor never flags a function the runner accepts.
    /// </summary>
    public static FletHostBuilder ConfigureHost(FletHostBuilder builder, StandardInputModule input) =>
        builder.AddModule(input, exposeGlobally: true);

    /// <summary>The host of one run: a fresh virtual clock, the captured output, the example's input.</summary>
    private FletHost CreateHost() =>
        ConfigureHost(new FletHostBuilder()
                .UseClock(new FletTestClock())
                .AddStandardLoweringHandlers()
                .AddModule(new StandardFletModule(_output), exposeGlobally: true), _input)
            .Build();

    /// <summary>Compiles the example without running it; the result carries the diagnostics.</summary>
    /// <param name="request">The example.</param>
    /// <param name="host">
    /// Another host to compile against, for a check that an example it will not run still compiles (the CLI's own,
    /// with the modules a declared capability reaches); null: this runner's, and a declared capability is refused.
    /// </param>
    public CodeRunResult Compile(CodeRunRequest request, FletHost? host = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Refuse(request, allowCapabilities: host is not null) is { } refused)
            return refused;
        long start = Stopwatch.GetTimestamp();
        try
        {
            Dictionary<string, SourceText> texts = WriteFiles(request.Files);
            _output.Reset(0);
            FletCompilationResult compilation = FletCompilation.Create(texts[CodeRunLimits.EntryFileName]).Compile(host ?? CreateHost());
            return new CodeRunResult
            {
                ExitCode = compilation.IsSuccess ? CodeRunExitCodes.Success : CodeRunExitCodes.CompileError,
                Stderr = compilation.IsSuccess ? "" : StandardError(Map(texts, compilation.Diagnostics, "compile")),
                Diagnostics = Map(texts, compilation.Diagnostics, "compile"),
                CompileMs = Elapsed(start),
            };
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return HostFailure(exception, "");
        }
    }

    /// <summary>Compiles, then runs on the VM under the request's instruction budget and output cap.</summary>
    public CodeRunResult Run(CodeRunRequest request) => Run(request, execute: null);

    /// <summary>
    /// Compiles, then runs with <paramref name="execute"/> instead of the VM: another tier (frog examples check runs the
    /// IL tier through here), with the same host, input, output cap and result. Values are traced on the VM only.
    /// </summary>
    public CodeRunResult Run(CodeRunRequest request, CodeRunExecutor? execute)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Refuse(request, allowCapabilities: false) is { } refused)
            return refused;

        long budget = request.InstructionBudget > 0 ? request.InstructionBudget : CodeRunLimits.DefaultInstructionBudget;
        int outputLimit = request.OutputLimit > 0 ? request.OutputLimit : CodeRunLimits.DefaultOutputLimit;
        _output.Reset(outputLimit);
        _input.Reset(request.Stdin);
        long start = Stopwatch.GetTimestamp();
        try
        {
            Dictionary<string, SourceText> texts = WriteFiles(request.Files);
            FletHost host = CreateHost();
            FletCompilationResult compilation = FletCompilation.Create(texts[CodeRunLimits.EntryFileName]).Compile(host);
            double compileMs = Elapsed(start);
            IReadOnlyList<CodeRunDiagnostic> compileDiagnostics = Map(texts, compilation.Diagnostics, "compile");
            if (!compilation.IsSuccess)
            {
                return new CodeRunResult
                {
                    ExitCode = CodeRunExitCodes.CompileError,
                    Stderr = StandardError(compileDiagnostics),
                    Diagnostics = compileDiagnostics,
                    CompileMs = compileMs,
                };
            }

            long runStart = Stopwatch.GetTimestamp();
            FletValueTrace? trace = null;
            FletExecutionResult execution;
            if (execute is null)
            {
                using FletVirtualMachine machine = new(compilation.Module!, host);
                trace = request.TraceValues ? FletValueTrace.Start(machine, EntrySourceIndex(compilation.Module!)) : null;
                execution = machine.Execute(new FletExecutionOptions { InstructionBudget = budget });
            }
            else
            {
                try
                {
                    execution = execute(compilation.Module!, host, budget, EntryPath);
                }
                catch (CodeRunTierRefusedException tierRefused)
                {
                    CodeRunDiagnostic diagnostic = HostDiagnostic("FLETPG09", tierRefused.Message);
                    return new CodeRunResult
                    {
                        ExitCode = CodeRunExitCodes.NotRunnable,
                        Reason = CodeRunReasons.NotRunnable,
                        Stderr = StandardError([diagnostic]),
                        Diagnostics = [.. compileDiagnostics, diagnostic],
                        CompileMs = compileMs,
                    };
                }
            }
            double runMs = Elapsed(runStart);

            List<CodeRunDiagnostic> diagnostics = [.. compileDiagnostics];
            CodeRunDiagnostic? runtime = null;
            if (execution.Error is { } error)
            {
                runtime = Diagnostic(texts, error.Code, error.Message, "error", "runtime", error.FilePath, error.Span, error.Position, null, []);
                diagnostics.Add(runtime);
            }
            if (_output.Truncated)
            {
                diagnostics.Add(new CodeRunDiagnostic("FLETPG04", $"Output was truncated after {outputLimit} characters.",
                    "warning", "host", CodeRunLimits.EntryFileName, 1, 1, 1, 1, 0, 0));
            }
            return new CodeRunResult
            {
                ExitCode = execution.IsSuccess ? CodeRunExitCodes.Success : CodeRunExitCodes.RuntimeError,
                Stdout = _output.Text,
                Stderr = runtime is null ? "" : StandardError([runtime]),
                StdoutTruncated = _output.Truncated,
                Diagnostics = diagnostics,
                Values = trace?.Entries(),
                ValuesTruncated = trace?.Truncated ?? false,
                Instructions = execution.ExecutedInstructionCount,
                CompileMs = compileMs,
                RunMs = runMs,
            };
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return HostFailure(exception, _output.Text);
        }
        finally
        {
            // A long output must not stay alive between runs.
            _output.Reset(0);
            _input.Reset(null);
        }
    }

    /// <summary>Why the request is not run, or null when it is well formed and its capabilities are given.</summary>
    private static CodeRunResult? Refuse(CodeRunRequest request, bool allowCapabilities)
    {
        if (CodeRunValidation.Problem(request) is { } problem)
        {
            return new CodeRunResult
            {
                ExitCode = CodeRunExitCodes.InvalidExample,
                Reason = CodeRunReasons.Invalid,
                Stderr = problem + "\n",
                Diagnostics = [HostDiagnostic("FLETPG07", problem)],
            };
        }
        if (!allowCapabilities && CodeRunCapabilities.WhyNotRunnable(request.Capabilities) is { } reason)
        {
            return new CodeRunResult
            {
                ExitCode = CodeRunExitCodes.NotRunnable,
                Reason = CodeRunReasons.NotRunnable,
                Stderr = reason + "\n",
                Diagnostics = [HostDiagnostic("FLETPG08", reason)],
            };
        }
        return null;
    }

    /// <summary>Writes the example's files next to the project, after removing the previous example's.</summary>
    private Dictionary<string, SourceText> WriteFiles(IReadOnlyList<CodeRunFile> files)
    {
        foreach (string path in _written)
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        _written.Clear();
        Dictionary<string, SourceText> texts = new(StringComparer.Ordinal);
        foreach (CodeRunFile file in files)
        {
            string path = file.Name == CodeRunLimits.EntryFileName ? EntryPath : Path.Combine(Root, file.Name);
            File.WriteAllText(path, file.Text);
            if (path != EntryPath)
                _written.Add(path);
            texts[file.Name] = SourceText.From(file.Text, path);
        }
        return texts;
    }

    private static int EntrySourceIndex(Froglet.Bytecode.BytecodeModule module)
    {
        for (int index = 0; index < module.Sources.Count; index++)
        {
            if (Path.GetFileName(module.Sources[index].FilePath) == CodeRunLimits.EntryFileName)
                return index;
        }
        return 0;
    }

    private IReadOnlyList<CodeRunDiagnostic> Map(Dictionary<string, SourceText> texts, IReadOnlyList<Diagnostic> diagnostics, string phase) =>
        [.. diagnostics.Select(diagnostic => Diagnostic(texts, diagnostic.Code, diagnostic.Message, Severity(diagnostic.Severity),
            phase, diagnostic.FilePath, diagnostic.Span, diagnostic.Position, diagnostic.Help, diagnostic.Notes))];

    /// <summary>A diagnostic named by the example's own file name; its end is known in the example's files only.</summary>
    private CodeRunDiagnostic Diagnostic(Dictionary<string, SourceText> texts, string code, string message, string severity, string phase,
        string filePath, TextSpan span, TextPosition position, string? help, IReadOnlyList<string> notes)
    {
        string file = DisplayName(filePath);
        bool known = texts.TryGetValue(file, out SourceText? text) && span.Start >= 0 && span.End <= text.Length;
        TextPosition end = known ? text!.GetPosition(span.End) : position;
        return new CodeRunDiagnostic(code, message, severity, phase, file, position.Line, position.Column, end.Line, end.Column,
            known ? span.Start : 0, known ? span.Length : 0, string.IsNullOrWhiteSpace(help) ? null : help,
            notes.Count > 0 ? notes : null);
    }

    /// <summary>A path inside the workspace as the reader sees it (<c>util.flet</c>, <c>.frog/packages/json/json.flet</c>).</summary>
    private string DisplayName(string filePath)
    {
        if (string.IsNullOrEmpty(filePath) || filePath.StartsWith('<'))
            return CodeRunLimits.EntryFileName;
        string full;
        try
        {
            full = Path.GetFullPath(filePath, Root);
        }
        catch (ArgumentException)
        {
            return filePath;
        }
        string relative = Path.GetRelativePath(Root, full);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? filePath
            : relative.Replace('\\', '/');
    }

    private static string Severity(FletDiagnosticSeverity severity) => severity switch
    {
        FletDiagnosticSeverity.Warning => "warning",
        FletDiagnosticSeverity.Information => "information",
        FletDiagnosticSeverity.Hint => "hint",
        _ => "error",
    };

    /// <summary>What <c>frog run</c> writes to stderr, one line per error, with the example's file names.</summary>
    internal static string StandardError(IEnumerable<CodeRunDiagnostic> diagnostics)
    {
        StringBuilder builder = new();
        foreach (CodeRunDiagnostic diagnostic in diagnostics.Where(diagnostic => diagnostic.IsError))
            builder.Append(diagnostic.File).Append(':').Append(diagnostic.Line).Append(':').Append(diagnostic.Column)
                .Append(' ').Append(diagnostic.Code).Append(": ").Append(diagnostic.Message).Append('\n');
        return builder.ToString();
    }

    private static CodeRunDiagnostic HostDiagnostic(string code, string message) =>
        new(code, message, "error", "host", CodeRunLimits.EntryFileName, 1, 1, 1, 1, 0, 0);

    private static CodeRunResult HostFailure(Exception exception, string stdout)
    {
        CodeRunDiagnostic diagnostic = HostDiagnostic("FLETPG02", $"The runner failed: {exception.GetType().Name}: {exception.Message}");
        return new CodeRunResult
        {
            ExitCode = CodeRunExitCodes.HostFailure,
            Stdout = stdout,
            Stderr = StandardError([diagnostic]),
            Diagnostics = [diagnostic],
        };
    }

    private static double Elapsed(long start) => Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 3);
}

/// <summary>
/// Runs a compiled example on a tier other than the VM, under <paramref name="instructionBudget"/>, against
/// <paramref name="host"/> (which holds the captured output and the input). A runtime failure is a failed result; a
/// tier that cannot take the program throws <see cref="CodeRunTierRefusedException"/>.
/// </summary>
/// <param name="module">The compiled example.</param>
/// <param name="host">The run's host.</param>
/// <param name="instructionBudget">The most instructions the run may execute.</param>
/// <param name="entryPath">The entry file's path, for the place an error is reported at.</param>
public delegate FletExecutionResult CodeRunExecutor(Froglet.Bytecode.BytecodeModule module, FletHost host, long instructionBudget, string entryPath);

/// <summary>The tier cannot run this program (the IL tier refuses some dynamic code); the VM still can.</summary>
public sealed class CodeRunTierRefusedException(string message) : Exception(message);
