namespace Froglet.Evals;

/// <summary>One turn of the conversation with a model.</summary>
/// <param name="Role"><c>user</c> or <c>assistant</c>.</param>
public sealed record ModelMessage(string Role, string Text);

/// <summary>Which answer is being asked for; a scripted model reads it, a real one ignores it.</summary>
public sealed record EvalCall(string Task, string Condition, int Trial, int Round);

public sealed record ModelRequest(string System, IReadOnlyList<ModelMessage> Messages, EvalCall Call);

/// <param name="InputTokens">What the provider counted, or null when it does not say.</param>
public sealed record ModelReply(string Text, int? InputTokens, int? OutputTokens);

/// <summary>A language model, reduced to what an evaluation needs: a conversation in, a text out.</summary>
/// <example>
/// <code>
/// IModelClient model = new ScriptedClient("fixed", request => "```froglet\nprint(1)\n```");
/// ModelReply reply = await model.CompleteAsync(
///     new ModelRequest("You write Froglet.", [new ModelMessage("user", "Print 1.")], new EvalCall("t", "bare", 1, 1)),
///     CancellationToken.None);
/// </code>
/// </example>
public interface IModelClient
{
    /// <summary>The name results are filed under.</summary>
    string Name { get; }

    Task<ModelReply> CompleteAsync(ModelRequest request, CancellationToken cancellationToken);
}

/// <summary>The model could not answer (refused request, timeout, unreadable reply): recorded, never a pass or a fail.</summary>
public sealed class ModelException(string message) : Exception(message);

public enum GradeOutcome
{
    Passed,

    /// <summary>The reply held nothing to grade.</summary>
    NoCode,
    CompileError,
    RuntimeError,

    /// <summary>The run was stopped by its instruction budget.</summary>
    BudgetExceeded,
    WrongOutput,
}

/// <param name="Codes">The stable codes of what went wrong (<c>FLET1202</c>), for the report's histogram.</param>
/// <param name="Feedback">What to tell the model so it can try again; empty when it passed.</param>
public sealed record GradeResult(GradeOutcome Outcome, IReadOnlyList<string> Codes, string Feedback)
{
    public bool Passed => Outcome == GradeOutcome.Passed;

    /// <summary>
    /// The errors behind <see cref="Codes"/>, with their place, in the order the grader reported them: every compile
    /// error, or the one run-time error. Empty when the grader does not say where (a command grader).
    /// </summary>
    public IReadOnlyList<GradeDiagnostic> Diagnostics { get; init; } = [];
}

/// <summary>One error the grader found.</summary>
/// <param name="Line">The line of the candidate it is reported at, from 1; 0 when it is not in the candidate (the hidden checks) or has no line.</param>
public sealed record GradeDiagnostic(string Code, int Line, string Message);

/// <summary>Decides whether a candidate solves a task. The one part of the harness that knows the language.</summary>
public interface IGrader
{
    /// <summary>A text a condition may put in the system prompt (<c>@key</c>), or null when the grader has none by that name.</summary>
    string? Context(string key);

    /// <param name="explain">Add the explanation of each code to the feedback.</param>
    GradeResult Grade(EvalTask task, string candidate, bool explain);
}
