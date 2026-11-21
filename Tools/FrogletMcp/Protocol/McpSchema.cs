using System.Text.Json;
using System.Text.Json.Nodes;

namespace Froglet.LanguageServer.Mcp.Protocol;

/// <summary>
/// Builds and checks the small subset of JSON Schema the tools use: an object of typed properties.
/// </summary>
/// <remarks>
/// Arguments are checked before a tool runs so a model that misspells a name or passes a string for a
/// number reads one precise sentence and corrects itself, instead of a tool failing somewhere inside.
/// MCP (2025-11-25) wants such input errors reported as tool errors, not protocol errors.
/// </remarks>
public static class McpSchema
{
    public static JsonObject Object(JsonObject properties, params string[] required)
    {
        JsonObject schema = new()
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["additionalProperties"] = false,
        };
        if (required.Length > 0)
            schema["required"] = new JsonArray(required.Select(name => (JsonNode)JsonValue.Create(name)).ToArray());
        return schema;
    }

    public static JsonObject String(string description) =>
        new() { ["type"] = "string", ["description"] = description };

    public static JsonObject Integer(string description, long? minimum = null, long? maximum = null)
    {
        JsonObject schema = new() { ["type"] = "integer", ["description"] = description };
        if (minimum is not null)
            schema["minimum"] = minimum.Value;
        if (maximum is not null)
            schema["maximum"] = maximum.Value;
        return schema;
    }

    public static JsonObject Boolean(string description) =>
        new() { ["type"] = "boolean", ["description"] = description };

    public static JsonObject StringArray(string description) =>
        new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = description };

    public static JsonObject Array(JsonObject items, string? description = null)
    {
        JsonObject schema = new() { ["type"] = "array", ["items"] = items };
        if (description is not null)
            schema["description"] = description;
        return schema;
    }

    /// <summary>An output object: its properties are listed, required ones named, others allowed.</summary>
    public static JsonObject Result(JsonObject properties, params string[] required)
    {
        JsonObject schema = new() { ["type"] = "object", ["properties"] = properties };
        if (required.Length > 0)
            schema["required"] = new JsonArray(required.Select(name => (JsonNode)JsonValue.Create(name)).ToArray());
        return schema;
    }

    public static JsonObject Typed(string type, string? description = null)
    {
        JsonObject schema = new() { ["type"] = type };
        if (description is not null)
            schema["description"] = description;
        return schema;
    }

    public static JsonObject Nullable(string type, string? description = null)
    {
        JsonObject schema = new() { ["type"] = new JsonArray(type, "null") };
        if (description is not null)
            schema["description"] = description;
        return schema;
    }

    /// <summary>The first problem with <paramref name="arguments"/>, or null when they match the schema.</summary>
    public static string? Validate(JsonObject schema, JsonObject arguments)
    {
        JsonObject properties = schema["properties"] as JsonObject ?? new JsonObject();

        foreach ((string name, JsonNode? _) in arguments)
        {
            if (!properties.ContainsKey(name))
            {
                string expected = properties.Count == 0
                    ? "this tool takes no argument"
                    : "expected: " + string.Join(", ", properties.Select(property => property.Key));
                return $"Unknown argument '{name}' ({expected}).";
            }
        }

        if (schema["required"] is JsonArray required)
        {
            foreach (string? name in required.Select(item => item?.GetValue<string>()))
            {
                if (name is not null && (!arguments.TryGetPropertyValue(name, out JsonNode? value) || value is null))
                    return $"The argument '{name}' is required.";
            }
        }

        foreach ((string name, JsonNode? value) in arguments)
        {
            if (properties[name] is not JsonObject property || value is null)
                continue;
            string? problem = Check(name, property, value);
            if (problem is not null)
                return problem;
        }

        return null;
    }

    private static string? Check(string name, JsonObject property, JsonNode value)
    {
        string? type = property["type"] is JsonValue typeValue && typeValue.TryGetValue(out string? text) ? text : null;
        switch (type)
        {
            case "string":
                if (!IsString(value))
                    return $"The argument '{name}' must be a string.";
                break;
            case "boolean":
                if (value.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
                    return $"The argument '{name}' must be true or false.";
                break;
            case "integer":
            {
                if (value is not JsonValue number || value.GetValueKind() != JsonValueKind.Number ||
                    !number.TryGetValue(out double real) || Math.Floor(real) != real)
                {
                    return $"The argument '{name}' must be an integer.";
                }
                if (Bound(property["minimum"]) is { } minimum && real < minimum)
                    return $"The argument '{name}' must be at least {minimum:0}.";
                if (Bound(property["maximum"]) is { } maximum && real > maximum)
                    return $"The argument '{name}' must be at most {maximum:0}.";
                break;
            }
            case "array":
                if (value is not JsonArray array)
                    return $"The argument '{name}' must be an array.";
                if (property["items"] is JsonObject { } items && items["type"]?.GetValue<string>() == "string" &&
                    array.Any(item => item is null || !IsString(item)))
                {
                    return $"Every item of '{name}' must be a string.";
                }
                break;
        }
        return null;
    }

    /// <summary>
    /// A schema bound as a number. Read through its JSON kind rather than <c>GetValue&lt;double&gt;</c>: a bound
    /// built in C# holds a <c>long</c>, and asking a long-backed value for a double throws.
    /// </summary>
    private static double? Bound(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;
        if (value.TryGetValue(out long integer))
            return integer;
        if (value.TryGetValue(out int small))
            return small;
        if (value.TryGetValue(out double real))
            return real;
        return null;
    }

    private static bool IsString(JsonNode node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String;
}
