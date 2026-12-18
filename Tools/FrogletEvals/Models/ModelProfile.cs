using System.Text.Json;

namespace Froglet.Evals.Models;

/// <summary>
/// How to reach one model (<c>Models/&lt;name&gt;.json</c>). A new model or provider is a new file, not new code.
/// </summary>
/// <param name="Kind">
/// <c>openai</c>: an OpenAI-compatible chat endpoint (llama.cpp, Ollama, LM Studio, vLLM…).
/// <c>command</c>: any program that reads a request and prints a reply.
/// <c>scripted</c>: answers read from a folder, for dry runs.
/// </param>
/// <param name="BaseUrl"><c>openai</c>: the URL that ends before <c>/chat/completions</c>.</param>
/// <param name="ApiKeyEnv"><c>openai</c>: the environment variable holding the key; a key is never written in a profile.</param>
/// <param name="Command"><c>command</c>: the program and its arguments; see <see cref="CommandClient"/> for the placeholders.</param>
/// <param name="Stdin"><c>command</c>: what is written to the program's standard input, with the same placeholders.</param>
/// <param name="Reply"><c>command</c>: where the reply's text is in the JSON the program prints; omit when it prints the text itself.</param>
/// <param name="InputTokens">
/// <c>command</c>: where the count of tokens sent is in that JSON; several paths joined by <c>+</c> are added up, for
/// a program that counts cached tokens apart. <paramref name="OutputTokens"/> reads the same way.
/// </param>
/// <param name="ErrorFlag">
/// <c>command</c>: where that JSON says <c>true</c> when the program failed although it exited with code 0 (a usage
/// limit reached); the attempt is then recorded as not answered, and tried again when the run resumes.
/// </param>
/// <param name="Answers"><c>scripted</c>: the folder of answers, relative to the profile.</param>
/// <param name="LeadingAtEscape">
/// <c>command</c>: what replaces a leading <c>@</c> of a text placed in <c>{system_json}</c> or <c>{messages_json}</c>.
/// Set it for a program that reads a string starting with <c>@</c> as a file to send (<c>ant</c> does): the text of
/// round 2 holds the model's own reply, and a reply starting with <c>@path</c> would otherwise upload that file.
/// </param>
public sealed record ModelProfile(
    string Name,
    string Kind,
    string? BaseUrl = null,
    string? Model = null,
    string? ApiKeyEnv = null,
    double? Temperature = null,
    int MaxOutputTokens = 8000,
    int TimeoutSeconds = 600,
    IReadOnlyList<string>? Command = null,
    string? Stdin = null,
    string? Reply = null,
    string? InputTokens = null,
    string? OutputTokens = null,
    string? Answers = null,
    string? LeadingAtEscape = null,
    string? ErrorFlag = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The folder the profile was read from; relative paths in it start there.</summary>
    public string Directory { get; init; } = Environment.CurrentDirectory;

    public static ModelProfile Load(string path)
    {
        path = Path.GetFullPath(path);
        try
        {
            ModelProfile profile = JsonSerializer.Deserialize<ModelProfile>(File.ReadAllText(path), JsonOptions)
                ?? throw new EvalException($"{path} is empty.");
            if (string.IsNullOrWhiteSpace(profile.Name) || string.IsNullOrWhiteSpace(profile.Kind))
                throw new EvalException($"{path}: 'name' and 'kind' are required.");
            return profile with { Directory = Path.GetDirectoryName(path)! };
        }
        catch (JsonException exception)
        {
            throw new EvalException($"{path} is not a valid model profile: {exception.Message}");
        }
    }

    /// <summary>
    /// The profile <paramref name="nameOrPath"/> stands for: a file path, else <c>&lt;name&gt;.json</c> in one of
    /// <paramref name="folders"/>.
    /// </summary>
    public static ModelProfile Find(string nameOrPath, IEnumerable<string> folders)
    {
        if (File.Exists(nameOrPath))
            return Load(nameOrPath);
        List<string> looked = [];
        foreach (string folder in folders)
        {
            string candidate = Path.Combine(folder, nameOrPath + ".json");
            if (File.Exists(candidate))
                return Load(candidate);
            looked.Add(folder);
        }
        throw new EvalException($"No model profile '{nameOrPath}': not a file, and no {nameOrPath}.json in {string.Join(" or ", looked)}.");
    }
}

public static class ModelClients
{
    /// <summary>The built-in model that answers every task with its reference solution: a dry run of the whole pipeline.</summary>
    public const string ReferenceName = "reference";

    public static IModelClient Create(ModelProfile profile) => profile.Kind switch
    {
        "openai" => new OpenAiCompatibleClient(profile),
        "command" => new CommandClient(profile),
        "scripted" => ScriptedClient.FromFolder(profile.Name, Path.Combine(profile.Directory,
            profile.Answers ?? throw new EvalException($"Model '{profile.Name}': a scripted model needs 'answers'."))),
        _ => throw new EvalException($"Model '{profile.Name}': unknown kind '{profile.Kind}' (openai, command or scripted)."),
    };
}
