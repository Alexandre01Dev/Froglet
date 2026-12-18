using System.Text;
using System.Text.Json;
using Froglet.Evals;
using Froglet.Evals.Grading;
using Froglet.Evals.Models;
using Froglet.Evals.Repair;

return await Cli.RunAsync(args, Console.Out, Console.Error);

/// <summary>The <c>frog-evals</c> command line.</summary>
internal static class Cli
{
    private const string Usage = """
        frog-evals: how well does a model write Froglet (or another language a grader checks)?

          frog-evals list    [--suite <folder>]
          frog-evals verify  [--suite <folder>]
          frog-evals prompt  --task <id> --condition <name> [--suite <folder>]
          frog-evals run     --model <name|profile.json> [--suite <folder>] [--conditions a,b] [--tasks x,y]
                             [--trials N] [--parallel N] [--out <folder>] [--allow-unsandboxed]
          frog-evals report  --out <folder>
          frog-evals compare --a <run folder> --b <run folder>
          frog-evals repair  --run <run folder> [--suite <folder>] [--rules <file.json>] [--out <folder>] [--parallel N]

        list     the tasks and the conditions of a suite
        verify   checks the suite with no model: every reference solution passes, and none passes another task
        prompt   prints exactly what a model reads for one task under one condition
        run      asks the model, grades its answers, writes results.jsonl, summary.md and summary.json
        report   writes the summary again from a results.jsonl
        compare  puts two runs side by side (say Froglet and Python), on the task ids both hold
        repair   replays a stored run through the repair box, with no model: each first answer, fixed by the rules
                 of Repair/froglet-rules.json where the grader reports a known mistake, graded again; writes
                 repair.md, repair.jsonl and the changed answers to <run folder>-repair (or --out), never into the run

        --suite      default: the froglet-core suite that ships with the tool
        --model      'reference' answers with the reference solutions (a dry run); otherwise a profile: a .json
                     path, or a name looked up in ./models and then among the tool's own (Models/)
        --out        default: a new folder under .frog-evals/ in the current folder
        --trials     attempts per task and condition (default 1); more trials narrow the range a pass rate stands for
        --allow-unsandboxed
                     run a real model on a suite graded by a command (such as python-core): its code then runs with
                     your rights, outside any sandbox; use a VM or a container
        """;

    public static async Task<int> RunAsync(string[] arguments, TextWriter output, TextWriter errors)
    {
        try
        {
            if (arguments.Length == 0 || arguments[0] is "help" or "--help" or "-h")
            {
                output.WriteLine(Usage);
                return 0;
            }
            Options options = Options.Parse(arguments.Skip(1));
            return arguments[0] switch
            {
                "list" => List(options, output),
                "verify" => Verify(options, output),
                "prompt" => Prompt(options, output),
                "run" => await RunCommandAsync(options, output),
                "report" => Report(options, output),
                "compare" => Compare(options, output),
                "repair" => RepairCommand(options, output),
                _ => throw new EvalException($"Unknown command '{arguments[0]}'. Run frog-evals help."),
            };
        }
        catch (EvalException exception)
        {
            errors.WriteLine("frog-evals: " + exception.Message);
            return 2;
        }
    }

    private static string ToolFolder(string name) => Path.Combine(AppContext.BaseDirectory, name);

    private static EvalSuite Suite(Options options) =>
        EvalSuite.Load(options.Value("suite") ?? Path.Combine(ToolFolder("suites"), "froglet-core"));

    private static IGrader Grader(EvalSuite suite) => suite.Settings.Grader switch
    {
        "froglet" => new FrogletGrader(),
        "command" => new CommandGrader(suite.Directory, suite.Settings),
        _ => throw new EvalException($"Suite '{suite.Settings.Name}': unknown grader '{suite.Settings.Grader}' (this build has: froglet, command)."),
    };

    private static int List(Options options, TextWriter output)
    {
        EvalSuite suite = Suite(options);
        output.WriteLine($"Suite {suite.Settings.Name} ({suite.Settings.Language}), {suite.Directory}");
        output.WriteLine($"\n{suite.Tasks.Count} tasks:");
        foreach (EvalTask task in suite.Tasks)
            output.WriteLine($"  {task.Id,-34} {FirstLine(task.Prompt)}");
        output.WriteLine($"\n{suite.Conditions.Count} conditions:");
        foreach (EvalCondition condition in suite.Conditions)
            output.WriteLine($"  {condition.Name,-22} rounds {condition.MaxRounds}  {condition.Description}");
        return 0;
    }

    private static int Verify(Options options, TextWriter output)
    {
        EvalSuite suite = Suite(options);
        IReadOnlyList<string> problems = SuiteVerification.Problems(suite, Grader(suite));
        foreach (string problem in problems)
            output.WriteLine("  " + problem);
        output.WriteLine(problems.Count == 0
            ? $"{suite.Settings.Name}: {suite.Tasks.Count} tasks verified, {suite.Conditions.Count} conditions."
            : $"{suite.Settings.Name}: {problems.Count} problem(s).");
        return problems.Count == 0 ? 0 : 1;
    }

    private static int Prompt(Options options, TextWriter output)
    {
        EvalSuite suite = Suite(options);
        EvalTask task = suite.SelectTasks(options.Required("task"))[0];
        EvalCondition condition = suite.SelectConditions(options.Required("condition"))[0];
        EvalRunner runner = new(suite, Grader(suite), ScriptedClient.Reference(suite));
        output.WriteLine("---- system ----");
        output.WriteLine(runner.SystemPrompt(condition));
        output.WriteLine("\n---- user ----");
        output.WriteLine(runner.FirstMessage(task));
        return 0;
    }

    private static async Task<int> RunCommandAsync(Options options, TextWriter output)
    {
        EvalSuite suite = Suite(options);
        IGrader grader = Grader(suite);
        string modelName = options.Required("model");
        ModelProfile? profile = modelName == ModelClients.ReferenceName
            ? null
            : ModelProfile.Find(modelName, [Path.Combine(Environment.CurrentDirectory, "models"), ToolFolder("Models")]);
        if (suite.Settings.Grader != "froglet" && profile is not null && profile.Kind != "scripted" && !options.Switch("allow-unsandboxed"))
        {
            throw new EvalException(
                $"Suite '{suite.Settings.Name}' is graded by a command ({suite.Settings.Grader}): the code model '{profile.Name}' writes would run " +
                "with your rights, with no sandbox (the froglet grader runs code on Froglet's VM with no file, network or native access). " +
                "Run it in a VM or a container, then pass --allow-unsandboxed.");
        }
        IModelClient model = profile is null ? ScriptedClient.Reference(suite) : ModelClients.Create(profile);

        IReadOnlyList<EvalTask> tasks = suite.SelectTasks(options.Value("tasks"));
        IReadOnlyList<EvalCondition> conditions = suite.SelectConditions(options.Value("conditions"));
        int trials = options.Integer("trials", 1);
        string outputDirectory = Path.GetFullPath(options.Value("out")
            ?? Path.Combine(".frog-evals", $"{suite.Settings.Name}-{model.Name}-{DateTime.Now:yyyyMMdd-HHmmss}"));

        IReadOnlyList<string> problems = SuiteVerification.Problems(suite, grader);
        if (problems.Count > 0)
            throw new EvalException($"The suite does not verify ({problems[0]}); run frog-evals verify.");

        int total = tasks.Count * conditions.Count * trials;
        output.WriteLine($"{model.Name}: {tasks.Count} tasks × {conditions.Count} conditions × {trials} trial(s) = {total} attempts → {outputDirectory}");
        int finished = 0;
        EvalRunner runner = new(suite, grader, model)
        {
            Progress = attempt =>
            {
                string result = attempt.Error is not null ? "no answer: " + attempt.Error
                    : attempt.SolvedAtRound is { } round ? $"solved at round {round}"
                    : $"not solved ({attempt.Rounds[^1].Outcome})";
                output.WriteLine($"  [{++finished}] {attempt.Condition} / {attempt.Task} #{attempt.Trial}: {result}");
            },
        };

        using CancellationTokenSource stop = new();
        ConsoleCancelEventHandler onCancel = (_, pressed) =>
        {
            pressed.Cancel = true;
            stop.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        IReadOnlyList<AttemptRecord> attempts;
        try
        {
            attempts = await runner.RunAsync(tasks, conditions, new RunOptions(trials, options.Integer("parallel", 1), outputDirectory), stop.Token);
        }
        catch (OperationCanceledException)
        {
            output.WriteLine($"Stopped. Run the same command with --out \"{outputDirectory}\" to resume.");
            return 130;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }

        WriteSummary(outputDirectory, attempts, output);
        return 0;
    }

    private static int Report(Options options, TextWriter output)
    {
        string outputDirectory = Path.GetFullPath(options.Required("out"));
        string results = Path.Combine(outputDirectory, EvalRunner.ResultsFileName);
        if (!File.Exists(results))
            throw new EvalException($"No {EvalRunner.ResultsFileName} in '{outputDirectory}'.");
        WriteSummary(outputDirectory, EvalRunner.ReadResults(results), output);
        return 0;
    }

    private static int Compare(Options options, TextWriter output)
    {
        IReadOnlyList<AttemptRecord> Results(string name)
        {
            string folder = Path.GetFullPath(options.Required(name));
            string results = Path.Combine(folder, EvalRunner.ResultsFileName);
            return File.Exists(results)
                ? EvalRunner.ReadResults(results)
                : throw new EvalException($"No {EvalRunner.ResultsFileName} in '{folder}'.");
        }
        output.Write(EvalReport.CompareMarkdown(Results("a"), Results("b")));
        return 0;
    }

    private static int RepairCommand(Options options, TextWriter output)
    {
        string run = Path.GetFullPath(options.Required("run"));
        EvalSuite suite = Suite(options);
        if (suite.Settings.Grader != "froglet")
            throw new EvalException($"Suite '{suite.Settings.Name}' is graded by '{suite.Settings.Grader}'; the repair box needs the froglet grader, which says where each error is.");
        RepairRuleSet rules = RepairRuleSet.Load(options.Value("rules") ?? RepairRuleSet.DefaultPath);
        string target = Path.GetFullPath(options.Value("out") ?? RepairReplay.DefaultOutput(run));
        string resolvedRun = Path.TrimEndingDirectorySeparator(run);
        if (string.Equals(Path.TrimEndingDirectorySeparator(target), resolvedRun, StringComparison.Ordinal)
            || target.StartsWith(resolvedRun + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new EvalException($"--out '{target}' is inside the run: the replay never writes into the run it reads.");
        }

        IReadOnlyList<RepairedAttempt> attempts = RepairReplay.Replay(run, suite, new FrogletGrader(), new RepairBox(rules), options.Integer("parallel", 4));
        string markdown = RepairReplay.Markdown(run, attempts);
        RepairReplay.Write(target, markdown, attempts, suite.Settings.Extension);
        output.WriteLine(markdown);
        output.WriteLine($"Written: {Path.Combine(target, RepairReplay.SummaryFileName)}");
        return 0;
    }

    private static void WriteSummary(string outputDirectory, IReadOnlyList<AttemptRecord> attempts, TextWriter output)
    {
        EvalSummary summary = EvalReport.Summarize(attempts);
        string markdown = EvalReport.Markdown(summary);
        UTF8Encoding utf8 = new(encoderShouldEmitUTF8Identifier: false);
        File.WriteAllText(Path.Combine(outputDirectory, "summary.md"), markdown, utf8);
        File.WriteAllText(Path.Combine(outputDirectory, "summary.json"),
            JsonSerializer.Serialize(summary, new JsonSerializerOptions(EvalRunner.JsonOptions) { WriteIndented = true }) + "\n", utf8);
        output.WriteLine();
        output.WriteLine(markdown);
        output.WriteLine($"Written: {Path.Combine(outputDirectory, "summary.md")}");
    }

    private static string FirstLine(string text)
    {
        string line = text.Split('\n')[0].Trim();
        return line.Length <= 80 ? line : line[..79] + "…";
    }

    /// <summary><c>--name value</c> pairs.</summary>
    private sealed class Options
    {
        /// <summary>Options written alone, without a value.</summary>
        private static readonly HashSet<string> Switches = new(StringComparer.Ordinal) { "allow-unsandboxed" };

        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public static Options Parse(IEnumerable<string> arguments)
        {
            Options options = new();
            string? name = null;
            foreach (string argument in arguments)
            {
                if (name is not null)
                {
                    options._values[name] = argument;
                    name = null;
                }
                else if (argument.StartsWith("--", StringComparison.Ordinal) && Switches.Contains(argument[2..]))
                {
                    options._values[argument[2..]] = "true";
                }
                else if (argument.StartsWith("--", StringComparison.Ordinal))
                {
                    name = argument[2..];
                }
                else
                {
                    throw new EvalException($"Unexpected '{argument}': options are written --name value.");
                }
            }
            if (name is not null)
                throw new EvalException($"--{name} needs a value.");
            return options;
        }

        public string? Value(string name) => _values.GetValueOrDefault(name);

        public bool Switch(string name) => _values.ContainsKey(name);

        public string Required(string name) => Value(name) ?? throw new EvalException($"--{name} is required.");

        public int Integer(string name, int fallback) => Value(name) is not { } text
            ? fallback
            : int.TryParse(text, out int value) && value >= 1
                ? value
                : throw new EvalException($"--{name} must be a whole number of at least 1.");
    }
}
