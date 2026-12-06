using Froglet.ProjectSystem;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Engine;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Mcp.Engine;
using Froglet.LanguageServer.Mcp.Protocol;
using Froglet.LanguageServer.Workspace;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Mcp.Toolset;

/// <remarks>
/// <c>frog_definition</c> and <c>frog_references</c> ask <see cref="SymbolNavigation"/> — the editors' own
/// go-to-definition and find-references — so an agent lands where Ctrl/Cmd-click lands: a native on the
/// declaration line of its <c>.fleti</c> contract, an imported package name in the package's real source.
/// </remarks>
internal sealed partial class FrogletToolset
{
    private const int ReferenceLimit = 1000;

    private const string SourceFileArgument = "The .flet file, absolute or relative to the server's folder.";

    private const string NavigableFileArgument =
        "The .flet file — or a .fleti contract a definition pointed to — absolute or relative to the server's folder.";

    private static JsonObject PositionArguments(string purpose, string fileDescription = SourceFileArgument) => McpSchema.Object(new JsonObject
    {
        ["file"] = McpSchema.String(fileDescription),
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

    /// <summary>A position in a <c>.fleti</c> contract: read-only text, never parsed as Froglet.</summary>
    private sealed record ContractPosition(string FilePath, SourceText Text, int Offset, Locations Locations)
    {
        public string? Word => SymbolNavigation.WordAt(Text.ToString(), Offset);
    }

    /// <summary>The contract a position names, or <see langword="null"/> when 'file' is Froglet source.</summary>
    private ContractPosition? ResolveContract(McpArguments arguments)
    {
        string file = workspace.Resolve(arguments.RequiredString("file"));
        if (!InterfaceFileReader.IsInterfacePath(file))
            return null;

        string content = arguments.String("source")
            ?? (File.Exists(file) ? workspace.ReadText(file) : null)
            ?? throw new McpToolException($"The contract '{file}' does not exist or cannot be read.");
        SourceText text = SourceText.From(content, file);
        int offset = FrogletWorkspace.Offset(text, arguments.Integer("line")!.Value, arguments.Integer("column")!.Value);
        Locations locations = new(workspace);
        locations.Remember(file, text);
        return new ContractPosition(file, text, offset, locations);
    }

    private static JsonObject Hit(Locations locations, string file, TextSpan span) => locations.Place(new JsonObject(), file, span);

    private static JsonObject NativeSchema() => McpSchema.Result(new JsonObject
    {
        ["module"] = McpSchema.Typed("string", "The native module declaring it: std, http, core, a package's or a host's."),
        ["kind"] = new JsonObject
        {
            ["type"] = "string",
            ["enum"] = new JsonArray("module", "function", "type", "member", "constructor", "event"),
        },
        ["name"] = McpSchema.Typed("string", "Its own name: print, List, add, game.update; init for a constructor."),
        ["type"] = McpSchema.Typed("string", "The type declaring a member or constructor."),
    }, "module", "kind", "name");

    private static JsonObject DescribeNative(NativeTarget native)
    {
        JsonObject json = new()
        {
            ["module"] = native.ModuleName,
            ["kind"] = native.Kind switch
            {
                NativeTargetKind.Module => "module",
                NativeTargetKind.Function => "function",
                NativeTargetKind.Type => "type",
                NativeTargetKind.Member => "member",
                NativeTargetKind.Constructor => "constructor",
                _ => "event",
            },
            ["name"] = native.Name,
        };
        if (native.TypeName is not null)
            json["type"] = native.TypeName;
        return json;
    }

    // ───────────────────────────── frog_definition ─────────────────────────────

    private McpToolDefinition DefinitionTool()
    {
        JsonObject definition = LocationSchema();
        JsonObject properties = (JsonObject)definition["properties"]!;
        properties["origin"] = new JsonObject
        {
            ["type"] = "string",
            ["enum"] = new JsonArray("local", "import", "contract", "project"),
            ["description"] = "local: this file; import: the imported module's or installed package's source; " +
                "contract: a native's declaration in its .fleti contract; project: another file declaring that name.",
        };
        properties["native"] = NativeSchema();
        properties["rendered"] = McpSchema.Typed("boolean",
            "True when no contract file declares the native: the server rendered this read-only copy from the " +
            "host under obj/Froglet/language-server. Never edit it; it is regenerated.");

        return new McpToolDefinition(
            "frog_definition",
            "Go to a Froglet definition",
            "Finds where the symbol at a position is declared, in the order an editor's Ctrl/Cmd-click follows: " +
            "a declaration of the same file in scope (a local shadows a project name); an imported name's real " +
            "source, in the project or an installed package (.frog/packages); a native function, type, member, " +
            "constructor, event or module (print, xs.add on a List, HttpServer), at its declaration line in the " +
            ".fleti contract that declares it; a declaration of that name elsewhere in the project. A member " +
            "whose receiver's type the code does not state lists every native type declaring it ('ambiguous'). " +
            "On a position in a .fleti contract, a type named in a signature opens that type's declaration. " +
            PositionNote,
            PositionArguments("resolve the symbol", NavigableFileArgument),
            McpSchema.Result(new JsonObject
            {
                ["found"] = McpSchema.Typed("boolean"),
                ["symbol"] = McpSchema.Nullable("string"),
                ["definitions"] = McpSchema.Array(definition),
                ["ambiguous"] = McpSchema.Typed("boolean",
                    "True when the definitions are candidates: native types declaring a member of that name, " +
                    "listed because the receiver's type is not stated."),
                ["library"] = McpSchema.Result(new JsonObject
                {
                    ["signature"] = McpSchema.Typed("string"),
                    ["documentation"] = McpSchema.Typed("string"),
                }, "signature"),
            }, "found", "symbol", "definitions"),
            new McpToolAnnotations(ReadOnly: true),
            Definition);
    }

    private async Task<JsonObject> Definition(McpToolCall call)
    {
        using IDisposable turn = await workspace.EnterAsync(call.CancellationToken);

        if (ResolveContract(call.Arguments) is { } contract)
        {
            return DefinitionResult(contract.Locations, contract.Word,
                workspace.Navigation.ContractDefinition(contract.FilePath, contract.Text, contract.Offset));
        }

        using PositionContext context = Resolve(call.Arguments);
        IReadOnlyList<NavigationTarget> targets = workspace.Navigation.Definition(
            context.Document.FilePath, context.Document.Text, context.Tree, context.Offset);
        JsonObject result = DefinitionResult(context.Locations, context.Identifier?.Text, targets);

        // Nowhere to go — a native no contract and no host declares: what an editor's hover shows is still an answer.
        if (targets.Count == 0 &&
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

    private static JsonObject DefinitionResult(Locations locations, string? symbol, IReadOnlyList<NavigationTarget> targets) => new()
    {
        ["found"] = targets.Count > 0,
        ["symbol"] = symbol,
        ["definitions"] = new JsonArray(targets.Select(target => (JsonNode)Describe(locations, target)).ToArray()),
        ["ambiguous"] = targets.Any(target => target.IsCandidate),
    };

    private static JsonObject Describe(Locations locations, NavigationTarget target)
    {
        // The text the span was computed on: a rendered contract, or an imported file read from a lent buffer.
        if (target.Text is not null)
            locations.Remember(target.FilePath, target.Text);

        JsonObject json = locations.Place(new JsonObject(), target.FilePath, target.Span);
        json["origin"] = target.Origin switch
        {
            NavigationOrigin.Local => "local",
            NavigationOrigin.Import => "import",
            NavigationOrigin.Contract => "contract",
            _ => "project",
        };
        if (target.Native is { } native)
            json["native"] = DescribeNative(native);
        if (target.IsRendered)
            json["rendered"] = true;
        return json;
    }

    // ───────────────────────────── frog_references ─────────────────────────────

    private McpToolDefinition ReferencesTool() => new(
        "frog_references",
        "Find Froglet references",
        "Lists every occurrence of the symbol at a position across its project (the folder of its " +
        $"{FletProjectManifest.DefaultFileName}), declarations included unless 'includeDeclaration' is false. A native (print, a List " +
        "member, HttpServer) is matched by what each name resolves to, as the editors do — xs.add on a List is " +
        "not a use of Set.add — with its .fleti contract declaration first; a position on a declaration in a " +
        ".fleti contract lists that declaration's uses. Anything else is matched by name, as the editors' rename " +
        "does ('matchedBy'). " + PositionNote,
        McpSchema.Object(new JsonObject
        {
            ["file"] = McpSchema.String(NavigableFileArgument),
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
            ["matchedBy"] = new JsonObject
            {
                ["type"] = "string",
                ["enum"] = new JsonArray("resolution", "name"),
                ["description"] = "resolution: every name that denotes this native; name: every name spelled so.",
            },
            ["native"] = NativeSchema(),
        }, "symbol", "count", "references", "truncated"),
        new McpToolAnnotations(ReadOnly: true),
        References);

    private async Task<JsonObject> References(McpToolCall call)
    {
        using IDisposable turn = await workspace.EnterAsync(call.CancellationToken);
        bool includeDeclaration = call.Arguments.Boolean("includeDeclaration", fallback: true);

        if (ResolveContract(call.Arguments) is { } contract)
        {
            if (SymbolNavigation.ContractDeclarationAt(contract.FilePath, contract.Text.ToString(), contract.Offset) is not { } found)
                return NoReferences(contract.Word);

            (InterfaceModule module, InterfaceDeclaration declared) = found;
            NativeTarget target = declared.ToTarget(module.ModuleName);
            NavigationTarget? here = includeDeclaration
                ? new NavigationTarget(contract.FilePath, contract.Text, declared.NameSpan, NavigationOrigin.Contract, Native: target)
                : null;
            return NativeReferences(contract.Locations, contract.FilePath, target, here, target.SourceName);
        }

        using PositionContext context = Resolve(call.Arguments);
        if (context.Identifier is null)
            return NoReferences(null);

        string name = context.Identifier.Text;
        if (workspace.Navigation.ExactNative(context.Document.FilePath, context.Tree, context.Offset) is { } native)
        {
            NavigationTarget? declaration = includeDeclaration
                ? workspace.Navigation.Contracts(context.Document.FilePath, [native]).FirstOrDefault()
                : null;
            return NativeReferences(context.Locations, context.Document.FilePath, native, declaration, name);
        }

        IReadOnlyList<WorkspaceHit> hits = workspace.Index.FindReferences(context.Document.FilePath, name);
        if (!includeDeclaration)
        {
            HashSet<(string, int)> declarations = workspace.Index.FindDeclarations(context.Document.FilePath, name)
                .Select(hit => (hit.FilePath, hit.Span.Start))
                .ToHashSet();
            hits = hits.Where(hit => !declarations.Contains((hit.FilePath, hit.Span.Start))).ToArray();
        }

        List<WorkspaceHit> ordered = Ordered(hits);
        return new JsonObject
        {
            ["symbol"] = name,
            ["count"] = ordered.Count,
            ["references"] = new JsonArray(ordered.Take(ReferenceLimit)
                .Select(hit => (JsonNode)Hit(context.Locations, hit.FilePath, hit.Span)).ToArray()),
            ["truncated"] = ordered.Count > ReferenceLimit,
            ["matchedBy"] = "name",
        };
    }

    /// <summary>The uses of a native, its contract declaration first when there is one to show.</summary>
    private JsonObject NativeReferences(
        Locations locations, string fromFilePath, NativeTarget native, NavigationTarget? declaration, string symbol)
    {
        List<WorkspaceHit> uses = Ordered(workspace.Navigation.References(fromFilePath, native));
        int count = uses.Count + (declaration is null ? 0 : 1);

        List<JsonNode> references = [];
        if (declaration is not null)
        {
            if (declaration.Text is not null)
                locations.Remember(declaration.FilePath, declaration.Text);
            references.Add(Hit(locations, declaration.FilePath, declaration.Span));
        }
        references.AddRange(uses.Take(ReferenceLimit - references.Count)
            .Select(hit => (JsonNode)Hit(locations, hit.FilePath, hit.Span)));

        return new JsonObject
        {
            ["symbol"] = symbol,
            ["count"] = count,
            ["references"] = new JsonArray(references.ToArray()),
            ["truncated"] = count > ReferenceLimit,
            ["matchedBy"] = "resolution",
            ["native"] = DescribeNative(native),
        };
    }

    private static JsonObject NoReferences(string? symbol) => new()
    {
        ["symbol"] = symbol,
        ["count"] = 0,
        ["references"] = new JsonArray(),
        ["truncated"] = false,
    };

    private static List<WorkspaceHit> Ordered(IEnumerable<WorkspaceHit> hits) => hits
        .OrderBy(hit => hit.FilePath, StringComparer.Ordinal)
        .ThenBy(hit => hit.Span.Start)
        .ToList();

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
