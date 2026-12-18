using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Froglet.Evals.Grading;

/// <summary>
/// Grades with a program the suite names (<c>"grader": "command"</c> and <c>"graderCommand"</c> in
/// <c>suite.json</c>): what lets the harness evaluate another language, a DSL or a configuration format without a
/// line of C#. The candidate is written to a fresh temporary folder, the program is started there without a shell,
/// and its exit code decides.
/// </summary>
/// <remarks>
/// <para>
/// Placeholders in the arguments: <c>{candidate}</c> (the candidate's file, named <c>candidate&lt;extension&gt;</c>),
/// <c>{task}</c> (the task's folder, where a checker finds its own files: <c>solution.*</c>, <c>driver.*</c>, expected
/// output…), <c>{suite}</c> (the suite's folder, for a checker script shipped with it) and <c>{work}</c> (the
/// temporary folder). The program itself may be written <c>{suite}/check.py</c>, and may list alternatives
/// separated by <c>|</c>, tried in order until one starts: <c>py|python3</c> finds Python on Windows and on Linux.
/// </para>
/// <para>
/// Exit code 0 passes. 2 means the candidate does not compile, 3 that it fails when run, 4 that it does not end
/// (the checker's own time limit); any other code is a wrong result. A program that runs past the suite's <c>graderTimeoutSeconds</c> is stopped and counted as not ending.
/// What it prints (standard output, then standard error) is the feedback the model reads, and each line of the
/// form <c>code: X</c> adds <c>X</c> to the codes the report counts.
/// </para>
/// <para>
/// <b>Sandboxing is that program's job.</b> The harness runs it with the rights of the person running frog-evals;
/// a checker that compiles or runs model-written code must confine it itself (a container, a VM, an interpreter
/// with no file or network access, a time and memory limit).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // suite.json: { "grader": "command", "graderCommand": ["python", "{suite}/check.py", "{candidate}", "{task}"] }
/// EvalSuite suite = EvalSuite.Load("my-suite");
/// IGrader grader = new CommandGrader(suite.Directory, suite.Settings);
/// GradeResult result = grader.Grade(suite.Tasks[0], "print('hi')", explain: false);
/// </code>
/// </example>
public sealed partial class CommandGrader : IGrader
{
    private const int FeedbackLimit = 8 * 1024;

    private readonly string _suiteDirectory;
    private readonly SuiteSettings _settings;

    // The alternative of the program that started, so later gradings do not try the others again.
    private volatile string? _program;

    /// <param name="suiteDirectory">The folder <c>{suite}</c> stands for.</param>
    /// <param name="settings">The suite's settings: the command, the timeout and the candidate's extension.</param>
    public CommandGrader(string suiteDirectory, SuiteSettings settings)
    {
        if (settings.GraderCommand.Count == 0)
            throw new EvalException($"Suite '{settings.Name}': the command grader needs 'graderCommand'.");
        _suiteDirectory = Path.GetFullPath(suiteDirectory);
        _settings = settings;
    }

    /// <summary>A command grader has no context of its own: a condition gives files of the suite instead.</summary>
    public string? Context(string key) => null;

    /// <summary>Runs the suite's program on <paramref name="candidate"/>; <paramref name="explain"/> is not used.</summary>
    public GradeResult Grade(EvalTask task, string candidate, bool explain)
    {
        if (string.IsNullOrWhiteSpace(candidate))
            return new GradeResult(GradeOutcome.NoCode, [], "Your reply held no code.");

        string work = Path.Combine(Path.GetTempPath(), "frog-evals", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string candidatePath = Path.Combine(work, "candidate" + _settings.Extension);
            File.WriteAllText(candidatePath, candidate, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return Run(task, candidatePath, work);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A checker that left a process holding a file: the folder stays in the temporary folder.
            }
        }
    }

    private GradeResult Run(EvalTask task, string candidatePath, string work)
    {
        string Fill(string template) => Placeholder().Replace(template, match => match.Groups[1].Value switch
        {
            "candidate" => candidatePath,
            "task" => task.Directory,
            "suite" => _suiteDirectory,
            _ => work,
        });

        string[] programs = _program is { } known
            ? [known]
            : _settings.GraderCommand[0].Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        List<string> failures = [];
        foreach (string program in programs)
        {
            ProcessStartInfo start = new(Fill(program))
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = work,
            };
            foreach (string argument in _settings.GraderCommand.Skip(1))
                start.ArgumentList.Add(Fill(argument));

            using Process process = new() { StartInfo = start };
            try
            {
                process.Start();
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                failures.Add($"'{start.FileName}': {exception.Message}");
                continue;
            }
            _program = program;
            return Finish(process);
        }
        throw new EvalException($"Suite '{_settings.Name}': the grader could not be started ({string.Join("; ", failures)}).");
    }

    private GradeResult Finish(Process process)
    {
        process.StandardInput.Close();
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(TimeSpan.FromSeconds(_settings.GraderTimeoutSeconds)))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            return new GradeResult(GradeOutcome.BudgetExceeded, [],
                $"The check was stopped after {_settings.GraderTimeoutSeconds} s: the program does not end, or is far too slow.");
        }
        process.WaitForExit();

        string printed = (output.Result + errors.Result).Replace("\r\n", "\n").Trim();
        if (printed.Length > FeedbackLimit)
            printed = printed[..FeedbackLimit] + "\n(cut)";
        string[] codes = CodeLine().Matches(printed).Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal).ToArray();
        return process.ExitCode switch
        {
            0 => new GradeResult(GradeOutcome.Passed, codes, ""),
            2 => new GradeResult(GradeOutcome.CompileError, codes, Feedback("The file does not compile.", printed)),
            3 => new GradeResult(GradeOutcome.RuntimeError, codes, Feedback("The file fails when it runs.", printed)),
            4 => new GradeResult(GradeOutcome.BudgetExceeded, codes, Feedback("The file does not end.", printed)),
            _ => new GradeResult(GradeOutcome.WrongOutput, codes, Feedback("The file does not give the expected result.", printed)),
        };
    }

    private static string Feedback(string headline, string printed) =>
        printed.Length == 0 ? headline + "\n" : $"{headline}\n\n{printed}\n";

    [GeneratedRegex(@"\{(candidate|task|suite|work)\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^code:\s*(\S+)\s*$", RegexOptions.Multiline)]
    private static partial Regex CodeLine();
}
