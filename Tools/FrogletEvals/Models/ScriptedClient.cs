namespace Froglet.Evals.Models;

/// <summary>A model whose answers are written in advance: for tests, dry runs and replaying a transcript.</summary>
/// <example>
/// <code>
/// // Wrong at first, right once it has been told why.
/// IModelClient model = new ScriptedClient("stubborn", request =>
///     request.Call.Round == 1 ? "```froglet\nprint(2)\n```" : "```froglet\nprint(1)\n```");
/// </code>
/// </example>
public sealed class ScriptedClient(string name, Func<ModelRequest, string> answer) : IModelClient
{
    public string Name => name;

    public Task<ModelReply> CompleteAsync(ModelRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new ModelReply(answer(request), null, null));

    /// <summary>Answers each task with its reference solution, so every attempt passes at the first round.</summary>
    public static ScriptedClient Reference(EvalSuite suite)
    {
        Dictionary<string, EvalTask> tasks = suite.Tasks.ToDictionary(task => task.Id, StringComparer.Ordinal);
        string fence = suite.Settings.Fences.Count > 0 ? suite.Settings.Fences[0] : "";
        return new ScriptedClient(ModelClients.ReferenceName, request =>
            tasks.TryGetValue(request.Call.Task, out EvalTask? task)
                ? $"```{fence}\n{task.Solution.TrimEnd()}\n```"
                : throw new ModelException($"No reference answer for '{request.Call.Task}'."));
    }

    /// <summary>
    /// Reads the answer of round N of a task from <c>&lt;folder&gt;/&lt;task&gt;/N.md</c>; a task with one answer
    /// for every round is <c>&lt;folder&gt;/&lt;task&gt;.md</c>. Past the last numbered file, the last one repeats.
    /// </summary>
    public static ScriptedClient FromFolder(string name, string folder)
    {
        if (!Directory.Exists(folder))
            throw new EvalException($"Model '{name}': the answers folder '{folder}' does not exist.");
        return new ScriptedClient(name, request =>
        {
            string task = request.Call.Task;
            for (int round = request.Call.Round; round >= 1; round--)
            {
                string numbered = Path.Combine(folder, task, $"{round}.md");
                if (File.Exists(numbered))
                    return File.ReadAllText(numbered);
            }
            string single = Path.Combine(folder, task + ".md");
            return File.Exists(single)
                ? File.ReadAllText(single)
                : throw new ModelException($"No scripted answer for '{task}' in {folder}.");
        });
    }
}
