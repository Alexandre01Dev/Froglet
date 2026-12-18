using System.Collections.Concurrent;
using System.Text;
using Froglet.Diagnostics;
using Froglet.LanguageServer.Mcp.Engine;
using Froglet.LanguageServer.Mcp.Explain;
using Froglet.LanguageServer.Mcp.Skills;
using Froglet.Text;

namespace Froglet.Evals.Grading;

/// <summary>
/// Grades a Froglet candidate with the MCP server's engine (<see cref="ProgramRunner"/>): the candidate, then the
/// task's driver, compiled as one loose file and run on the VM with the standard library alone — no file, no
/// network, no native code — under the task's instruction budget. It passes when what the driver prints is what
/// it prints after the reference solution.
/// </summary>
/// <remarks>
/// The candidate comes first, so a diagnostic's line is the line of the file the model wrote. The driver's output
/// starts after a marker line; what the candidate prints on its own is ignored.
/// </remarks>
public sealed class FrogletGrader : IGrader
{
    /// <summary>The <c>@key</c> of the language section of <c>frog ai skills</c>.</summary>
    public const string LanguageContext = "froglet-language";

    internal const string Marker = "==== checks ====";

    private const int OutputLimit = 64 * 1024;
    private const int ShownErrors = 8;
    private const int ExplainedCodes = 3;

    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _expected = new(StringComparer.Ordinal);
    private readonly IFrogletExplanationSource _explanations;

    /// <param name="explanations">Where the explain feedback reads a code's explanation; the compiler's own by default.</param>
    /// <example>
    /// <code>
    /// GradeResult result = new FrogletGrader().Grade(task, "fun sum(xs: List&lt;Int&gt;): Int { return 0 }", explain: true);
    /// </code>
    /// </example>
    public FrogletGrader(IFrogletExplanationSource? explanations = null) =>
        _explanations = explanations ?? CompilerExplanationSource.Instance;

    public string? Context(string key) => key == LanguageContext ? AgentSkills.Language : null;

    public GradeResult Grade(EvalTask task, string candidate, bool explain)
    {
        if (string.IsNullOrWhiteSpace(candidate))
            return new GradeResult(GradeOutcome.NoCode, [], "Your reply held no code.");

        IReadOnlyList<string> expected = Expected(task);
        Composed composed = Compose(task, candidate);
        SnippetOutcome outcome = Run(composed.Program, task.MaxInstructions);
        SourceText text = SourceText.From(composed.Program, "candidate.flet");

        if (outcome.Run is not { } run)
        {
            List<Diagnostic> errors = outcome.Diagnostics
                .Where(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error)
                .ToList();
            StringBuilder feedback = new();
            feedback.Append($"The file does not compile ({Plural(errors.Count, "error", "errors")}).\n");
            List<GradeDiagnostic> places = [];
            foreach (Diagnostic error in errors)
            {
                int line = Math.Clamp(text.GetPosition(Math.Clamp(error.Span.Start, 0, text.Length)).Line, 1, text.LineCount);
                places.Add(new GradeDiagnostic(error.Code, line > composed.CandidateLines ? 0 : line, error.Message));
            }
            foreach (Diagnostic error in errors.Take(ShownErrors))
            {
                TextPosition position = text.GetPosition(Math.Clamp(error.Span.Start, 0, text.Length));
                position = position with { Line = Math.Clamp(position.Line, 1, text.LineCount) };
                feedback.Append('\n').Append(error.Code);
                feedback.Append(position.Line > composed.CandidateLines
                    ? " in the code that checks your file: "
                    : $" at line {position.Line}, column {position.Column}: ");
                feedback.Append(error.Message).Append('\n');
                feedback.Append("    ").Append(Locations.LineText(text, position.Line).Trim()).Append('\n');
                if (!string.IsNullOrWhiteSpace(error.Help))
                    feedback.Append("    help: ").Append(error.Help).Append('\n');
            }
            if (errors.Count > ShownErrors)
                feedback.Append($"\n({errors.Count - ShownErrors} more.)\n");

            string[] codes = errors.Select(error => error.Code).Distinct(StringComparer.Ordinal).ToArray();
            return new GradeResult(GradeOutcome.CompileError, codes, WithExplanations(feedback, codes, explain)) { Diagnostics = places };
        }

        if (run.BudgetExceeded)
        {
            return new GradeResult(GradeOutcome.BudgetExceeded, [run.Error!.Code],
                $"The file compiles, but the run was stopped after {task.MaxInstructions} instructions: a loop does not end, or the work is far too slow.");
        }

        if (run.Error is { } failure)
        {
            StringBuilder feedback = new();
            feedback.Append($"The file compiles but fails when it runs: {failure.Code}");
            int line = failure.Position.Line;
            if (line >= 1 && line <= text.LineCount)
            {
                feedback.Append(line > composed.CandidateLines ? " while this check ran" : $" at line {line}");
                feedback.Append($": {failure.Message}\n    {Locations.LineText(text, line).Trim()}\n");
            }
            else
            {
                feedback.Append($": {failure.Message}\n");
            }
            string[] codes = [failure.Code];
            GradeDiagnostic place = new(failure.Code, line >= 1 && line <= composed.CandidateLines ? line : 0, failure.Message);
            return new GradeResult(GradeOutcome.RuntimeError, codes, WithExplanations(feedback, codes, explain)) { Diagnostics = [place] };
        }

        IReadOnlyList<string> actual = Checks(run.Output, task.Driver is not null);
        int difference = FirstDifference(expected, actual);
        if (difference < 0)
            return new GradeResult(GradeOutcome.Passed, [], "");

        string wanted = difference < expected.Count ? expected[difference] : "(nothing more)";
        string got = difference < actual.Count ? actual[difference] : "(nothing)";
        string where = task.Driver is null
            ? $"line {difference + 1} of what it prints is wrong"
            : $"check {difference + 1} of {expected.Count} gives a different result";
        return new GradeResult(GradeOutcome.WrongOutput, [],
            $"The file compiles and runs, but {where}.\n  expected: {wanted}\n  got:      {got}\n");
    }

    /// <summary>What the driver prints after the reference solution; computed once per task (keyed by content, so two suites can share an id).</summary>
    private IReadOnlyList<string> Expected(EvalTask task) => _expected.GetOrAdd($"{task.Id}\n{task.Solution}\n{task.Driver}", _ =>
    {
        Composed composed = Compose(task, task.Solution);
        SnippetOutcome outcome = Run(composed.Program, task.MaxInstructions);
        if (outcome.Run is not { } run)
        {
            Diagnostic? first = outcome.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error);
            throw new EvalException($"Task '{task.Id}': the reference solution does not compile ({first?.Code} at line {first?.Position.Line} of solution + driver: {first?.Message}).");
        }
        if (run.Error is { } failure)
            throw new EvalException($"Task '{task.Id}': the reference solution fails when it runs ({failure.Code} at line {failure.Position.Line} of solution + driver: {failure.Message}).");

        IReadOnlyList<string> lines = Checks(run.Output, task.Driver is not null);
        if (lines.Count == 0)
            throw new EvalException($"Task '{task.Id}': the reference solution prints nothing to compare, so every candidate would pass.");
        return lines;
    });

    // No lock: RunSnippet writes each program into a folder of its own and builds a fresh host, output and machine,
    // so attempts graded in parallel share nothing.
    private static SnippetOutcome Run(string program, long budget) =>
        ProgramRunner.RunSnippet(program, budget, entryFunction: null, OutputLimit);

    private sealed record Composed(string Program, int CandidateLines);

    private static Composed Compose(EvalTask task, string candidate)
    {
        string body = candidate.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd() + "\n";
        int lines = body.Count(character => character == '\n');
        return task.Driver is null
            ? new Composed(body, lines)
            : new Composed($"{body}\nprint(\"{Marker}\")\n{task.Driver}", lines);
    }

    /// <summary>The lines to compare: all of them, or those after the marker when a driver printed them.</summary>
    private static IReadOnlyList<string> Checks(string output, bool afterMarker)
    {
        List<string> lines = output.Replace("\r\n", "\n").Split('\n').Select(line => line.TrimEnd()).ToList();
        if (afterMarker)
        {
            int marker = lines.LastIndexOf(Marker);
            lines = marker < 0 ? [] : lines[(marker + 1)..];
        }
        while (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static int FirstDifference(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int shared = Math.Min(expected.Count, actual.Count);
        for (int index = 0; index < shared; index++)
        {
            if (!string.Equals(expected[index], actual[index], StringComparison.Ordinal))
                return index;
        }
        return expected.Count == actual.Count ? -1 : shared;
    }

    private string WithExplanations(StringBuilder feedback, IReadOnlyList<string> codes, bool explain)
    {
        if (!explain)
            return feedback.ToString();
        foreach (string code in codes.Take(ExplainedCodes))
        {
            if (_explanations.Explain(code) is not { } explanation)
                continue;
            feedback.Append($"\nAbout {explanation.Code}: {explanation.Cause.Trim()}\n");
            if (!string.IsNullOrWhiteSpace(explanation.Help))
                feedback.Append($"How to fix it: {explanation.Help.Trim()}\n");
            if (explanation is { FailingExample: { } failing, FixedExample: { } working })
            {
                feedback.Append($"This fails:\n```froglet\n{failing.TrimEnd()}\n```\n");
                feedback.Append($"This works:\n```froglet\n{working.TrimEnd()}\n```\n");
            }
        }
        return feedback.ToString();
    }

    private static string Plural(int count, string singular, string plural) =>
        $"{count} {(count == 1 ? singular : plural)}";
}
