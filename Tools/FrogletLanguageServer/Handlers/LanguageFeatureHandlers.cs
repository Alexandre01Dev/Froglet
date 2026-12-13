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
    private readonly LanguageAnalyzers _languages;

    public RequestContext(DocumentStore documents, FrogletAnalyzer analyzer, LanguageAnalyzers? languages = null)
    {
        _documents = documents;
        _analyzer = analyzer;
        _languages = languages ?? new LanguageAnalyzers(analyzer);
    }

    /// <summary>The analyzers of every registered language.</summary>
    public LanguageAnalyzers Languages => _languages;

    /// <summary>
    /// An open document of a language other than Froglet (MOSS, a language package), with its analyzer. False for a
    /// Froglet document, a contract, or one the server does not hold.
    /// </summary>
    public bool TryResolveOther(
        DocumentUri uri,
        Position? position,
        out TextDocumentState document,
        out IDocumentLanguageAnalyzer analyzer,
        out Froglet.LanguageServer.Registry.ResolvedLanguage language,
        out int offset)
    {
        document = null!;
        analyzer = null!;
        language = null!;
        offset = 0;

        TextDocumentState? state = _documents.TryGet(uri.ToString());
        if (state is null || !_languages.TryGetOther(state, out analyzer, out language))
            return false;

        document = state;
        offset = position is null ? 0 : state.Coordinates.ToOffset(position.Line, position.Character);
        return true;
    }

    /// <summary>
    /// An open document of a language whose analyzer also navigates (outline, folding, definition, references,
    /// rename): a workbench language.
    /// </summary>
    public bool TryResolveNavigation(
        DocumentUri uri,
        Position? position,
        out TextDocumentState document,
        out IDocumentLanguageNavigation navigation,
        out Froglet.LanguageServer.Registry.ResolvedLanguage language,
        out int offset)
    {
        navigation = null!;
        if (!TryResolveOther(uri, position, out document, out IDocumentLanguageAnalyzer analyzer, out language, out offset) ||
            analyzer is not IDocumentLanguageNavigation found)
        {
            return false;
        }
        navigation = found;
        return true;
    }

    public bool TryResolve(
        DocumentUri uri,
        Position? position,
        out TextDocumentState document,
        out SyntaxTree tree,
        out int offset)
    {
        bool resolved = TryParse(uri, position, out document, out var parse, out offset);
        tree = resolved ? parse.SyntaxTree : null!;
        return resolved;
    }

    internal bool TryParse(DocumentUri uri, Position? position, out TextDocumentState document,
        out FletParseResult parse, out int offset)
    {
        document = null!;
        parse = null!;
        offset = 0;

        TextDocumentState? state = _documents.TryGet(uri.ToString());
        // Froglet's features answer Froglet documents only: a MOSS file parsed as Froglet would get nonsense.
        if (state is null || !_languages.IsFroglet(state))
            return false;

        document = state;
        parse = _analyzer.ParseForFeatures(state);
        offset = position is null ? 0 : state.Coordinates.ToOffset(position.Line, position.Character);
        return true;
    }

    /// <summary>
    /// The open <c>.fleti</c> contract at <paramref name="uri"/>, without parsing it as Froglet — which it is
    /// not. False for a Froglet document or one the server does not hold.
    /// </summary>
    public bool TryResolveContract(DocumentUri uri, Position? position, out TextDocumentState document, out int offset)
    {
        document = null!;
        offset = 0;

        TextDocumentState? state = _documents.TryGet(uri.ToString());
        if (state is null || !InterfaceFileReader.IsInterfacePath(state.FilePath))
            return false;

        document = state;
        offset = position is null ? 0 : state.Coordinates.ToOffset(position.Line, position.Character);
        return true;
    }

    /// <summary>The native surface available to a document, engine interfaces included.</summary>
    public StandardLibraryIndex LibraryFor(TextDocumentState document) =>
        _analyzer.LibraryFor(document.FilePath);

    /// <summary>The native surface a file is analysed with.</summary>
    public StandardLibraryIndex LibraryFor(string filePath) => _analyzer.LibraryFor(filePath);

    /// <summary>The host a file is analysed with — what a contract no file declares is rendered from.</summary>
    public Froglet.Hosting.FletHost HostFor(string filePath) => _analyzer.HostFor(filePath);

    public Froglet.Extensions.FletValidationPolicy ValidationPolicyFor(
        TextDocumentState document, CancellationToken cancellationToken) =>
        _analyzer.Analyze(document, cancellationToken).ValidationPolicy;

    /// <summary>A file's text, its open buffer first.</summary>
    public string? ReadText(string filePath) => _documents.ReadText(filePath);

    /// <summary>Converts a span of any text — a file that is not open — with the session's encoding.</summary>
    public LspRange ToRange(SourceText text, TextSpan span)
    {
        ((int Line, int Character) start, (int Line, int Character) end) =
            new TextCoordinates(text, _documents.Encoding).ToRange(span);
        return new LspRange(new Position(start.Line, start.Character), new Position(end.Line, end.Character));
    }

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
    RequestContext context, LanguageFeatures features, EngineAwareness engine, WorkspaceIndex workspace)
    : ICompletionHandler
{
    public CompletionRegistrationOptions GetRegistrationOptions(
        CompletionCapability capability, ClientCapabilities clientCapabilities) =>
        new()
        {
            DocumentSelector = DocumentSyncHandler.Selector,
            // A colon starts a property value or a capture type.
            TriggerCharacters = new Container<string>(".", ":"),
            ResolveProvider = false,
        };

    public Task<CompletionList> Handle(CompletionParams request, CancellationToken cancellationToken)
    {
        // Contracts are read-only; Froglet completion inside one would offer statements it cannot hold.
        if (context.TryResolveContract(request.TextDocument.Uri, request.Position, out _, out _))
            return Task.FromResult(new CompletionList());

        // Another registered language answers from its own analyzer.
        if (context.TryResolveOther(request.TextDocument.Uri, request.Position, out TextDocumentState other,
                out IDocumentLanguageAnalyzer analyzer, out Registry.ResolvedLanguage language, out int otherOffset))
        {
            return Task.FromResult(new CompletionList(analyzer.Complete(other, language, otherOffset)
                .Select(entry => new CompletionItem
                {
                    Label = entry.Label,
                    Kind = ToProtocolKind(entry.Kind),
                    Detail = entry.Detail,
                    InsertText = entry.InsertText,
                    Documentation = entry.Documentation is null
                        ? null
                        : new StringOrMarkupContent(new MarkupContent { Kind = MarkupKind.Markdown, Value = entry.Documentation }),
                })
                .ToList()));
        }

        if (!context.TryParse(request.TextDocument.Uri, request.Position,
                out TextDocumentState document, out FletParseResult parse, out int offset))
        {
            return Task.FromResult(new CompletionList());
        }
        SyntaxTree tree = parse.SyntaxTree;

        cancellationToken.ThrowIfCancellationRequested();

        if (IncludeModules(parse, document, offset) is { } modules)
            return Task.FromResult(modules);

        // Inside a string argument the engine understands, the scene's own names are the only
        // useful answer — keywords and locals there would be noise.
        EngineSlot? slot = engine.SlotAt(tree, offset);
        var options = slot is null
            ? EmbeddedCompletions.Inline(parse, offset) ?? ProjectExports.IncludeOptions(parse, offset)
            : null;
        bool inImport = tree.Root.Statements.OfType<ImportDeclarationSyntax>()
            .Any(i => i.Span.Start <= offset && offset <= i.Span.End);
        IReadOnlyList<CompletionEntry> entries = slot is null
            ? options ?? features.Complete(tree, offset, context.LibraryFor(document), workspace, document.FilePath, parse)
            : engine.Complete(slot, engine.ProjectFor(document.FilePath));

        if (slot is null && options is null && ProjectExports.At(parse, offset, context.ReadText) is { } exports)
            entries = exports.Members.Select(d => new CompletionEntry(d.Name, LanguageFeatures.ToCompletionKind(d.Kind),
                d.Detail, null)).DistinctBy(e => e.Label).ToArray();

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

        if (slot is null && options is null && !inImport)
        {
            CompletionPosition position = Language.CompletionContext.Classify(tree, offset);
            if (position is CompletionPosition.Expression or CompletionPosition.StatementStart or CompletionPosition.Type)
            {
                HashSet<string> existingLabels = new(items.Select(item => item.Label), StringComparer.Ordinal);
                IReadOnlyList<AutoImportCandidate> candidates = AutoImportHelper.FindCandidates(
                    workspace, document.FilePath, tree, typesOnly: position == CompletionPosition.Type);
                HashSet<string> offeredImports = new(StringComparer.Ordinal);
                foreach (AutoImportCandidate candidate in candidates)
                {
                    if (existingLabels.Contains(candidate.Name) || !offeredImports.Add(candidate.QualifiedName))
                        continue;

                    items.Add(new CompletionItem
                    {
                        Label = candidate.Name,
                        LabelDetails = new CompletionItemLabelDetails { Description = candidate.ModuleName },
                        Kind = ToProtocolKind(LanguageFeatures.ToCompletionKind(candidate.Kind)),
                        Detail = candidate.Detail is null
                            ? $"import {candidate.ModuleName}"
                            : $"{candidate.Detail} (import {candidate.ModuleName})",
                        SortText = $"5{candidate.Name}",
                        AdditionalTextEdits = new TextEditContainer(
                            AutoImportHelper.CreateImportEdit(document, tree, candidate.ModuleName, candidate.Name)),
                    });
                }
            }
        }

        return Task.FromResult(new CompletionList(items));
    }

    // The parser still produces a declaration for incomplete input such as "include std.".
    // Replace the entire unfinished suffix, including text to the right of a mid-word cursor.
    private CompletionList? IncludeModules(FletParseResult parse, TextDocumentState document, int offset)
    {
        var tree = parse.SyntaxTree;
        var include = tree.Root.Statements.OfType<IncludeDeclarationSyntax>()
            .LastOrDefault(i => i.IncludeKeyword.Span.End < offset);
        if (include is null || include.IsPathInclude ||
            tree.Text.GetPosition(include.IncludeKeyword.Span.End).Line != tree.Text.GetPosition(offset).Line)
            return null;
        int start = include.IncludeKeyword.Span.End;
        string tail = tree.Text.GetText(TextSpan.FromBounds(start, offset));
        if (tail[0] is not (' ' or '\t'))
            return null;
        string path = tail.TrimStart(' ', '\t');
        static bool PathChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '.';
        if (!path.All(PathChar))
            return null;
        int segment = path.LastIndexOf('.') + 1;
        int end = offset;
        while (end < tree.Text.Length && PathChar(tree.Text[end]))
            end++;
        var range = RequestContext.ToRange(document, TextSpan.FromBounds(offset - path.Length + segment, end));
        var names = context.LibraryFor(document).Modules.Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
        // std.ui is a source module supplied alongside std.dom.
        if (names.Contains("std.dom"))
            names.Add("std.ui");
        if (parse.Manifest is { } project)
            names.UnionWith(project.Modularity.DatasetNames);
        names.ExceptWith(parse.DisabledAt(offset));
        return new CompletionList(names.Where(n => n.Length > segment && n.StartsWith(path, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).Select(n => new CompletionItem
            {
                Label = n[segment..],
                Detail = "include " + n,
                Kind = CompletionItemKind.Module,
                TextEdit = new TextEdit { Range = range, NewText = n[segment..] },
            }));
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
        // A contract is not Froglet source; its own doc comments are already on screen.
        if (context.TryResolveContract(request.TextDocument.Uri, request.Position, out _, out _))
            return Task.FromResult<Hover?>(null);

        if (context.TryResolveOther(request.TextDocument.Uri, request.Position, out TextDocumentState other,
                out IDocumentLanguageAnalyzer analyzer, out Registry.ResolvedLanguage language, out int otherOffset))
        {
            LanguageHover? hover = analyzer.Hover(other, language, otherOffset);
            return Task.FromResult<Hover?>(hover is null
                ? null
                : new Hover
                {
                    Contents = new MarkedStringsOrMarkupContent(new MarkupContent
                    {
                        Kind = MarkupKind.Markdown,
                        Value = hover.Markdown,
                    }),
                    Range = RequestContext.ToRange(other, hover.Span),
                });
        }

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

/// <summary>Answers <c>textDocument/definition</c> — which is also what peek definition asks.</summary>
public sealed class DefinitionRequestHandler(RequestContext context, NativeNavigator navigator)
    : IDefinitionHandler
{
    public DefinitionRegistrationOptions GetRegistrationOptions(
        DefinitionCapability capability, ClientCapabilities clientCapabilities) =>
        new() { DocumentSelector = DocumentSyncHandler.Selector };

    public Task<LocationOrLocationLinks?> Handle(DefinitionParams request, CancellationToken cancellationToken)
    {
        if (context.TryResolveContract(request.TextDocument.Uri, request.Position, out TextDocumentState contract, out int at))
        {
            return Task.FromResult<LocationOrLocationLinks?>(
                TypeDefinitionRequestHandler.Links(navigator.ContractDefinition(contract, at)));
        }

        if (context.TryResolveNavigation(request.TextDocument.Uri, request.Position, out TextDocumentState other,
                out IDocumentLanguageNavigation navigation, out Registry.ResolvedLanguage language, out int otherOffset))
        {
            TextSpan? target = navigation.Definition(other, language, otherOffset);
            return Task.FromResult<LocationOrLocationLinks?>(target is null
                ? new LocationOrLocationLinks()
                : new LocationOrLocationLinks(new LocationOrLocationLink(new Location
                {
                    Uri = request.TextDocument.Uri,
                    Range = RequestContext.ToRange(other, target.Value),
                })));
        }

        if (!context.TryParse(request.TextDocument.Uri, request.Position,
                out TextDocumentState document, out FletParseResult parse, out int offset))
        {
            return Task.FromResult<LocationOrLocationLinks?>(new LocationOrLocationLinks());
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (ProjectExports.At(parse, offset, context.ReadText) is { } exports &&
            exports.Members.FirstOrDefault(d => d.Name == exports.Member.Text) is { } member)
        {
            return Task.FromResult<LocationOrLocationLinks?>(new LocationOrLocationLinks(new LocationOrLocationLink(new Location
            {
                Uri = DocumentUri.FromFileSystemPath(exports.Source.FilePath),
                Range = context.ToRange(exports.Source, member.NameSpan)
            })));
        }

        return Task.FromResult<LocationOrLocationLinks?>(
            TypeDefinitionRequestHandler.Links(navigator.Definition(document, parse.SyntaxTree, offset)));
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
        if (context.TryResolveContract(request.TextDocument.Uri, position: null, out TextDocumentState contract, out _))
        {
            return Task.FromResult<SymbolInformationOrDocumentSymbolContainer?>(new SymbolInformationOrDocumentSymbolContainer(
                ContractOutline.Build(contract).Select(symbol => new SymbolInformationOrDocumentSymbol(symbol))));
        }

        if (context.TryResolveNavigation(request.TextDocument.Uri, position: null, out TextDocumentState other,
                out IDocumentLanguageNavigation navigation, out Registry.ResolvedLanguage language, out _))
        {
            return Task.FromResult<SymbolInformationOrDocumentSymbolContainer?>(new SymbolInformationOrDocumentSymbolContainer(
                navigation.Symbols(other, language).Select(symbol => new SymbolInformationOrDocumentSymbol(ToSymbol(other, symbol)))));
        }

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

    /// <summary>A symbol of another language: its kind is the name of an LSP SymbolKind (<c>namespace</c>, <c>string</c>…).</summary>
    private static DocumentSymbol ToSymbol(TextDocumentState document, LanguageSymbol symbol) => new()
    {
        Name = symbol.Name,
        Detail = symbol.Detail,
        Kind = Enum.TryParse(symbol.Kind, ignoreCase: true, out SymbolKind kind) ? kind : SymbolKind.Object,
        Range = RequestContext.ToRange(document, symbol.Span),
        SelectionRange = RequestContext.ToRange(document, symbol.NameSpan),
        Children = new Container<DocumentSymbol>(symbol.Children.Select(child => ToSymbol(document, child))),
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
