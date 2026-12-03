using System.Buffers;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Froglet.Compilation;
using Froglet.Debugging;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Text;

namespace Froglet.Playground.Wasm;

/// <summary>
/// Compiles and runs one Froglet source, exactly as <c>FrogletCli</c> does, and answers in JSON.
/// </summary>
/// <remarks>
/// <para>
/// The answer is a JSON string rather than a JS object because the JS interop marshals strings
/// and numbers, not object graphs, and one string crossing the boundary costs less than a
/// dozen calls.
/// </para>
/// <para>
/// Exit codes are FrogletCli's: 0 success, 1 compile error, 2 runtime error (the instruction
/// budget included: it is FLET5001), and 70 when the playground itself failed. The JS side adds
/// 124 when it had to stop a run on the clock. <c>stderr</c> is what FrogletCli would print.
/// </para>
/// </remarks>
internal static class PlaygroundRunner
{
    /// <summary>File name diagnostics report: what a learner would call the file they edit.</summary>
    public const string EntryFileName = "main.flet";

    public const int CompilationErrorExitCode = 1;
    public const int RuntimeErrorExitCode = 2;
    public const int InternalErrorExitCode = 70;

    /// <summary>
    /// Default instruction budget of a run. The VM runs 1.5 to 3 million instructions a second
    /// on interpreted wasm (measured, see README.md), so this stops a runaway loop after about
    /// 3 to 6 seconds, with an error that points at the loop — before the page's wall-clock
    /// limit has to kill the worker, which says nothing about where the program was.
    /// </summary>
    public const long DefaultInstructionBudget = 10_000_000;

    /// <summary>Default output cap, in UTF-16 code units (1 MiB of ASCII).</summary>
    public const int DefaultOutputLimit = 1 << 20;

    /// <summary>
    /// Where a runnable example's project lives in .NET's in-memory file system (<see cref="LoadPackages"/>), and
    /// the entry file the example is written to before it compiles. Null: a plain one-file playground.
    /// </summary>
    internal const string WorkspaceRoot = "/frogpkg/example";

    internal static string? WorkspaceEntry { get; private set; }

    /// <summary>The path an example compiles from: the workspace's entry when packages are loaded.</summary>
    private static string EntryPath(string source)
    {
        if (WorkspaceEntry is null)
            return EntryFileName;
        File.WriteAllText(WorkspaceEntry, source);
        return WorkspaceEntry;
    }

    private static bool IsEntry(string? filePath) =>
        string.Equals(filePath, EntryFileName, StringComparison.Ordinal) ||
        (WorkspaceEntry is not null && string.Equals(filePath, WorkspaceEntry, StringComparison.Ordinal));

    /// <summary>
    /// Loads a runnable example's packages (FrogRunnableWorkspace): each archive checked against the integrity the
    /// registry published, unpacked into the in-memory file system, so <c>import json</c> resolves as for an
    /// installed package. JSON in: <c>[{ name, version, integrity, archive (base64) }]</c>; JSON out: <c>{ ok,
    /// packages }</c> or <c>{ ok: false, error }</c>. A refusal leaves the playground without packages.
    /// </summary>
    public static string LoadPackages(string json)
    {
        WorkspaceEntry = null;
        try
        {
            List<FrogRunnablePackage> packages = [];
            using (JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 }))
            {
                foreach (JsonElement item in document.RootElement.EnumerateArray())
                {
                    packages.Add(new FrogRunnablePackage(
                        item.GetProperty("name").GetString() ?? "",
                        item.GetProperty("version").GetString() ?? "",
                        item.GetProperty("integrity").GetString() ?? "",
                        Convert.FromBase64String(item.GetProperty("archive").GetString() ?? "")));
                }
            }
            WorkspaceEntry = FrogRunnableWorkspace.Prepare(WorkspaceRoot, packages);
            // The language server learns what the packages declare (their own functions, with signature and doc).
            Lsp.WebLanguageServer.Instance.Packages = Lsp.PackageSymbols.Build(packages.Select(package =>
                (package.Name, package.Version, Froglet.ProjectSystem.FletPackageLayout.PackageDirectory(WorkspaceRoot, package.Name))));
            return Write(writer =>
            {
                writer.WriteBoolean("ok", true);
                writer.WriteString("entry", WorkspaceEntry);
                writer.WriteStartArray("packages");
                foreach (FrogRunnablePackage package in packages)
                    writer.WriteStringValue(package.Name + "@" + package.Version);
                writer.WriteEndArray();
            });
        }
        catch (Exception exception) when (exception is FrogPackageException or JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            return Write(writer =>
            {
                writer.WriteBoolean("ok", false);
                writer.WriteString("error", exception.Message);
            });
        }
    }

    private static readonly CapturedOutput Output = new();
    private static readonly StandardInputModule Input = new();
    private static FletHost? _host;

    /// <summary>
    /// The host every compile and run shares: the standard library (printing into
    /// <see cref="Output"/>) and <c>readLine()</c>, both global.
    /// </summary>
    internal static FletHost Host => _host ??= ConfigureHost(new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(Output), exposeGlobally: true))
        .Build();

    /// <summary>
    /// Adds what the playground offers beyond the standard library. The language server's host
    /// goes through here too, so the editor never flags a function the runner accepts.
    /// </summary>
    internal static FletHostBuilder ConfigureHost(FletHostBuilder builder) =>
        builder.AddModule(Input, exposeGlobally: true);

    /// <summary>Compiles without running; the answer carries the diagnostics.</summary>
    public static string Compile(string source)
    {
        long start = Stopwatch.GetTimestamp();
        try
        {
            FletCompilationResult compilation = FletCompilation.Create(source, EntryPath(source)).Compile(Host);
            double compileMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            return Write(writer =>
            {
                writer.WriteBoolean("ok", compilation.IsSuccess);
                writer.WriteNumber("exitCode", compilation.IsSuccess ? 0 : CompilationErrorExitCode);
                WriteDiagnostics(writer, source, compilation.Diagnostics, runtimeError: null, extra: null);
                writer.WriteStartObject("timings");
                writer.WriteNumber("compileMs", Math.Round(compileMs, 3));
                writer.WriteEndObject();
            });
        }
        catch (Exception exception)
        {
            return InternalError(source, exception);
        }
    }

    /// <summary>
    /// Compiles then runs, under an instruction budget and an output cap. With <paramref name="traceValues"/>, the
    /// answer also carries <c>values</c>: what each line of the entry file assigned or computed
    /// (<see cref="FletValueTrace"/>), for a page to show at the end of its lines. The program runs a little slower
    /// then (the instructions the trace watches leave the fast path), never differently.
    /// </summary>
    public static string Run(string source, string? stdin, long instructionBudget, int outputLimit, bool traceValues = false)
    {
        if (instructionBudget <= 0)
            instructionBudget = DefaultInstructionBudget;
        if (outputLimit <= 0)
            outputLimit = DefaultOutputLimit;

        Output.Reset(outputLimit);
        Input.Reset(stdin);
        long start = Stopwatch.GetTimestamp();
        try
        {
            FletCompilationResult compilation = FletCompilation.Create(source, EntryPath(source)).Compile(Host);
            double compileMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (!compilation.IsSuccess)
            {
                return Write(writer =>
                {
                    writer.WriteBoolean("ok", false);
                    writer.WriteNumber("exitCode", CompilationErrorExitCode);
                    writer.WriteString("stdout", string.Empty);
                    writer.WriteString("stderr", StandardError(compilation.Diagnostics));
                    writer.WriteBoolean("stdoutTruncated", false);
                    writer.WriteNumber("instructions", 0);
                    WriteDiagnostics(writer, source, compilation.Diagnostics, runtimeError: null, extra: null);
                    WriteTimings(writer, compileMs, 0);
                });
            }

            long runStart = Stopwatch.GetTimestamp();
            using FletVirtualMachine machine = new(compilation.Module!, Host);
            FletValueTrace? trace = traceValues ? FletValueTrace.Start(machine, EntrySourceIndex(compilation.Module!)) : null;
            FletExecutionResult execution = machine.Execute(new FletExecutionOptions
            {
                InstructionBudget = instructionBudget,
            });
            double runMs = Stopwatch.GetElapsedTime(runStart).TotalMilliseconds;

            string stdout = Output.Text;
            bool truncated = Output.Truncated;
            Diagnostic? truncation = truncated
                ? new Diagnostic(
                    "FLETPG04",
                    $"Output was truncated after {outputLimit} characters.",
                    EntryFileName,
                    new TextSpan(0, 0),
                    new TextPosition(1, 1)) { Severity = FletDiagnosticSeverity.Warning }
                : null;

            return Write(writer =>
            {
                writer.WriteBoolean("ok", execution.IsSuccess);
                writer.WriteNumber("exitCode", execution.IsSuccess ? 0 : RuntimeErrorExitCode);
                writer.WriteString("stdout", stdout);
                writer.WriteString("stderr", execution.Error is null ? string.Empty : execution.Error + "\n");
                writer.WriteBoolean("stdoutTruncated", truncated);
                writer.WriteNumber("instructions", execution.ExecutedInstructionCount);
                WriteDiagnostics(writer, source, compilation.Diagnostics, execution.Error, truncation);
                WriteTimings(writer, compileMs, runMs);
                if (trace is not null)
                    WriteValues(writer, trace);
            });
        }
        catch (Exception exception)
        {
            return InternalError(source, exception, Output.Text);
        }
        finally
        {
            // A long output must not stay alive between runs.
            Output.Reset(0);
            Input.Reset(null);
        }
    }

    /// <summary>The source the learner edits: the entry file, wherever the workspace put it.</summary>
    private static int EntrySourceIndex(Froglet.Bytecode.BytecodeModule module)
    {
        for (int index = 0; index < module.Sources.Count; index++)
        {
            if (IsEntry(module.Sources[index].FilePath))
                return index;
        }
        return 0;
    }

    /// <summary><c>values: [{ line, name, count, last, values, more }]</c> and <c>valuesTruncated</c>.</summary>
    private static void WriteValues(Utf8JsonWriter writer, FletValueTrace trace)
    {
        writer.WriteStartArray("values");
        foreach (FletTracedValue value in trace.Entries())
        {
            writer.WriteStartObject();
            writer.WriteNumber("line", value.Line);
            if (value.Name is null)
                writer.WriteNull("name");
            else
                writer.WriteString("name", value.Name);
            writer.WriteNumber("count", value.Count);
            writer.WriteString("last", value.Last);
            writer.WriteStartArray("values");
            foreach (string item in value.Values)
                writer.WriteStringValue(item);
            writer.WriteEndArray();
            writer.WriteBoolean("more", value.MoreValues);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteBoolean("valuesTruncated", trace.Truncated);
    }

    /// <summary>
    /// What FrogletCli writes to stderr for a failed compilation: one diagnostic per line. Pages
    /// that check "stderr contains" get the same text the command line would give.
    /// </summary>
    private static string StandardError(IReadOnlyList<Diagnostic> diagnostics)
    {
        StringBuilder builder = new();
        foreach (Diagnostic diagnostic in diagnostics)
            builder.Append(diagnostic).Append('\n');
        return builder.ToString();
    }

    private static void WriteTimings(Utf8JsonWriter writer, double compileMs, double runMs)
    {
        writer.WriteStartObject("timings");
        writer.WriteNumber("compileMs", Math.Round(compileMs, 3));
        writer.WriteNumber("runMs", Math.Round(runMs, 3));
        writer.WriteEndObject();
    }

    private static string InternalError(string source, Exception exception, string stdout = "")
    {
        Console.Error.WriteLine($"[froglet-playground] internal error: {exception}");
        Diagnostic diagnostic = new(
            "FLETPG02",
            $"The playground failed: {exception.GetType().Name}: {exception.Message}",
            EntryFileName,
            new TextSpan(0, 0),
            new TextPosition(1, 1));
        return Write(writer =>
        {
            writer.WriteBoolean("ok", false);
            writer.WriteNumber("exitCode", InternalErrorExitCode);
            writer.WriteString("stdout", stdout);
            writer.WriteString("stderr", diagnostic + "\n");
            writer.WriteBoolean("stdoutTruncated", false);
            writer.WriteNumber("instructions", 0);
            WriteDiagnostics(writer, source, [diagnostic], runtimeError: null, extra: null, phase: "host");
        });
    }

    private static void WriteDiagnostics(
        Utf8JsonWriter writer,
        string source,
        IReadOnlyList<Diagnostic> diagnostics,
        FletRuntimeError? runtimeError,
        Diagnostic? extra,
        string phase = "compile")
    {
        SourceText text = SourceText.From(source, EntryFileName);
        writer.WriteStartArray("diagnostics");
        foreach (Diagnostic diagnostic in diagnostics)
        {
            WriteDiagnostic(writer, text, diagnostic.Code, diagnostic.Message, Severity(diagnostic.Severity),
                phase, diagnostic.FilePath, diagnostic.Span, diagnostic.Position, diagnostic.Help, diagnostic.Notes);
        }

        if (runtimeError is not null)
        {
            WriteDiagnostic(writer, text, runtimeError.Code, runtimeError.Message, "error", "runtime",
                runtimeError.FilePath, runtimeError.Span, runtimeError.Position, help: null, notes: []);
        }

        if (extra is not null)
        {
            WriteDiagnostic(writer, text, extra.Code, extra.Message, Severity(extra.Severity), "host",
                extra.FilePath, extra.Span, extra.Position, extra.Help, extra.Notes);
        }

        writer.WriteEndArray();
    }

    private static void WriteDiagnostic(
        Utf8JsonWriter writer,
        SourceText text,
        string code,
        string message,
        string severity,
        string phase,
        string filePath,
        TextSpan span,
        TextPosition position,
        string? help,
        IReadOnlyList<string> notes)
    {
        writer.WriteStartObject();
        writer.WriteString("code", code);
        writer.WriteString("message", message);
        writer.WriteString("severity", severity);
        writer.WriteString("phase", phase);
        writer.WriteString("file", IsEntry(filePath) ? EntryFileName : filePath);
        writer.WriteNumber("line", position.Line);
        writer.WriteNumber("column", position.Column);

        // The end is only meaningful in the entry file, whose text is at hand; a diagnostic
        // that names another file keeps its start and gets an empty range.
        bool inEntry = IsEntry(filePath) &&
                       span.Start >= 0 && span.End <= text.Length;
        TextPosition end = inEntry ? text.GetPosition(span.End) : position;
        writer.WriteNumber("endLine", end.Line);
        writer.WriteNumber("endColumn", end.Column);
        writer.WriteNumber("start", inEntry ? span.Start : 0);
        writer.WriteNumber("length", inEntry ? span.Length : 0);
        if (!string.IsNullOrWhiteSpace(help))
            writer.WriteString("help", help);
        if (notes.Count > 0)
        {
            writer.WriteStartArray("notes");
            foreach (string note in notes)
                writer.WriteStringValue(note);
            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }

    private static string Severity(FletDiagnosticSeverity severity) => severity switch
    {
        FletDiagnosticSeverity.Warning => "warning",
        FletDiagnosticSeverity.Information => "information",
        FletDiagnosticSeverity.Hint => "hint",
        _ => "error",
    };

    /// <summary>Writes one JSON object through <paramref name="body"/> and returns it as text.</summary>
    internal static string Write(Action<Utf8JsonWriter> body)
    {
        ArrayBufferWriter<byte> buffer = new(1024);
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions
               {
                   // The page puts these strings in the DOM with textContent, never as HTML, so
                   // the default HTML-safe escaping would only make program output harder to read
                   // in the raw answer.
                   Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
               }))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
