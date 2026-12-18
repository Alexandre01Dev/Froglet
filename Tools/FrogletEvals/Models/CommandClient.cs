using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Froglet.Evals.Models;

/// <summary>
/// A model reached through a program: a provider's command-line tool, a script, a local runner. The program is
/// started once per request, without a shell; the request reaches it through its arguments and standard input,
/// and its standard output is the reply — the text itself, or JSON the profile says where to read.
/// </summary>
/// <remarks>
/// Placeholders, in <c>command</c> and <c>stdin</c>: <c>{system}</c> and <c>{prompt}</c> (the conversation as plain
/// text), <c>{system_json}</c> and <c>{messages_json}</c> (a JSON string and a JSON array of
/// <c>{"role", "content"}</c>, to build a request body), <c>{model}</c> and <c>{max_tokens}</c>.
/// </remarks>
/// <example>
/// <code>
/// IModelClient model = new CommandClient(new ModelProfile("mine", "command",
///     Command: ["my-llm", "--model", "{model}"], Model: "small", Stdin: "{system}\n\n{prompt}"));
/// </code>
/// </example>
public sealed class CommandClient : IModelClient
{
    private readonly ModelProfile _profile;

    public CommandClient(ModelProfile profile)
    {
        if (profile.Command is not { Count: > 0 })
            throw new EvalException($"Model '{profile.Name}': 'command' is missing.");
        _profile = profile;
    }

    public string Name => _profile.Name;

    public async Task<ModelReply> CompleteAsync(ModelRequest request, CancellationToken cancellationToken)
    {
        ProcessStartInfo start = new(Fill(_profile.Command![0], request))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            WorkingDirectory = _profile.Directory,
        };
        foreach (string argument in _profile.Command.Skip(1))
            start.ArgumentList.Add(Fill(argument, request));

        using Process process = new() { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new ModelException($"'{start.FileName}' could not be started: {exception.Message}");
        }

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_profile.TimeoutSeconds));
        try
        {
            Task<string> output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> errors = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.StandardInput.WriteAsync(Fill(_profile.Stdin ?? "", request).AsMemory(), timeout.Token);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The program ended without reading its input; its exit code and output still tell what happened.
            }
            await process.WaitForExitAsync(timeout.Token);

            string printed = await output;
            if (process.ExitCode != 0)
                throw new ModelException($"'{start.FileName}' exited with code {process.ExitCode}: {Excerpt((await errors).Trim())}");
            return Read(printed, _profile);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ModelException($"'{start.FileName}' did not answer in {_profile.TimeoutSeconds} s.");
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
    }

    private string Fill(string template, ModelRequest request)
    {
        if (!template.Contains('{'))
            return template;
        StringBuilder prompt = new();
        if (request.Messages.Count == 1)
        {
            prompt.Append(request.Messages[0].Text);
        }
        else
        {
            foreach (ModelMessage message in request.Messages)
                prompt.Append(message.Role == "assistant" ? "Assistant:\n" : "User:\n").Append(message.Text).Append("\n\n");
        }
        string Guard(string text) =>
            _profile.LeadingAtEscape is { } escape && text.StartsWith('@') ? escape + text[1..] : text;
        JsonArray messages = new(request.Messages
            .Select(message => (JsonNode)new JsonObject { ["role"] = message.Role, ["content"] = Guard(message.Text) })
            .ToArray());
        // One pass over the template: a value that happens to hold "{prompt}" is not filled in turn.
        return Placeholder.Replace(template, match => match.Groups[1].Value switch
        {
            "system_json" => JsonSerializer.Serialize(Guard(request.System)),
            "messages_json" => messages.ToJsonString(),
            "model" => _profile.Model ?? "",
            "max_tokens" => _profile.MaxOutputTokens.ToString(),
            "system" => request.System,
            _ => prompt.ToString().TrimEnd(),
        });
    }

    private static readonly System.Text.RegularExpressions.Regex Placeholder =
        new(@"\{(system_json|messages_json|model|max_tokens|system|prompt)\}", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The reply in what the program printed: the text itself, or the fields the profile points at.</summary>
    internal static ModelReply Read(string printed, ModelProfile profile)
    {
        if (profile.Reply is null)
            return new ModelReply(printed, null, null);
        try
        {
            JsonNode? root = JsonNode.Parse(printed);
            // A program may exit with code 0 and say in its JSON that it failed (a usage limit): never an answer to grade.
            if (profile.ErrorFlag is { } flag && At(root, flag) is JsonValue failed && failed.TryGetValue(out bool isError) && isError)
                throw new ModelException($"The program reported an error: {Excerpt(At(root, profile.Reply)?.ToString() ?? printed)}");
            string text = At(root, profile.Reply)?.GetValue<string>()
                ?? throw new ModelException($"Nothing at '{profile.Reply}' in what the program printed: {Excerpt(printed)}");
            return new ModelReply(text, Sum(root, profile.InputTokens), Sum(root, profile.OutputTokens));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            throw new ModelException($"The program did not print the expected JSON ({exception.Message}): {Excerpt(printed)}");
        }
    }

    /// <summary>Follows a dotted path (<c>usage.input_tokens</c>, <c>content.0.text</c>) into a JSON document.</summary>
    internal static JsonNode? At(JsonNode? node, string path)
    {
        foreach (string part in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            node = node switch
            {
                JsonObject found => found[part],
                JsonArray list when int.TryParse(part, out int index) && index >= 0 && index < list.Count => list[index],
                _ => null,
            };
            if (node is null)
                return null;
        }
        return node;
    }

    /// <summary>
    /// The counters at <paramref name="paths"/>, added up: one dotted path, or several joined by <c>+</c> for a
    /// program that counts cached tokens apart. Null when none of them is there.
    /// </summary>
    internal static int? Sum(JsonNode? root, string? paths)
    {
        if (paths is null)
            return null;
        int? total = null;
        foreach (string path in paths.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (At(root, path) is { } counter)
                total = (total ?? 0) + counter.GetValue<int>();
        }
        return total;
    }

    private static string Excerpt(string text) => text.Length <= 300 ? text : text[..300] + "…";
}
