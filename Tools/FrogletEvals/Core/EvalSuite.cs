using System.Text.Json;
using System.Text.Json.Serialization;

namespace Froglet.Evals;

/// <summary>One thing a model is asked to write, with the reference answer that proves the task can be solved.</summary>
/// <param name="Id">The task's folder name, such as <c>collections-word-count</c>.</param>
/// <param name="Category">The part of the id before its first <c>-</c>: what the report groups by.</param>
/// <param name="Prompt">What the model reads (<c>prompt.md</c>).</param>
/// <param name="Solution">A reference answer (<c>solution.*</c>); never shown to the model.</param>
/// <param name="Driver">
/// Checking code appended after the candidate (<c>driver.*</c>); never shown to the model. Without one, the
/// candidate is a whole program and everything it prints is compared.
/// </param>
/// <param name="MaxInstructions">The run's budget, so an endless loop ends as a failure instead of a hang.</param>
public sealed record EvalTask(
    string Id,
    string Category,
    string Prompt,
    string Solution,
    string? Driver,
    long MaxInstructions,
    string Directory);

/// <summary>How feedback reaches the model between two rounds.</summary>
public enum FeedbackKind
{
    /// <summary>One round only: the first answer is the answer.</summary>
    None,

    /// <summary>What the grader found (diagnostics, the run's error, the first wrong line).</summary>
    Diagnostics,

    /// <summary><see cref="Diagnostics"/>, plus the grader's explanation of each code.</summary>
    DiagnosticsAndExplanations,
}

/// <summary>
/// A condition of the experiment: what the model is told before the task, and whether it gets to try again.
/// Conditions are data (<c>conditions/*.json</c>), so a new idea — another skill text, more rounds — is a new
/// file, not new code.
/// </summary>
/// <param name="Context">
/// Texts added to the system prompt, in order. <c>@key</c> asks the grader (<see cref="IGrader.Context"/>);
/// anything else is a file path relative to the suite folder.
/// </param>
public sealed record EvalCondition(
    string Name,
    string Description,
    IReadOnlyList<string> Context,
    int MaxRounds,
    FeedbackKind Feedback);

/// <summary>What <c>suite.json</c> says.</summary>
/// <param name="GraderCommand">
/// For <c>"grader": "command"</c>: the program that grades and its arguments (see <c>Grading/CommandGrader.cs</c>).
/// </param>
/// <param name="GraderTimeoutSeconds">For <c>"grader": "command"</c>: how long one grading may take.</param>
public sealed record SuiteSettings(
    string Name,
    string Language,
    IReadOnlyList<string> Fences,
    string Extension,
    string Grader,
    string System,
    string ReplyFormat,
    string RetryFormat,
    long MaxInstructions,
    IReadOnlyList<string> GraderCommand,
    int GraderTimeoutSeconds);

/// <summary>A folder of tasks and conditions: <c>suite.json</c>, <c>tasks/&lt;id&gt;/</c>, <c>conditions/*.json</c>.</summary>
/// <example>
/// <code>
/// EvalSuite suite = EvalSuite.Load("Tools/FrogletEvals/suites/froglet-core");
/// foreach (EvalTask task in suite.Tasks)
///     Console.WriteLine($"{task.Id}: {task.Prompt.Length} characters");
/// </code>
/// </example>
public sealed class EvalSuite
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private EvalSuite(string directory, SuiteSettings settings, IReadOnlyList<EvalTask> tasks, IReadOnlyList<EvalCondition> conditions)
    {
        Directory = directory;
        Settings = settings;
        Tasks = tasks;
        Conditions = conditions;
    }

    public string Directory { get; }

    public SuiteSettings Settings { get; }

    /// <summary>Sorted by id.</summary>
    public IReadOnlyList<EvalTask> Tasks { get; }

    /// <summary>Sorted by name.</summary>
    public IReadOnlyList<EvalCondition> Conditions { get; }

    public static EvalSuite Load(string directory)
    {
        directory = Path.GetFullPath(directory);
        string settingsPath = Path.Combine(directory, "suite.json");
        if (!File.Exists(settingsPath))
            throw new EvalException($"'{directory}' is not a suite: it has no suite.json.");

        SuiteFile file = Read<SuiteFile>(settingsPath);
        SuiteSettings settings = new(
            file.Name ?? Path.GetFileName(directory),
            file.Language ?? throw new EvalException($"{settingsPath}: 'language' is missing."),
            file.Fences is { Count: > 0 } ? file.Fences : [],
            file.Extension ?? ".txt",
            file.Grader ?? throw new EvalException($"{settingsPath}: 'grader' is missing."),
            file.System ?? $"You write {file.Language} code.",
            file.ReplyFormat ?? "Reply with the complete file in one fenced code block and nothing else.",
            file.RetryFormat ?? "Fix it and reply with the complete corrected file in one fenced code block and nothing else.",
            file.MaxInstructions ?? 10_000_000,
            file.GraderCommand ?? [],
            file.GraderTimeoutSeconds ?? 60);
        if (!settings.Extension.StartsWith('.'))
            throw new EvalException($"{settingsPath}: 'extension' must start with a dot, such as \".flet\".");
        if (settings.Grader == "command" && settings.GraderCommand.Count == 0)
            throw new EvalException($"{settingsPath}: the command grader needs 'graderCommand', the program and its arguments.");

        return new EvalSuite(directory, settings, LoadTasks(directory, settings), LoadConditions(directory));
    }

    private static List<EvalTask> LoadTasks(string directory, SuiteSettings settings)
    {
        string tasksDirectory = Path.Combine(directory, "tasks");
        if (!System.IO.Directory.Exists(tasksDirectory))
            throw new EvalException($"'{directory}' has no tasks folder.");

        List<EvalTask> tasks = [];
        foreach (string taskDirectory in System.IO.Directory.EnumerateDirectories(tasksDirectory).Order(StringComparer.Ordinal))
        {
            string id = Path.GetFileName(taskDirectory);
            string promptPath = Path.Combine(taskDirectory, "prompt.md");
            string solutionPath = Path.Combine(taskDirectory, "solution" + settings.Extension);
            if (!File.Exists(promptPath))
                throw new EvalException($"Task '{id}' has no prompt.md.");
            if (!File.Exists(solutionPath))
                throw new EvalException($"Task '{id}' has no solution{settings.Extension}: a task without a reference answer cannot be checked.");

            string driverPath = Path.Combine(taskDirectory, "driver" + settings.Extension);
            string optionsPath = Path.Combine(taskDirectory, "task.json");
            TaskFile options = File.Exists(optionsPath) ? Read<TaskFile>(optionsPath) : new TaskFile();
            int dash = id.IndexOf('-');
            tasks.Add(new EvalTask(
                id,
                dash > 0 ? id[..dash] : id,
                Normalize(File.ReadAllText(promptPath)).Trim(),
                Normalize(File.ReadAllText(solutionPath)),
                File.Exists(driverPath) ? Normalize(File.ReadAllText(driverPath)) : null,
                options.MaxInstructions ?? settings.MaxInstructions,
                taskDirectory));
        }
        if (tasks.Count == 0)
            throw new EvalException($"'{tasksDirectory}' holds no task.");
        return tasks;
    }

    private static List<EvalCondition> LoadConditions(string directory)
    {
        string conditionsDirectory = Path.Combine(directory, "conditions");
        if (!System.IO.Directory.Exists(conditionsDirectory))
            throw new EvalException($"'{directory}' has no conditions folder.");

        List<EvalCondition> conditions = [];
        foreach (string path in System.IO.Directory.EnumerateFiles(conditionsDirectory, "*.json").Order(StringComparer.Ordinal))
        {
            ConditionFile file = Read<ConditionFile>(path);
            string name = file.Name ?? Path.GetFileNameWithoutExtension(path);
            int rounds = file.MaxRounds ?? 1;
            FeedbackKind feedback = file.Feedback ?? FeedbackKind.None;
            if (rounds < 1)
                throw new EvalException($"{path}: 'maxRounds' must be at least 1.");
            if (rounds > 1 && feedback == FeedbackKind.None)
                throw new EvalException($"{path}: {rounds} rounds need a 'feedback' other than none, or every round would repeat the first.");
            conditions.Add(new EvalCondition(name, file.Description ?? "", file.Context ?? [], rounds, feedback));
        }
        if (conditions.Count == 0)
            throw new EvalException($"'{conditionsDirectory}' holds no condition.");
        return conditions.OrderBy(condition => condition.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>The conditions named in <paramref name="names"/> (comma-separated), or all of them.</summary>
    public IReadOnlyList<EvalCondition> SelectConditions(string? names)
    {
        if (string.IsNullOrWhiteSpace(names))
            return Conditions;
        List<EvalCondition> selected = [];
        foreach (string name in names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            selected.Add(Conditions.FirstOrDefault(condition => condition.Name == name)
                ?? throw new EvalException($"No condition named '{name}'. This suite has: {string.Join(", ", Conditions.Select(condition => condition.Name))}."));
        }
        return selected;
    }

    /// <summary>The tasks whose id contains one of <paramref name="filters"/> (comma-separated), or all of them.</summary>
    public IReadOnlyList<EvalTask> SelectTasks(string? filters)
    {
        if (string.IsNullOrWhiteSpace(filters))
            return Tasks;
        string[] parts = filters.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        List<EvalTask> selected = Tasks.Where(task => parts.Any(part => task.Id.Contains(part, StringComparison.OrdinalIgnoreCase))).ToList();
        if (selected.Count == 0)
            throw new EvalException($"No task matches '{filters}'.");
        return selected;
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    private static T Read<T>(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions)
                ?? throw new EvalException($"{path} is empty.");
        }
        catch (JsonException exception)
        {
            throw new EvalException($"{path} is not valid JSON: {exception.Message}");
        }
    }

    private sealed record SuiteFile(
        string? Name = null,
        string? Language = null,
        List<string>? Fences = null,
        string? Extension = null,
        string? Grader = null,
        string? System = null,
        string? ReplyFormat = null,
        string? RetryFormat = null,
        long? MaxInstructions = null,
        List<string>? GraderCommand = null,
        int? GraderTimeoutSeconds = null);

    private sealed record TaskFile(long? MaxInstructions = null);

    private sealed record ConditionFile(
        string? Name = null,
        string? Description = null,
        List<string>? Context = null,
        int? MaxRounds = null,
        FeedbackKind? Feedback = null);
}

/// <summary>A problem to show the person running the tool, not a bug: a missing file, an unknown name, a refused request.</summary>
public sealed class EvalException(string message) : Exception(message);
