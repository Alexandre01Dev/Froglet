using System.Text.Json.Nodes;
using Froglet.LanguageServer.Mcp.Engine;
using Froglet.LanguageServer.Mcp.Explain;
using Froglet.LanguageServer.Mcp.Protocol;

namespace Froglet.LanguageServer.Mcp.Toolset;

/// <summary>The Froglet tools, each one a thin layer over the language server's engine or the VM.</summary>
/// <remarks>
/// Only frog_test and frog_verify_snippet run code, and only on the VM: under an instruction budget, with the standard
/// library (which prints to a captured buffer and touches no file, network or process), and without native libraries
/// unless <paramref name="allowNativeLibraries"/> (frog_test only). The other tools compile and read; none starts a
/// process, loads an assembly or reaches the network. Docs/froglet/security.md has the whole audit.
/// </remarks>
internal sealed partial class FrogletToolset(
    FrogletWorkspace workspace,
    IFrogletExplanationSource explanations,
    bool allowNativeLibraries = false)
{
    /// <summary>The most diagnostics one answer carries unless the caller asks for fewer or more.</summary>
    private const int DefaultDiagnosticLimit = 200;

    /// <summary>The most source files one call visits.</summary>
    private const int FileLimit = 5000;

    private const string PositionNote =
        "Lines and columns are 1-based; columns count UTF-16 code units, as editors do.";

    public IReadOnlyList<McpToolDefinition> All() =>
    [
        CheckTool(),
        ExplainTool(),
        FixTool(),
        DefinitionTool(),
        ReferencesTool(),
        HoverTool(),
        TestTool(),
        VerifySnippetTool(),
    ];

    // ───────────────────────────── shared schemas ─────────────────────────────

    private static JsonObject LocationProperties(bool lineText = true)
    {
        JsonObject properties = new()
        {
            ["file"] = McpSchema.Typed("string", "Absolute path of the file."),
            ["line"] = McpSchema.Typed("integer"),
            ["column"] = McpSchema.Typed("integer"),
            ["endLine"] = McpSchema.Typed("integer"),
            ["endColumn"] = McpSchema.Typed("integer"),
        };
        if (lineText)
            properties["lineText"] = McpSchema.Typed("string", "The text of the first line, for context.");
        return properties;
    }

    private static JsonObject LocationSchema() =>
        McpSchema.Result(LocationProperties(), "file", "line", "column", "endLine", "endColumn");

    private static JsonObject EditSchema()
    {
        JsonObject properties = LocationProperties(lineText: false);
        properties["newText"] = McpSchema.Typed("string");
        return McpSchema.Result(properties, "file", "line", "column", "endLine", "endColumn", "newText");
    }

    private static JsonObject DiagnosticSchema()
    {
        JsonObject properties = new()
        {
            ["code"] = McpSchema.Typed("string", "Stable code such as FLET1202; frog_explain explains it."),
            ["severity"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("error", "warning", "information", "hint") },
            ["message"] = McpSchema.Typed("string"),
            ["help"] = McpSchema.Typed("string"),
            ["notes"] = McpSchema.Array(McpSchema.Typed("string")),
            ["fixes"] = McpSchema.Array(McpSchema.Result(new JsonObject
            {
                ["title"] = McpSchema.Typed("string"),
                ["edits"] = McpSchema.Array(EditSchema()),
            }, "title", "edits"), "Mechanical fixes; frog_fix applies the first of each."),
        };
        foreach ((string name, JsonNode? schema) in LocationProperties())
            properties[name] = schema!.DeepClone();
        return McpSchema.Result(properties, "code", "severity", "message", "file", "line", "column", "endLine", "endColumn");
    }

    private static JsonObject RuntimeErrorSchema() => McpSchema.Result(new JsonObject
    {
        ["code"] = McpSchema.Typed("string"),
        ["message"] = McpSchema.Typed("string"),
        ["file"] = McpSchema.Typed("string"),
        ["line"] = McpSchema.Typed("integer"),
        ["column"] = McpSchema.Typed("integer"),
    }, "code", "message");

    private static JsonArray Strings(IEnumerable<string> values) =>
        new(values.Select(value => (JsonNode)JsonValue.Create(value)).ToArray());

    private static string Plural(int count, string singular, string plural) =>
        $"{count} {(count == 1 ? singular : plural)}";
}
