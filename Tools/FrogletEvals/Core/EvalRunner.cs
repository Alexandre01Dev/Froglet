using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Froglet.Evals;

/// <summary>One answer of the model and what the grader made of it.</summary>
/// <param name="PromptChars">The size of everything sent for this round, for models that report no tokens.</param>
public sealed record RoundRecord(
    int Round,
    GradeOutcome Outcome,
    IReadOnlyList<string> Codes,
    int? InputTokens,
    int? OutputTokens,
    int PromptChars,
    int ReplyChars,
    double ElapsedMs);

/// <summary>One task, under one condition, tried once: a line of <c>results.jsonl</c>.</summary>
/// <param name="SolvedAtRound">The round that passed, or null when none did.</param>
/// <param name="Error">Why the model gave no answer; such an attempt is counted apart, neither solved nor failed.</param>
public sealed record AttemptRecord(
    string Suite,
    string Model,
    string Condition,
    string Task,
    string Category,
    int Trial,
    int? SolvedAtRound,
    IReadOnlyList<RoundRecord> Rounds,
    string? Error)
{
    [JsonIgnore]
    public string Key => $"{Model}\n{Condition}\n{Task}\n{Trial}";
}

public sealed record RunOptions(int Trials = 1, int Parallel = 1, string? OutputDirectory = null);

/// <summary>
/// Runs tasks under conditions against a model: ask, grade, and — when the condition allows more rounds — tell
/// the model what the grader found and ask again.
/// </summary>
/// <example>
/// <code>
/// EvalSuite suite = EvalSuite.Load("Tools/FrogletEvals/suites/froglet-core");
/// EvalRunner runner = new(suite, new FrogletGrader(), ScriptedClient.Reference(suite));
/// IReadOnlyList&lt;AttemptRecord&gt; attempts = await runner.RunAsync(suite.Tasks, suite.Conditions, new RunOptions(), CancellationToken.None);
/// Console.WriteLine(EvalReport.Markdown(EvalReport.Summarize(attempts)));
/// </code>
/// </example>
public sealed class EvalRunner(EvalSuite suite, IGrader grader, IModelClient model)
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public const string ResultsFileName = "results.jsonl";

    /// <summary>Called after each attempt, in completion order.</summary>
    public Action<AttemptRecord>? Progress { get; init; }

    /// <summary>
    /// Runs every task under every condition, <see cref="RunOptions.Trials"/> times. With an output folder, each
    /// attempt is appended to <c>results.jsonl</c> as it ends and its replies are kept under <c>attempts/</c>; an
    /// attempt the model answered in that file is not run again, so an interrupted run resumes, and one it did not
    /// answer (a usage limit, a timeout) is tried again.
    /// </summary>
    public async Task<IReadOnlyList<AttemptRecord>> RunAsync(
        IReadOnlyList<EvalTask> tasks,
        IReadOnlyList<EvalCondition> conditions,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        Dictionary<string, string> systems = conditions.ToDictionary(condition => condition.Name, SystemPrompt, StringComparer.Ordinal);

        List<AttemptRecord> done = [];
        string? resultsPath = null;
        if (options.OutputDirectory is { } output)
        {
            Directory.CreateDirectory(output);
            resultsPath = Path.Combine(output, ResultsFileName);
            done.AddRange(ReadResults(resultsPath).Where(attempt => attempt.Error is null));
        }
        HashSet<string> known = done.Select(attempt => attempt.Key).ToHashSet(StringComparer.Ordinal);

        List<(EvalTask Task, EvalCondition Condition, int Trial)> work = [];
        foreach (EvalCondition condition in conditions)
        {
            foreach (EvalTask task in tasks)
            {
                for (int trial = 1; trial <= Math.Max(1, options.Trials); trial++)
                {
                    if (!known.Contains($"{model.Name}\n{condition.Name}\n{task.Id}\n{trial}"))
                        work.Add((task, condition, trial));
                }
            }
        }

        Lock gate = new();
        await Parallel.ForEachAsync(
            work,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, options.Parallel), CancellationToken = cancellationToken },
            async (item, token) =>
            {
                AttemptRecord attempt = await AttemptAsync(item.Task, item.Condition, item.Trial, systems[item.Condition.Name], options.OutputDirectory, token);
                lock (gate)
                {
                    done.Add(attempt);
                    if (resultsPath is not null)
                        File.AppendAllText(resultsPath, JsonSerializer.Serialize(attempt, JsonOptions) + "\n");
                    Progress?.Invoke(attempt);
                }
            });
        return done;
    }

    /// <summary>The system prompt of a condition: the suite's own line, then each context text.</summary>
    public string SystemPrompt(EvalCondition condition)
    {
        StringBuilder system = new(suite.Settings.System.Trim());
        foreach (string source in condition.Context)
        {
            string text = source.StartsWith('@')
                ? grader.Context(source[1..]) ?? throw new EvalException($"Condition '{condition.Name}': the grader has no context named '{source}'.")
                : ReadContextFile(condition, source);
            system.Append("\n\n").Append(text.Replace("\r\n", "\n").Trim());
        }
        return system.ToString();
    }

    /// <summary>The first message a model reads for a task.</summary>
    public string FirstMessage(EvalTask task) => $"{task.Prompt}\n\n{suite.Settings.ReplyFormat}";

    private string ReadContextFile(EvalCondition condition, string source)
    {
        string path = Path.Combine(suite.Directory, source);
        return File.Exists(path)
            ? File.ReadAllText(path)
            : throw new EvalException($"Condition '{condition.Name}': the context file '{source}' does not exist.");
    }

    private async Task<AttemptRecord> AttemptAsync(
        EvalTask task, EvalCondition condition, int trial, string system, string? output, CancellationToken cancellationToken)
    {
        List<ModelMessage> messages = [new ModelMessage("user", FirstMessage(task))];
        List<RoundRecord> rounds = [];
        int? solvedAt = null;
        string? error = null;
        bool explain = condition.Feedback == FeedbackKind.DiagnosticsAndExplanations;
        string? folder = output is null ? null : Path.Combine(output, "attempts", FileName(condition.Name), task.Id);
        if (folder is not null)
            Directory.CreateDirectory(folder);

        for (int round = 1; round <= condition.MaxRounds; round++)
        {
            ModelRequest request = new(system, messages.ToArray(), new EvalCall(task.Id, condition.Name, trial, round));
            Stopwatch clock = Stopwatch.StartNew();
            ModelReply reply;
            try
            {
                reply = await model.CompleteAsync(request, cancellationToken);
            }
            catch (ModelException exception)
            {
                error = exception.Message;
                break;
            }
            clock.Stop();

            string? code = CodeExtraction.Extract(reply.Text, suite.Settings.Fences);
            GradeResult grade = grader.Grade(task, code ?? "", explain);
            rounds.Add(new RoundRecord(
                round,
                grade.Outcome,
                grade.Codes,
                reply.InputTokens,
                reply.OutputTokens,
                system.Length + messages.Sum(message => message.Text.Length),
                reply.Text.Length,
                Math.Round(clock.Elapsed.TotalMilliseconds, 1)));

            if (folder is not null)
            {
                string stem = Path.Combine(folder, $"t{trial}-r{round}");
                File.WriteAllText(stem + ".reply.md", reply.Text);
                if (code is not null)
                    File.WriteAllText(stem + suite.Settings.Extension, code);
                if (!grade.Passed)
                    File.WriteAllText(stem + ".feedback.txt", grade.Feedback);
            }

            if (grade.Passed)
            {
                solvedAt = round;
                break;
            }
            if (condition.Feedback == FeedbackKind.None)
                break;
            messages.Add(new ModelMessage("assistant", reply.Text));
            messages.Add(new ModelMessage("user", $"{grade.Feedback.TrimEnd()}\n\n{suite.Settings.RetryFormat}"));
        }

        return new AttemptRecord(suite.Settings.Name, model.Name, condition.Name, task.Id, task.Category, trial, solvedAt, rounds, error);
    }

    /// <summary>
    /// The attempts a results file holds. A line that does not read (a run cut mid-write) is skipped, and when an
    /// attempt is there twice (tried again after the model gave no answer) the later line stands.
    /// </summary>
    public static IReadOnlyList<AttemptRecord> ReadResults(string path)
    {
        List<AttemptRecord> attempts = [];
        if (!File.Exists(path))
            return attempts;
        Dictionary<string, int> places = new(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            try
            {
                if (JsonSerializer.Deserialize<AttemptRecord>(line, JsonOptions) is not { } attempt)
                    continue;
                if (places.TryGetValue(attempt.Key, out int place))
                {
                    attempts[place] = attempt;
                }
                else
                {
                    places[attempt.Key] = attempts.Count;
                    attempts.Add(attempt);
                }
            }
            catch (JsonException)
            {
            }
        }
        return attempts;
    }

    /// <summary>The folder name of a condition under <c>attempts/</c>.</summary>
    internal static string FileName(string name) =>
        new(name.Select(character => char.IsLetterOrDigit(character) || character is '-' or '_' or '.' or '+' ? character : '_').ToArray());
}
