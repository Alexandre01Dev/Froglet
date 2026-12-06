using Froglet.Debugging;

namespace Froglet.CodeRun;

/// <summary>One file of an example: its name (<c>main.flet</c> is the entry) and its text.</summary>
/// <remarks>
/// A class, not a record, like <see cref="CodeRunDiagnostic"/>: the page's wasm keeps every member a record generates
/// (equality, printing, cloning), and nothing compares or prints these.
/// </remarks>
public sealed class CodeRunFile(string name, string text)
{
    public string Name { get; } = name;

    public string Text { get; } = text;
}

/// <summary>
/// What a run is asked to do: the example's files, its standard input, the capabilities it declares, and its budgets.
/// Every field has the meaning it has in a page (<c>froglet-embed/2</c>'s <c>run</c> message) and in a CI check.
/// </summary>
public sealed class CodeRunRequest
{
    /// <summary>The files; one of them is <see cref="CodeRunLimits.EntryFileName"/>.</summary>
    public required IReadOnlyList<CodeRunFile> Files { get; init; }

    /// <summary>What <c>readLine()</c> reads; null is an empty input.</summary>
    public string? Stdin { get; init; }

    /// <summary>The capabilities the example declares (<c>fs</c>, <c>net</c>…); none by default.</summary>
    public IReadOnlyList<string> Capabilities { get; init; } = [];

    /// <summary>VM instructions at most; 0 or less is <see cref="CodeRunLimits.DefaultInstructionBudget"/>.</summary>
    public long InstructionBudget { get; init; }

    /// <summary>Standard output kept at most, in UTF-16 code units; 0 or less is <see cref="CodeRunLimits.DefaultOutputLimit"/>.</summary>
    public int OutputLimit { get; init; }

    /// <summary>Also record what each line of the entry file assigned or computed (<see cref="FletValueTrace"/>).</summary>
    public bool TraceValues { get; init; }

    /// <summary>A request of one file, <c>main.flet</c>.</summary>
    public static CodeRunRequest Of(string source, string? stdin = null) =>
        new() { Files = [new CodeRunFile(CodeRunLimits.EntryFileName, source)], Stdin = stdin };
}

/// <summary>
/// A diagnostic as pages show it: 1-based lines and columns in UTF-16 units, the end known in the example's own files,
/// <see cref="Phase"/> saying who reported it (<c>compile</c>, <c>runtime</c>, <c>host</c>).
/// </summary>
public sealed class CodeRunDiagnostic(
    string code,
    string message,
    string severity,
    string phase,
    string file,
    int line,
    int column,
    int endLine,
    int endColumn,
    int start,
    int length,
    string? help = null,
    IReadOnlyList<string>? notes = null)
{
    public string Code { get; } = code;
    public string Message { get; } = message;
    public string Severity { get; } = severity;
    public string Phase { get; } = phase;
    public string File { get; } = file;
    public int Line { get; } = line;
    public int Column { get; } = column;
    public int EndLine { get; } = endLine;
    public int EndColumn { get; } = endColumn;
    public int Start { get; } = start;
    public int Length { get; } = length;
    public string? Help { get; } = help;
    public IReadOnlyList<string>? Notes { get; } = notes;

    public bool IsError => Severity == "error";
}

/// <summary>Why a run did not happen at all, when it did not.</summary>
public static class CodeRunReasons
{
    /// <summary>The example is malformed: a file name, a size, a budget, a capability name.</summary>
    public const string Invalid = "invalid";

    /// <summary>The example declares a capability this host does not give; it is shown with its expected output.</summary>
    public const string NotRunnable = "not-runnable";
}

/// <summary>
/// The exit codes of a run, the same in pages and in CI. 124 (time limit) and 130 (stopped) are given by the page,
/// which stops the worker; a run in process is bounded by its instruction budget instead.
/// </summary>
public static class CodeRunExitCodes
{
    public const int Success = 0;
    public const int CompileError = 1;
    public const int RuntimeError = 2;
    public const int InvalidExample = 65;
    public const int NotRunnable = 69;
    public const int HostFailure = 70;
    public const int TimeLimit = 124;
    public const int Stopped = 130;
}

/// <summary>The outcome of one run.</summary>
public sealed class CodeRunResult
{
    public int ExitCode { get; init; }
    public string Stdout { get; init; } = "";
    public string Stderr { get; init; } = "";
    public bool StdoutTruncated { get; init; }
    public IReadOnlyList<CodeRunDiagnostic> Diagnostics { get; init; } = [];

    /// <summary>The traced values (requests with <see cref="CodeRunRequest.TraceValues"/> that ran), else null.</summary>
    public IReadOnlyList<FletTracedValue>? Values { get; init; }
    public bool ValuesTruncated { get; init; }

    public long Instructions { get; init; }
    public double CompileMs { get; init; }
    public double RunMs { get; init; }

    /// <summary><see cref="CodeRunReasons"/> when nothing was compiled or run, else null.</summary>
    public string? Reason { get; init; }

    public bool IsSuccess => ExitCode == CodeRunExitCodes.Success;
}

/// <summary>The bounds every host applies, so that an example passes or fails the same way everywhere.</summary>
public static class CodeRunLimits
{
    public const string EntryFileName = "main.flet";
    public const int MaxFiles = 16;
    public const int MaxFileChars = 64 * 1024;
    public const int MaxTotalChars = 256 * 1024;
    public const int MaxStdinChars = 64 * 1024;
    public const long DefaultInstructionBudget = 10_000_000;
    public const long MaxInstructionBudget = 100_000_000;
    public const int DefaultOutputLimit = 64 * 1024;
    public const int MaxOutputLimit = 1 << 20;
    public const int MaxCapabilities = 16;
}
