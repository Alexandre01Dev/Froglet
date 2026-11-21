using System.Text.Json.Nodes;
using Froglet.LanguageServer.Mcp.Explain;
using Froglet.LanguageServer.Mcp.Protocol;

namespace Froglet.LanguageServer.Mcp.Toolset;

internal sealed partial class FrogletToolset
{
    private McpToolDefinition ExplainTool() => new(
        "frog_explain",
        "Explain a Froglet diagnostic code",
        "Explains a diagnostic code such as FLET1202: what causes it, how to fix it, and — for the common codes — " +
        "a complete failing program with the same program fixed, both verified against the compiler. Also " +
        "quotes the language specification's paragraphs that cite the code. Accepts FLET1202, flet1202 or 1202.",
        McpSchema.Object(new JsonObject
        {
            ["code"] = McpSchema.String("The diagnostic code, for example FLET1202."),
        }, "code"),
        McpSchema.Result(new JsonObject
        {
            ["code"] = McpSchema.Typed("string"),
            ["known"] = McpSchema.Typed("boolean", "False when Froglet never reports this code."),
            ["cause"] = McpSchema.Typed("string"),
            ["help"] = McpSchema.Typed("string"),
            ["failingExample"] = McpSchema.Typed("string"),
            ["fixedExample"] = McpSchema.Typed("string"),
            ["specification"] = McpSchema.Array(McpSchema.Result(new JsonObject
            {
                ["section"] = McpSchema.Typed("string"),
                ["text"] = McpSchema.Typed("string"),
            }, "section", "text")),
            ["source"] = McpSchema.Typed("string", "Where the explanation comes from."),
            ["suggestions"] = McpSchema.Array(McpSchema.Typed("string"), "Known codes close to an unknown one."),
        }, "code", "known"),
        new McpToolAnnotations(ReadOnly: true),
        Explain);

    private Task<JsonObject> Explain(McpToolCall call)
    {
        string text = call.Arguments.RequiredString("code");
        string code = CompilerCodeIndex.Normalize(text)
            ?? throw new McpToolException($"'{text}' is not a diagnostic code: codes look like FLET1202.");

        FrogletExplanation? explanation = explanations.Explain(code);
        if (explanation is null)
        {
            IReadOnlyList<string> near = CompilerCodeIndex.Near(code, explanations.KnownCodes);
            JsonObject unknown = new()
            {
                ["code"] = code,
                ["known"] = false,
                ["cause"] = "Froglet never reports this code." +
                            (near.Count > 0 ? " Did you mean " + string.Join(", ", near) + "?" : ""),
            };
            if (near.Count > 0)
                unknown["suggestions"] = Strings(near);
            return Task.FromResult(unknown);
        }

        JsonObject result = new()
        {
            ["code"] = explanation.Code,
            ["known"] = true,
            ["cause"] = explanation.Cause,
        };
        if (explanation.Help is not null)
            result["help"] = explanation.Help;
        if (explanation.FailingExample is not null)
            result["failingExample"] = explanation.FailingExample;
        if (explanation.FixedExample is not null)
            result["fixedExample"] = explanation.FixedExample;
        result["specification"] = new JsonArray(explanation.Specification
            .Select(excerpt => (JsonNode)new JsonObject { ["section"] = excerpt.Section, ["text"] = excerpt.Text })
            .ToArray());
        result["source"] = explanation.Source;
        return Task.FromResult(result);
    }
}
