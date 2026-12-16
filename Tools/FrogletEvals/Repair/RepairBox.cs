using System.Text;
using System.Text.RegularExpressions;

namespace Froglet.Evals.Repair;

/// <summary>A rewrite the box kept: which rule, at which reported line, and that line before and after.</summary>
/// <param name="Line">The line the diagnostic was reported at, from 1.</param>
/// <param name="LinesChanged">How many lines the rewrite changed (more than one only for a rule of file scope).</param>
public sealed record RepairApplication(string Rule, string Code, int Line, string Before, string After, int LinesChanged);

/// <param name="Candidate">What the box returns: the input itself, unchanged, when nothing was kept.</param>
/// <param name="Grade">The grade of <see cref="Candidate"/>.</param>
/// <param name="Applications">The rewrites kept, in order.</param>
/// <param name="Tries">How many rewrites were graded, kept or reverted.</param>
public sealed record RepairOutcome(string Candidate, GradeResult Grade, IReadOnlyList<RepairApplication> Applications, int Tries)
{
    public bool Changed => Applications.Count > 0;
}

/// <summary>
/// Fixes, with no model, the mistakes a model makes from the habits of other languages. It acts only on an error the
/// grader reports, at the line it reports: a candidate with no such error (one that passes, or prints a wrong result)
/// is returned as it came. For each reported error, in order, it tries the rules of the rules file that answer that
/// error's code and message, each place a rule's pattern matches on its own, then all of them together; a rewrite is
/// kept only when, graded again, that error (same code, same line) is gone and the file is no further from running
/// (see <see cref="Accepts"/>); otherwise it is reverted and the next rewrite is tried.
/// </summary>
/// <remarks>
/// The box never reads the expected output: a result that runs, right or wrong, is one rank, and it reads nothing
/// else of a grade than its outcome and its located diagnostics. Which forms it may rewrite at all is the rules
/// file's decision (<see cref="RepairRuleSet"/>), and forms two languages read differently are not among them.
/// </remarks>
/// <example>
/// <code>
/// RepairBox box = new(RepairRuleSet.LoadDefault());
/// RepairOutcome outcome = box.Repair("fun f(x: Int): Boolean { return x > 0 }\n", text => grader.Grade(task, text, explain: false));
/// // outcome.Candidate is "fun f(x: Int): Bool { return x > 0 }\n"; outcome.Applications[0].Rule is "boolean-type"
/// </code>
/// </example>
public sealed class RepairBox(RepairRuleSet rules, int maxTries = 60)
{
    /// <summary>Most rewrites graded for one candidate, kept or not: grading is the cost, and the order is fixed.</summary>
    public int MaxTries { get; } = maxTries;

    public RepairOutcome Repair(string candidate, Func<string, GradeResult> grade)
    {
        GradeResult current = grade(candidate);
        if (Located(current).Count == 0)
            return new RepairOutcome(candidate, current, [], 0);

        string text = candidate;
        List<RepairApplication> applications = [];
        int tries = 0;
        // Every text graded already: a rewrite reverted once is not graded again when a later pass meets it.
        HashSet<string> graded = new(StringComparer.Ordinal) { candidate };
        bool progressed = true;
        while (progressed && tries < MaxTries)
        {
            progressed = false;
            IReadOnlyList<GradeDiagnostic> located = Located(current);
            foreach (GradeDiagnostic target in located)
            {
                foreach (CompiledRule rule in rules.Rules)
                {
                    if (!string.Equals(rule.Rule.Code, target.Code, StringComparison.Ordinal))
                        continue;
                    Match message = rule.MessagePattern.Match(target.Message);
                    if (!message.Success)
                        continue;
                    if (rule.Rule.AlsoReportedElsewhere && !located.Any(other =>
                            other.Line != target.Line && other.Code == target.Code && other.Message == target.Message))
                        continue;

                    foreach (Rewrite rewrite in Rewrites(rule.Rule, message, text, target.Line))
                    {
                        if (tries >= MaxTries)
                            break;
                        if (!graded.Add(rewrite.Text))
                            continue;
                        tries++;
                        GradeResult after = grade(rewrite.Text);
                        if (!Accepts(current, target, after, rewrite.ChangedLines))
                            continue;
                        applications.Add(new RepairApplication(
                            rule.Rule.Id, target.Code, target.Line, LineOf(text, target.Line), LineOf(rewrite.Text, target.Line), rewrite.ChangedLines.Count));
                        text = rewrite.Text;
                        current = after;
                        progressed = true;
                        break;
                    }
                    if (progressed || tries >= MaxTries)
                        break;
                }
                if (progressed || tries >= MaxTries)
                    break;
            }
        }
        // Nothing kept: current is still the grade of the candidate, returned as it came.
        return applications.Count == 0
            ? new RepairOutcome(candidate, current, [], tries)
            : new RepairOutcome(text, current, applications, tries);
    }

    /// <summary>
    /// Whether a rewrite is kept: the error it answered (same code, same line) is gone, the outcome did not fall back
    /// (a file that ran does not stop compiling), and when the outcome stays the same, no new error appeared on a
    /// line the rewrite touched.
    /// </summary>
    internal static bool Accepts(GradeResult before, GradeDiagnostic target, GradeResult after, IReadOnlySet<int> changedLines)
    {
        if (Rank(after.Outcome) < Rank(before.Outcome))
            return false;
        if (after.Diagnostics.Any(diagnostic => diagnostic.Line == target.Line && diagnostic.Code == target.Code))
            return false;
        if (Rank(after.Outcome) == Rank(before.Outcome))
        {
            HashSet<(string, int)> known = before.Diagnostics.Select(diagnostic => (diagnostic.Code, diagnostic.Line)).ToHashSet();
            if (after.Diagnostics.Any(diagnostic => changedLines.Contains(diagnostic.Line) && !known.Contains((diagnostic.Code, diagnostic.Line))))
                return false;
        }
        return true;
    }

    /// <summary>Further from running is lower. Passing and printing a wrong result are one rank: the box does not read the expected output.</summary>
    private static int Rank(GradeOutcome outcome) => outcome switch
    {
        GradeOutcome.NoCode => 0,
        GradeOutcome.CompileError => 1,
        GradeOutcome.RuntimeError or GradeOutcome.BudgetExceeded => 2,
        _ => 3,
    };

    /// <summary>The errors the box can act on: a compile or run-time error with a line in the candidate.</summary>
    private static IReadOnlyList<GradeDiagnostic> Located(GradeResult grade) =>
        grade.Outcome is GradeOutcome.CompileError or GradeOutcome.RuntimeError
            ? grade.Diagnostics.Where(diagnostic => diagnostic.Line >= 1).ToList()
            : [];

    private sealed record Rewrite(string Text, IReadOnlySet<int> ChangedLines);

    /// <summary>
    /// The rewrites of one rule for one error, in a fixed order: for line scope, each match on the reported line
    /// alone, left to right, then all of them when there are several; for file scope, every match of the file at once.
    /// </summary>
    private static IEnumerable<Rewrite> Rewrites(RepairRule rule, Match message, string text, int line)
    {
        string find = RepairRuleSet.PlaceholderPattern.Replace(rule.Find, match => Regex.Escape(message.Groups[match.Groups["name"].Value].Value));
        string replace = RepairRuleSet.PlaceholderPattern.Replace(rule.Replace, match => message.Groups[match.Groups["name"].Value].Value.Replace("$", "$$"));
        Regex pattern = new(find, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        List<Line> lines = Split(text);
        if (line > lines.Count)
            yield break;

        if (rule.Scope == RepairScope.File)
        {
            HashSet<int> changed = [];
            List<Line> rewritten = lines.Select((current, index) =>
            {
                string content = pattern.Replace(current.Content, replace);
                if (content != current.Content)
                    changed.Add(index + 1);
                return current with { Content = content };
            }).ToList();
            if (changed.Count > 0)
                yield return new Rewrite(Join(rewritten), changed);
            yield break;
        }

        Line reported = lines[line - 1];
        // An empty match (a pattern that only inserts, such as "^(\s*)" before a name) is a place too.
        Match[] matches = pattern.Matches(reported.Content).ToArray();
        IEnumerable<Match[]> choices = matches.Select(match => new[] { match });
        if (matches.Length > 1)
            choices = choices.Append(matches);
        foreach (Match[] choice in choices)
        {
            StringBuilder content = new();
            int position = 0;
            foreach (Match match in choice)
            {
                content.Append(reported.Content, position, match.Index - position);
                content.Append(match.Result(replace));
                position = match.Index + match.Length;
            }
            content.Append(reported.Content, position, reported.Content.Length - position);
            if (content.ToString() == reported.Content)
                continue;
            List<Line> rewritten = [.. lines];
            rewritten[line - 1] = reported with { Content = content.ToString() };
            yield return new Rewrite(Join(rewritten), new HashSet<int> { line });
        }
    }

    /// <summary>A line's text and its end (<c>\n</c>, <c>\r\n</c>, or nothing for the last), so a rewrite keeps the file's line ends.</summary>
    private sealed record Line(string Content, string End);

    private static List<Line> Split(string text)
    {
        List<Line> lines = [];
        int start = 0;
        while (start <= text.Length)
        {
            int newline = text.IndexOf('\n', start);
            if (newline < 0)
            {
                if (start < text.Length)
                    lines.Add(new Line(text[start..], ""));
                break;
            }
            bool carriage = newline > start && text[newline - 1] == '\r';
            lines.Add(new Line(text[start..(carriage ? newline - 1 : newline)], carriage ? "\r\n" : "\n"));
            start = newline + 1;
        }
        return lines;
    }

    private static string Join(IEnumerable<Line> lines) => string.Concat(lines.Select(line => line.Content + line.End));

    private static string LineOf(string text, int line)
    {
        List<Line> lines = Split(text);
        return line >= 1 && line <= lines.Count ? lines[line - 1].Content : "";
    }
}
