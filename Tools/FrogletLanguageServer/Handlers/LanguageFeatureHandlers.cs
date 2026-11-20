using Froglet.Compilation;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Engine;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Workspace;
using Froglet.Syntax;
using Froglet.Text;
using MediatR;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using LspRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Froglet.LanguageServer.Handlers;

/// <summary>
/// Shared plumbing for the request handlers: get the buffer, parse it, convert positions.
/// </summary>
/// <remarks>
/// Every one of these features re-parses the current buffer rather than reading the last
/// published analysis. A request can arrive between a keystroke and the debounced analysis
/// that follows it, and answering from a stale tree would put the answer on the wrong
/// characters — the one failure mode a user reads as "the editor is broken".
/// </remarks>
public sealed class RequestContext
{
    private readonly DocumentStore _documents;
    private readonly FrogletAnalyzer _analyzer;

    public RequestContext(DocumentStore documents, FrogletAnalyzer analyzer)
    {
        _documents = documents;
        _analyzer = analyzer;
    }

    public bool TryResolve(
        DocumentUri uri,
        Position? position,
        out TextDocumentState document,
        out SyntaxTree tree,
        out int offset)
    {
        document = null!;
        tree = null!;
        offset = 0;

        TextDocumentState? state = _documents.TryGet(uri.ToString());
        if (state is null)
            return false;

        document = state;
        tree = _analyzer.ParseForFeatures(state).SyntaxTree;
        offset = position is null ? 0 : state.Coordinates.ToOffset(position.Line, position.Character);
        return true;
    }

    /// <summary>The native surface available to a document, engine interfaces included.</summary>
    public StandardLibraryIndex LibraryFor(TextDocumentState document) =>
        _analyzer.LibraryFor(document.FilePath);

    /// <summary>Converts a workspace hit's span using the coordinates of the file it lives in.</summary>
    public static LspRange ToRange(WorkspaceHit hit)
    {
        ((int Line, int Character) start, (int Line, int Character) end) = hit.Coordinates.ToRange(hit.Span);
        return new LspRange(new Position(start.Line, start.Character), new Position(end.Line, end.Character));
    }

    public static LspRange ToRange(TextDocumentState document, TextSpan span)
    {
        ((int Line, int Character) start, (int Line, int Character) end) = document.Coordinates.ToRange(span);
        return new LspRange(new Position(start.Line, start.Character), new Position(end.Line, end.Character));
    }
}

/// <summary>Answers <c>textDocument/completion</c>.</summary>
public sealed class CompletionRequestHandler(
    RequestContext context, LanguageFeatures features, EngineAwareness engine)
    : ICompletionHandler
{
    public CompletionRegistrationOptions GetRegistrationOptions(
        CompletionCapability capability, ClientCapabilities clientCapabilities) =>
        new()
        {
            DocumentSelector = DocumentSyncHandler.Selector,
            // The dot is what makes member completion appear without the user asking.
            TriggerCharacters = new Container<string>("."),
            ResolveProvider = false,
        };

    public Task<CompletionList> Handle(CompletionParams request, CancellationToken cancellationToken)
    {
        if (!context.TryResolve(request.TextDocument.Uri, request.Position,
                out TextDocumentState document, out SyntaxTree tree, out int offset))
        {
            return Task.FromResult(new CompletionList());
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Inside a string argument the engine understands, the scene's own names are the only
        // useful answer — keywords and locals there would be noise.
        EngineSlot? slot = engine.SlotAt(tree, offset);
        IReadOnlyList<CompletionEntry> entries = slot is null
            ? features.Complete(tree, offset, context.LibraryFor(document))
            : engine.Complete(slot, engine.ProjectFor(document.FilePath));

        List<CompletionItem> items = entries
            .Select(entry => new CompletionItem
            {
                Label = entry.Label,
                Kind = ToProtocolKind(entry.Kind),
                Detail = entry.Detail,
                SortText = entry.SortText,
                Documentation = entry.Documentation is null
                    ? null
                    : new StringOrMarkupContent(new MarkupContent
                    {
                        Kind = MarkupKind.Markdown,
                        Value = entry.Documentation,
                    }),
            })
            .ToList();

        return Task.FromResult(new CompletionList(items));
    }

    private static CompletionItemKind ToProtocolKind(CompletionEntryKind kind) => kind switch
    {
        CompletionEntryKind.Keyword => CompletionItemKind.Keyword,
        CompletionEntryKind.Constant => CompletionItemKind.Constant,
        CompletionEntryKind.Function => CompletionItemKind.Function,
        CompletionEntryKind.Method => CompletionItemKind.Method,
        CompletionEntryKind.Property => CompletionItemKind.Property,
        CompletionEntryKind.Class => CompletionItemKind.Class,
        CompletionEntryKind.Interface => CompletionItemKind.Interface,
        CompletionEntryKind.Parameter or CompletionEntryKind.Variable => CompletionItemKind.Variable,
        CompletionEntryKind.Field => CompletionItemKind.Field,
        CompletionEntryKind.Event => CompletionItemKind.Event,
        CompletionEntryKind.Module => CompletionItemKind.Module,
        CompletionEntryKind.Struct => CompletionItemKind.Struct,
        CompletionEntryKind.Enum => CompletionItemKind.Enum,
        CompletionEntryKind.EnumMember => CompletionItemKind.EnumMember,
        _ => CompletionItemKind.Text,
    };
}

/// <summary>Answers <c>textDocument/hover</c>.</summary>
public sealed class HoverRequestHandler(RequestContext context, LanguageFeatures features) : IHoverHandler
{
    public HoverRegistrationOptions GetRegistrationOptions(
        HoverCapability capability, ClientCapabilities clientCapabilities) =>
        new() { DocumentSelector = DocumentSyncHandler.Selector };

    public Task<Hover?> Handle(HoverParams request, CancellationToken cancellationToken)
    {
        if (!context.TryResolve(request.TextDocument.Uri, request.Position,
                out TextDocumentState document, out SyntaxTree tree, out int offset))
        {
            return Task.FromResult<Hover?>(null);
        }

        cancellationToken.ThrowIfCancellationRequested();

        HoverInfo? info = features.Hover(tree, offset, context.LibraryFor(document));
        if (info is null)
            return Task.FromResult<Hover?>(null);

        string markdown = $"```froglet\n{info.Signature}\n```";
        if (!string.IsNullOrWhiteSpace(info.Documentation))
            markdown += $"\n\n{info.Documentation}";

        return Task.FromResult<Hover?>(new Hover
        {
            Contents = new MarkedStringsOrMarkupContent(new MarkupContent
            {
                Kind = MarkupKind.Markdown,
                Value = markdown,
            }),
            Range = RequestContext.ToRange(document, info.Span),
        });
    }
}

/// <summary>Answers <c>textDocument/definition</c>.</summary>
public sealed class DefinitionRequestHandler(
    RequestContext context, LanguageFeatures features, WorkspaceIndex workspace)
    : IDefinitionHandler
{
    public DefinitionRegistrationOptions GetRegistrationOptions(
        DefinitionCapability capability, ClientCapabilities clientCapabilities) =>
        new() { DocumentSelector = DocumentSyncHandler.Selector };

    public Task<LocationOrLocationLinks?> Handle(DefinitionParams request, CancellationToken cancellationToken)
    {
        if (!context.TryResolve(request.TextDocument.Uri, request.Position,
                out TextDocumentState document, out SyntaxTree tree, out int offset))
        {
            return Task.FromResult<LocationOrLocationLinks?>(new LocationOrLocationLinks());
        }

        cancellationToken.ThrowIfCancellationRequested();

        // The open file first: a local shadowing an exported name is the user's intent, and
        // jumping into another file would be confidently wrong.
        TextSpan? span = features.Definition(tree, offset);
        if (span is not null)
        {
            return Task.FromResult<LocationOrLocationLinks?>(new LocationOrLocationLinks(new Location
            {
                Uri = request.TextDocument.Uri,
                Range = RequestContext.ToRange(document, span.Value),
            }));
        }

        SyntaxToken? identifier = SyntaxNavigator.IdentifierAt(tree.Root, offset);
        if (identifier is null)
            return Task.FromResult<LocationOrLocationLinks?>(new LocationOrLocationLinks());

        List<LocationOrLocationLink> elsewhere = workspace
            .FindDeclarations(document.FilePath, identifier.Text)
            .Select(hit => new LocationOrLocationLink(new Location
            {
                Uri = DocumentUri.Parse(hit.Uri),
                Range = RequestContext.ToRange(hit),
            }))
            .ToList();

        return Task.FromResult<LocationOrLocationLinks?>(new LocationOrLocationLinks(elsewhere));
    }
}

/// <summary>Answers <c>textDocument/documentSymbol</c>.</summary>
public sealed class DocumentSymbolRequestHandler(RequestContext context, LanguageFeatures features)
    : IDocumentSymbolHandler
{
    public DocumentSymbolRegistrationOptions GetRegistrationOptions(
        DocumentSymbolCapability capability, ClientCapabilities clientCapabilities) =>
        new() { DocumentSelector = DocumentSyncHandler.Selector };

    public Task<SymbolInformationOrDocumentSymbolContainer?> Handle(
        DocumentSymbolParams request, CancellationToken cancellationToken)
    {
        if (!context.TryResolve(request.TextDocument.Uri, position: null,
                out TextDocumentState document, out SyntaxTree tree, out _))
        {
            return Task.FromResult<SymbolInformationOrDocumentSymbolContainer?>(new SymbolInformationOrDocumentSymbolContainer());
        }

        cancellationToken.ThrowIfCancellationRequested();

        List<SymbolInformationOrDocumentSymbol> symbols = features.Symbols(tree)
            .Select(declaration => new SymbolInformationOrDocumentSymbol(ToSymbol(document, declaration)))
            .ToList();

        return Task.FromResult<SymbolInformationOrDocumentSymbolContainer?>(
            new SymbolInformationOrDocumentSymbolContainer(symbols));
    }

    private static DocumentSymbol ToSymbol(TextDocumentState document, Declaration declaration) => new()
    {
        Name = declaration.Name,
        Detail = declaration.Detail,
        Kind = ToProtocolKind(declaration.Kind),
        Range = RequestContext.ToRange(document, declaration.FullSpan),
        SelectionRange = RequestContext.ToRange(document, declaration.NameSpan),
        Children = new Container<DocumentSymbol>(
            declaration.Children.Select(child => ToSymbol(document, child))),
    };

    private static SymbolKind ToProtocolKind(DeclarationKind kind) => kind switch
    {
        DeclarationKind.Constant => SymbolKind.Constant,
        DeclarationKind.Function => SymbolKind.Function,
        DeclarationKind.Method => SymbolKind.Method,
        DeclarationKind.Constructor => SymbolKind.Constructor,
        DeclarationKind.Class => SymbolKind.Class,
        DeclarationKind.Struct => SymbolKind.Struct,
        DeclarationKind.Interface => SymbolKind.Interface,
        DeclarationKind.Field => SymbolKind.Field,
        DeclarationKind.Event => SymbolKind.Event,
        DeclarationKind.Import => SymbolKind.Module,
        DeclarationKind.Record => SymbolKind.Struct,
        DeclarationKind.Enum => SymbolKind.Enum,
        DeclarationKind.EnumMember => SymbolKind.EnumMember,
        _ => SymbolKind.Variable,
    };
}
