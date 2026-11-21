using System.Text.Json.Nodes;

namespace Froglet.LanguageServer.Mcp.Protocol;

/// <summary>The behaviour hints MCP lets a tool declare (<c>ToolAnnotations</c>).</summary>
/// <remarks>Hints only: a client must not trust them for security decisions, and the spec says so.</remarks>
public sealed record McpToolAnnotations(
    bool ReadOnly,
    bool Destructive = false,
    bool Idempotent = true,
    bool OpenWorld = false);

/// <summary>One tool the server offers: what <c>tools/list</c> describes and <c>tools/call</c> runs.</summary>
public sealed class McpToolDefinition
{
    public McpToolDefinition(
        string name,
        string title,
        string description,
        JsonObject inputSchema,
        JsonObject? outputSchema,
        McpToolAnnotations annotations,
        Func<McpToolCall, Task<JsonObject>> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Title = title;
        Description = description;
        InputSchema = inputSchema;
        OutputSchema = outputSchema;
        Annotations = annotations;
        Handler = handler;
    }

    /// <summary>The name the model calls, such as <c>frog_check</c>.</summary>
    public string Name { get; }

    /// <summary>A short name for people.</summary>
    public string Title { get; }

    /// <summary>What the tool does, written for a model choosing between tools.</summary>
    public string Description { get; }

    /// <summary>A JSON Schema (2020-12) object describing the arguments.</summary>
    public JsonObject InputSchema { get; }

    /// <summary>A JSON Schema describing <c>structuredContent</c>; null when the tool declares none.</summary>
    public JsonObject? OutputSchema { get; }

    public McpToolAnnotations Annotations { get; }

    /// <summary>
    /// Runs the tool and returns its structured result. Throwing <see cref="McpToolException"/> reports a
    /// tool error the model can read and act on (<c>isError: true</c>), not a protocol error.
    /// </summary>
    public Func<McpToolCall, Task<JsonObject>> Handler { get; }

    /// <summary>The <c>Tool</c> object of <c>tools/list</c>.</summary>
    public JsonObject Describe()
    {
        JsonObject tool = new()
        {
            ["name"] = Name,
            ["title"] = Title,
            ["description"] = Description,
            ["inputSchema"] = InputSchema.DeepClone(),
            ["annotations"] = new JsonObject
            {
                ["title"] = Title,
                ["readOnlyHint"] = Annotations.ReadOnly,
                ["destructiveHint"] = Annotations.Destructive,
                ["idempotentHint"] = Annotations.Idempotent,
                ["openWorldHint"] = Annotations.OpenWorld,
            },
        };
        if (OutputSchema is not null)
            tool["outputSchema"] = OutputSchema.DeepClone();
        return tool;
    }
}

/// <summary>One <c>tools/call</c> in progress.</summary>
public sealed class McpToolCall
{
    private readonly Func<double, double?, string?, Task> _reportProgress;

    internal McpToolCall(
        string toolName,
        JsonObject arguments,
        CancellationToken cancellationToken,
        Func<double, double?, string?, Task> reportProgress)
    {
        ToolName = toolName;
        Arguments = new McpArguments(toolName, arguments);
        CancellationToken = cancellationToken;
        _reportProgress = reportProgress;
    }

    public string ToolName { get; }

    /// <summary>The arguments, already checked against the tool's input schema.</summary>
    public McpArguments Arguments { get; }

    /// <summary>Signalled when the client sends <c>notifications/cancelled</c> for this call, or the server stops.</summary>
    public CancellationToken CancellationToken { get; }

    /// <summary>
    /// Sends <c>notifications/progress</c> when the client asked for progress (a <c>progressToken</c>);
    /// does nothing otherwise. <paramref name="progress"/> must grow from one call to the next.
    /// </summary>
    public Task ReportProgressAsync(double progress, double? total = null, string? message = null) =>
        _reportProgress(progress, total, message);
}

/// <summary>A failure the model should read: reported as a tool result with <c>isError: true</c>.</summary>
public sealed class McpToolException(string message) : Exception(message);

/// <summary>Typed access to the arguments of a call.</summary>
public sealed class McpArguments(string toolName, JsonObject values)
{
    public JsonObject Values { get; } = values;

    public bool Has(string name) => Values.TryGetPropertyValue(name, out JsonNode? node) && node is not null;

    public string? String(string name) =>
        Values.TryGetPropertyValue(name, out JsonNode? node) && node is JsonValue value && value.TryGetValue(out string? text)
            ? text
            : null;

    public string RequiredString(string name) =>
        String(name) is { Length: > 0 } text
            ? text
            : throw new McpToolException($"{toolName}: the argument '{name}' is required and must be a non-empty string.");

    public long? Integer(string name)
    {
        if (!Values.TryGetPropertyValue(name, out JsonNode? node) || node is not JsonValue value)
            return null;
        if (value.TryGetValue(out long integer))
            return integer;
        if (value.TryGetValue(out double number) && Math.Floor(number) == number && Math.Abs(number) < 9.0e18)
            return (long)number;
        return null;
    }

    public bool Boolean(string name, bool fallback = false) =>
        Values.TryGetPropertyValue(name, out JsonNode? node) && node is JsonValue value && value.TryGetValue(out bool flag)
            ? flag
            : fallback;

    public IReadOnlyList<string> Strings(string name) =>
        Values.TryGetPropertyValue(name, out JsonNode? node) && node is JsonArray array
            ? array.OfType<JsonValue>().Select(item => item.TryGetValue(out string? text) ? text : null)
                .Where(text => text is not null).Select(text => text!).ToArray()
            : [];
}
