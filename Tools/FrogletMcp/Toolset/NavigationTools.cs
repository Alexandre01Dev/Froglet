using System.Text.Json.Nodes;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Mcp.Engine;
using Froglet.LanguageServer.Mcp.Protocol;
using Froglet.LanguageServer.Workspace;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Mcp.Toolset;

internal sealed partial class FrogletToolset
{
    private const int ReferenceLimit = 1000;

    private static JsonObject PositionArguments(string purpose) => McpSchema.Object(new JsonObject
    {
        ["file"] = McpSchema.String("The .flet file, absolute or relative to the server's folder."),
        ["line"] = McpSchema.Integer("1-based line of the symbol.", 1),
        ["column"] = McpSchema.Integer("1-based column of any character of the symbol.", 1),
        ["source"] = McpSchema.String($"Unsaved content of 'file', used instead of the disk to {purpose}."),
    }, "file", "line", "column");

    /// <summary>The snapshot, tree and offset a position names, with the buffer lent while the call lasts.</summary>
    private sealed record PositionContext(
        TextDocumentState Document,
        SyntaxTree Tree,
        int Offset,
        SyntaxToken? Identifier,
        Locations Locations,
        IDisposable Loan) : IDisposable
    {
        public void Dispose() => Loan.Dispose();
    }

    private PositionContext Resolve(McpArguments arguments)
    {
        string? source = arguments.String("source");
        string file = source is null
            ? workspace.ResolveSourceFile(arguments.RequiredString("file"))
            : workspace.Resolve(arguments.RequiredString("file"));
        TextDocumentState document = workspace.Snapshot(file, source);
        int offset = FrogletWorkspace.Offset(document.Text, arguments.Integer("line")!.Value, arguments.Integer("column")!.Value);
        SyntaxTree tree = workspace.Parse(document);
        IDisposable loan = workspace.Lend(document, unsaved: source is not null);
        Locations locations = new(workspace);
        locations.Remember(file, document.Text);
        return new PositionContext(document, tree, offset, SyntaxNavigator.IdentifierAt(tree.Root, offset), locations, loan);
    }

    private JsonObject Hit(Locations locations, string file, TextSpan span) => locations.Place(new JsonObject(), file, span);

    // ───────────────────────────── frog_definition ─────────────────────────────

    private McpToolDefinition DefinitionTool() => new(
        "frog_definition",
        "Go to a Froglet definition",
        "Finds where the symbol at a position is declared: in the same file first (a local shadows a project " +
        "name), then anywhere in the project. A standard-library or engine symbol has no source; its " +
        "signature is returned instead. " + PositionNote,
        PositionArguments("resolve the symbol"),
        McpSchema.Result(new JsonObject
        {
            ["found"] = McpSchema.Typed("boolean"),
            ["symbol"] = McpSchema.Nullable("string"),
            ["definitions"] = McpSchema.Array(LocationSchema()),
            ["library"] = McpSchema.Result(new JsonObject
            {
                ["signature"] = McpSchema.Typed("string"),
                ["documentation"] = McpSchema.Typed("string"),
            }, "signature"),
        }, "found", "symbol", "definitions"),
        new McpToolAnnotations(ReadOnly: true),
        Definition);

    private async Task<JsonObject> Definition(McpToolCall call)
    {
        using IDisposable turn = await workspace.EnterAsync(call.CancellationToken);
        using PositionContext context = Resolve(call.Arguments);

        List<JsonObject> definitions = [];
        TextSpan? local = workspace.Features.Definition(context.Tree, context.Offset);
        if (local is not null)
        {
            definitions.Add(Hit(context.Locations, context.Document.FilePath, local.Value));
        }
        else if (context.Identifier is not null)
        {
            foreach (WorkspaceHit hit in workspace.Index.FindDeclarations(context.Document.FilePath, context.Identifier.Text))
                definitions.Add(Hit(context.Locations, hit.FilePath, hit.Span));
        }

        JsonObject result = new()
        {
            ["found"] = definitions.Count > 0,
            ["symbol"] = context.Identifier?.Text,
            ["definitions"] = new JsonArray(definitions.Select(json => (JsonNode)json).ToArray()),
        };
        if (definitions.Count == 0 &&
            workspace.Features.Hover(context.Tree, context.Offset, workspace.Analyzer.LibraryFor(context.Document.FilePath)) is { } info)
        {
            JsonObject library = new() { ["signature"] = info.Signature };
            if (!string.IsNullOrWhiteSpace(info.Documentation))
                library["documentation"] = info.Documentation;
            result["library"] = library;
            result["found"] = true;
        }
        return result;
    }

    // ───────────────────────────── frog_references ─────────────────────────────

    private McpToolDefinition ReferencesTool() => new(
        "frog_references",
        "Find Froglet references",
        "Lists every occurrence of the symbol at a position across its project (the folder of its " +
        "froglet.fletproj), declarations included unless 'includeDeclaration' is false. Matches are by name, " +
        "as the editors' rename does. " + PositionNote,
        McpSchema.Object(new JsonObject
        {
            ["file"] = McpSchema.String("The .flet file, absolute or relative to the server's folder."),
            ["line"] = McpSchema.Integer("1-based line of the symbol.", 1),
            ["column"] = McpSchema.Integer("1-based column of any character of the symbol.", 1),
            ["includeDeclaration"] = McpSchema.Boolean("Include the declarations themselves (default true)."),
            ["source"] = McpSchema.String("Unsaved content of 'file', used instead of the disk."),
        }, "file", "line", "column"),
        McpSchema.Result(new JsonObject
        {
            ["symbol"] = McpSchema.Nullable("string"),
            ["count"] = McpSchema.Typed("integer"),
            ["references"] = McpSchema.Array(LocationSchema()),
            ["truncated"] = McpSchema.Typed("boolean"),
        }, "symbol", "count", "references", "truncated"),
        new McpToolAnnotations(ReadOnly: true),
        References);

    private async Task<JsonObject> References(McpToolCall call)
    {
        using IDisposable turn = await workspace.EnterAsync(call.CancellationToken);
        using PositionContext context = Resolve(call.Arguments);
        if (context.Identifier is null)
        {
            return new JsonObject
            {
                ["symbol"] = null,
                ["count"] = 0,
                ["references"] = new JsonArray(),
                ["truncated"] = false,
            };
        }

        string name = context.Identifier.Text;
        IReadOnlyList<WorkspaceHit> hits = workspace.Index.FindReferences(context.Document.FilePath, name);
        if (!call.Arguments.Boolean("includeDeclaration", fallback: true))
        {
            HashSet<(string, int)> declarations = workspace.Index.FindDeclarations(context.Document.FilePath, name)
                .Select(hit => (hit.FilePath, hit.Span.Start))
                .ToHashSet();
            hits = hits.Where(hit => !declarations.Contains((hit.FilePath, hit.Span.Start))).ToArray();
        }

        List<WorkspaceHit> ordered = hits
            .OrderBy(hit => hit.FilePath, StringComparer.Ordinal)
            .ThenBy(hit => hit.Span.Start)
            .ToList();
        return new JsonObject
        {
            ["symbol"] = name,
            ["count"] = ordered.Count,
            ["references"] = new JsonArray(ordered.Take(ReferenceLimit)
                .Select(hit => (JsonNode)Hit(context.Locations, hit.FilePath, hit.Span)).ToArray()),
            ["truncated"] = ordered.Count > ReferenceLimit,
        };
    }

    // ───────────────────────────── frog_hover ─────────────────────────────

    private McpToolDefinition HoverTool() => new(
        "frog_hover",
        "Describe a Froglet symbol",
        "Returns what an editor shows on hover for the symbol at a position: its signature or declared type " +
        "and its documentation, for project code, the standard library and engine modules alike. " + PositionNote,
        PositionArguments("describe the symbol"),
        McpSchema.Result(new JsonObject
        {
            ["found"] = McpSchema.Typed("boolean"),
            ["symbol"] = McpSchema.Nullable("string"),
            ["signature"] = McpSchema.Typed("string"),
            ["documentation"] = McpSchema.Typed("string"),
            ["range"] = LocationSchema(),
        }, "found", "symbol"),
        new McpToolAnnotations(ReadOnly: true),
        Hover);

    private async Task<JsonObject> Hover(McpToolCall call)
    {
        using IDisposable turn = await workspace.EnterAsync(call.CancellationToken);
        using PositionContext context = Resolve(call.Arguments);
        HoverInfo? info = workspace.Features.Hover(
            context.Tree, context.Offset, workspace.Analyzer.LibraryFor(context.Document.FilePath));

        JsonObject result = new()
        {
            ["found"] = info is not null,
            ["symbol"] = context.Identifier?.Text,
        };
        if (info is null)
            return result;
        result["signature"] = info.Signature;
        if (!string.IsNullOrWhiteSpace(info.Documentation))
            result["documentation"] = info.Documentation;
        result["range"] = Hit(context.Locations, context.Document.FilePath, info.Span);
        return result;
    }
}
