using Froglet.Packages;

namespace Froglet.CodeRun;

/// <summary>
/// What an example must give: its standard output (line ends and trailing blanks aside), its exit code, and the
/// diagnostic codes it must report. Nothing given means: it runs and exits 0. Codes without an exit code accept any
/// exit (a warning leaves it at 0, an error does not); an index of diagnostics gives both
/// (<c>expectCodes: ["FLET1739"], expectExit: 1</c>).
/// </summary>
public sealed record CodeRunExpectation(string? Stdout = null, int? ExitCode = null, IReadOnlyList<string>? Codes = null)
{
    public IReadOnlyList<string> CodeList => Codes ?? [];

    /// <summary>What is wrong with <paramref name="result"/>, in a sentence, or null when it is what was expected.</summary>
    public string? Mismatch(CodeRunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Reason is not null)
            return $"it was not run ({result.Reason}): {FirstMessage(result)}";
        if (result.ExitCode is CodeRunExitCodes.HostFailure)
            return $"the runner failed: {FirstMessage(result)}";
        foreach (string code in CodeList)
        {
            if (!result.Diagnostics.Any(diagnostic => diagnostic.Code == code))
            {
                string reported = result.Diagnostics.Count == 0 ? "none" : string.Join(", ", result.Diagnostics.Select(d => d.Code).Distinct());
                return $"it should report {code}, and reported {reported}";
            }
        }
        int? exit = ExitCode ?? (CodeList.Count == 0 ? CodeRunExitCodes.Success : null);
        if (exit is { } wanted && result.ExitCode != wanted)
        {
            string why = result.ExitCode is CodeRunExitCodes.CompileError or CodeRunExitCodes.RuntimeError ? ": " + FirstMessage(result) : "";
            return $"it exits with {result.ExitCode}, not {wanted}{why}";
        }
        if (Stdout is { } expected && !FrogRunnableExamples.SameOutput(result.Stdout, expected))
            return $"it prints something else.\n  expected: {Shorten(expected)}\n  printed:  {Shorten(result.Stdout)}";
        return null;
    }

    /// <summary>
    /// What is wrong with a command example's run (<see cref="CodeRunCommands"/>): each expected code in its output as a
    /// word, its exit code (0 unless codes alone are given), its output once both are <see cref="CodeRunCommands.Masked"/>.
    /// <paramref name="output"/> is already masked of its folder.
    /// </summary>
    public string? CommandMismatch(int exitCode, string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        foreach (string code in CodeList)
        {
            if (!CodeRunCommands.Reports(output, code))
                return $"it should report {code}, and its output does not: {Shorten(output)}";
        }
        int? exit = ExitCode ?? (CodeList.Count == 0 ? CodeRunExitCodes.Success : null);
        if (exit is { } wanted && exitCode != wanted)
            return $"it exits with {exitCode}, not {wanted}: {Shorten(output)}";
        if (Stdout is { } expected && !FrogRunnableExamples.SameOutput(CodeRunCommands.Masked(output), CodeRunCommands.Masked(expected)))
        {
            // A tool's output is long and starts alike: the first line that differs says more than its start.
            (int line, string from, string printed) = FirstDifference(CodeRunCommands.Masked(expected), CodeRunCommands.Masked(output));
            return $"it prints something else, from line {line}.\n  expected: {Shorten(from)}\n  printed:  {Shorten(printed)}";
        }
        return null;
    }

    /// <summary>The first line (from 1) where two outputs differ, line ends and trailing blanks aside, and each one's from there.</summary>
    private static (int Line, string Expected, string Printed) FirstDifference(string expected, string printed)
    {
        static string[] Lines(string text) =>
            text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n', ' ', '\t').Split('\n').Select(line => line.TrimEnd()).ToArray();
        string[] want = Lines(expected), got = Lines(printed);
        int index = 0;
        while (index < want.Length && index < got.Length && want[index] == got[index])
            index++;
        return (index + 1, string.Join('\n', want.Skip(index)), string.Join('\n', got.Skip(index)));
    }

    private static string FirstMessage(CodeRunResult result)
    {
        CodeRunDiagnostic? first = result.Diagnostics.FirstOrDefault(diagnostic => diagnostic.IsError) ?? result.Diagnostics.FirstOrDefault();
        return first is null ? "(no diagnostic)" : $"{first.File}:{first.Line}:{first.Column} {first.Code}: {first.Message}";
    }

    internal static string Shorten(string text)
    {
        string flat = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "⏎", StringComparison.Ordinal);
        return flat.Length > 160 ? flat[..160] + "…" : flat;
    }
}

/// <summary>
/// One example as a page shows it and CI checks it: its files, input, declared capabilities, the tiers it is checked
/// on, whether a page offers Run (and why not), its budget, its packages, what it must give.
/// </summary>
public sealed class CodeRunExample
{
    /// <summary>Stable name in reports and in pages (<c>ch03/loops</c>, <c>README.md:12</c>).</summary>
    public required string Id { get; init; }

    /// <summary>Where it was read: a folder, a manifest, a page and line.</summary>
    public required string Origin { get; init; }

    public required IReadOnlyList<CodeRunFile> Files { get; init; }
    public string? Stdin { get; init; }
    public IReadOnlyList<string> Capabilities { get; init; } = [];

    /// <summary>The tiers it is checked on: <c>vm</c> (pages run this one), <c>il</c>, <c>native</c>.</summary>
    public IReadOnlyList<string> Tiers { get; init; } = [CodeRunTiers.Vm];

    /// <summary>Whether a page shows, after a run, what each line computed.</summary>
    public bool Values { get; init; } = true;

    /// <summary>False: a page shows the expected output and <see cref="Reason"/>, and CI only compiles it.</summary>
    public bool Run { get; init; } = true;
    public string? Reason { get; init; }

    /// <summary>Instructions at most; 0 is the default.</summary>
    public long Budget { get; init; }

    /// <summary>Packages it imports, as <c>name@version</c>.</summary>
    public IReadOnlyList<string> Packages { get; init; } = [];

    public CodeRunExpectation Expect { get; init; } = new();

    /// <summary>
    /// A frog command run on the files instead of the program (<see cref="CodeRunCommands"/>): its words after
    /// <c>frog</c>, such as <c>check main.flet</c>; empty for a program run as a page runs it. A command example's
    /// files are any relative paths, not only <c>.flet</c> modules.
    /// </summary>
    public IReadOnlyList<string> Command { get; init; } = [];

    public bool IsCommand => Command.Count > 0;

    /// <summary>The run a page or CI asks for.</summary>
    public CodeRunRequest ToRequest(bool traceValues = false) => new()
    {
        Files = Files,
        Stdin = Stdin,
        Capabilities = Capabilities,
        InstructionBudget = Budget,
        TraceValues = traceValues && Values,
    };

    /// <summary>Whether CI runs it, rather than only compiling it: <see cref="Run"/>, and every capability given.</summary>
    public bool Runs => Run && CodeRunCapabilities.WhyNotRunnable(Capabilities) is null;

    /// <summary>The command a page shows above its expected output: <c>frog check main.flet</c>.</summary>
    public string CommandLine => "frog " + string.Join(' ', Command);
}

/// <summary>The execution tiers an example can be checked on.</summary>
public static class CodeRunTiers
{
    public const string Vm = "vm";
    public const string Il = "il";
    public const string Native = "native";

    public static bool IsKnown(string? tier) => tier is Vm or Il or Native;
}
