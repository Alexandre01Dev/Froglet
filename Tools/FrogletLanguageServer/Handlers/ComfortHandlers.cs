using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Engine;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Workspace;
using Froglet.Syntax;
using Froglet.Text;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Froglet.LanguageServer.Handlers;

/// <summary>Answers <c>textDocument/semanticTokens</c>.</summary>
public sealed class SemanticTokensRequestHandler(RequestContext context)
    : SemanticTokensHandlerBase
{
    protected override SemanticTokensRegistrationOptions CreateRegistrationOptions(
        SemanticTokensCapability capability, ClientCapabilities clientCapabilities) =>
        new()
        {
            DocumentSelector = DocumentSyncHandler.Selector,
            Legend = new SemanticTokensLegend
            {
                TokenTypes = new Container<SemanticTokenType>(
                    Legend().Select(legendName => new SemanticTokenType(legendName))),
                TokenModifiers = new Container<SemanticTokenModifier>(
                    SemanticTokenBuilder.TokenModifierLegend.Select(name => new SemanticTokenModifier(name))),
            },
            Full = true,
            Range = false,
        };

    /// <summary>
    /// The token types of the legend, in index order: Froglet's own (fixed), then the other standard types the other
    /// analyzers emit, then every type a registered language declares (LILYFRAME_FLETX_MOSS_PLAN.md §4.3).
    /// </summary>
    public static IReadOnlyList<string> Legend()
    {
        List<string> serverTypes = [.. SemanticTokenBuilder.TokenTypeLegend];
        foreach (string standard in Registry.LanguageManifest.StandardTokenTypes.Order(StringComparer.Ordinal))
        {
            if (!serverTypes.Contains(standard))
                serverTypes.Add(standard);
        }
        return Registry.ServedLanguages.Registry.TokenLegend(serverTypes);
    }

    protected override Task<SemanticTokensDocument> GetSemanticTokensDocument(
        ITextDocumentIdentifierParams @params, CancellationToken cancellationToken) =>
        Task.FromResult(new SemanticTokensDocument(RegistrationOptions.Legend));

    protected override Task Tokenize(
        SemanticTokensBuilder builder, ITextDocumentIdentifierParams identifier, CancellationToken cancellationToken)
    {
        // A contract is coloured by its grammar; Froglet tokens computed from a Froglet parse of it would be wrong.
        if (context.TryResolveContract(identifier.TextDocument.Uri, position: null, out _, out _))
            return Task.CompletedTask;

        // Another registered language: its analyzer's tokens. A type the registered legend does not hold (a package
        // loaded after the client registered the legend) is sent as the standard type it falls back to.
        if (context.TryResolveOther(identifier.TextDocument.Uri, position: null, out TextDocumentState other,
                out Analysis.IDocumentLanguageAnalyzer analyzer, out Registry.ResolvedLanguage language, out _))
        {
            HashSet<string> registered = RegistrationOptions.Legend.TokenTypes.Select(type => type.ToString())
                .ToHashSet(StringComparer.Ordinal);
            foreach (Analysis.LanguageToken token in analyzer.Tokens(other, language))
            {
                cancellationToken.ThrowIfCancellationRequested();
                ((int Line, int Character) start, (int Line, int Character) end) = other.Coordinates.ToRange(token.Span);
                if (start.Line != end.Line || end.Character <= start.Character)
                    continue;
                string type = registered.Contains(token.Type)
                    ? token.Type
                    : Registry.ServedLanguages.Registry.SuperTypeOf(token.Type) is { } superType && registered.Contains(superType)
                        ? superType
                        : "";
                if (type.Length == 0)
                    continue;
                builder.Push(start.Line, start.Character, end.Character - start.Character, new SemanticTokenType(type),
                    token.IsDeclaration
                        ? [new SemanticTokenModifier(SemanticTokenBuilder.TokenModifierLegend[0])]
                        : Array.Empty<SemanticTokenModifier>());
            }
            return Task.CompletedTask;
        }

        if (!context.TryResolve(identifier.TextDocument.Uri, position: null,
                out TextDocumentState document, out SyntaxTree tree, out _))
        {
            return Task.CompletedTask;
        }

        cancellationToken.ThrowIfCancellationRequested();

        foreach (SemanticToken token in SemanticTokenBuilder.Build(document.Text, tree))
        {
            ((int Line, int Character) start, (int Line, int Character) end) =
                document.Coordinates.ToRange(token.Span);

            // The protocol has no way to express a token spanning a line break.
            if (start.Line != end.Line)
                continue;

            builder.Push(
                start.Line,
                start.Character,
                end.Character - start.Character,
                new SemanticTokenType(SemanticTokenBuilder.TokenTypeLegend[(int)token.Type]),
                token.IsDeclaration
                    ? [new SemanticTokenModifier(SemanticTokenBuilder.TokenModifierLegend[0])]
                    : Array.Empty<SemanticTokenModifier>());
        }

        return Task.CompletedTask;
    }
}

/// <summary>Answers <c>textDocument/references</c>.</summary>
/// <remarks>
/// A native — from a use in Froglet code, or from its declaration inside a <c>.fleti</c> contract — is matched
/// by what each name resolves to, not by spelling: <c>xs.add</c> on a List is not a use of <c>Set.add</c>.
/// Everything else is matched by name across the project, as before.
/// </remarks>
public sealed class ReferencesRequestHandler(RequestContext context, WorkspaceIndex workspace, NativeNavigator navigator)
    : IReferencesHandler
{
    public ReferenceRegistrationOptions GetRegistrationOptions(
        ReferenceCapability capability, ClientCapabilities clientCapabilities) =>
        new() { DocumentSelector = DocumentSyncHandler.Selector };

    public Task<LocationContainer?> Handle(ReferenceParams request, CancellationToken cancellationToken)
    {
        bool includeDeclaration = request.Context?.IncludeDeclaration ?? true;

        if (context.TryResolveContract(request.TextDocument.Uri, request.Position, out TextDocumentState contract, out int at))
        {
            if (NativeNavigator.ContractDeclarationAt(contract, at) is not { } found)
                return Task.FromResult<LocationContainer?>(new LocationContainer());

            (InterfaceModule module, InterfaceDeclaration declared) = found;

            Location? here = includeDeclaration
                ? new Location { Uri = request.TextDocument.Uri, Range = RequestContext.ToRange(contract, declared.NameSpan) }
                : null;

            return Task.FromResult<LocationContainer?>(new LocationContainer(
                navigator.References(contract.FilePath, declared.ToTarget(module.ModuleName), here)));
        }

        // A workbench language: the uses its binding found in the document.
        if (context.TryResolveNavigation(request.TextDocument.Uri, request.Position, out TextDocumentState other,
                out Analysis.IDocumentLanguageNavigation navigation, out Registry.ResolvedLanguage language, out int otherOffset))
        {
            return Task.FromResult<LocationContainer?>(new LocationContainer(
                navigation.References(other, language, otherOffset, includeDeclaration)
                    .Select(span => new Location { Uri = request.TextDocument.Uri, Range = RequestContext.ToRange(other, span) })));
        }

        if (!context.TryResolve(request.TextDocument.Uri, request.Position,
                out TextDocumentState document, out SyntaxTree tree, out int offset))
        {
            return Task.FromResult<LocationContainer?>(new LocationContainer());
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (navigator.ExactNative(document, tree, offset) is { } native)
        {
            Location? declaration = includeDeclaration
                ? navigator.Contracts(document.FilePath, [native]).FirstOrDefault()
                : null;

            return Task.FromResult<LocationContainer?>(new LocationContainer(
                navigator.References(document.FilePath, native, declaration)));
        }

        SyntaxToken? identifier = SyntaxNavigator.IdentifierAt(tree.Root, offset);
        if (identifier is null)
            return Task.FromResult<LocationContainer?>(new LocationContainer());

        // Across the whole project, reading open buffers rather than their saved versions.
        List<Location> locations = workspace
            .FindReferences(document.FilePath, identifier.Text)
            .Select(hit => new Location
            {
                Uri = DocumentUri.Parse(hit.Uri),
                Range = RequestContext.ToRange(hit),
            })
            .ToList();

        return Task.FromResult<LocationContainer?>(new LocationContainer(locations));
    }
}

/// <summary>Answers <c>textDocument/rename</c> and <c>textDocument/prepareRename</c>.</summary>
public sealed class RenameRequestHandler(RequestContext context, WorkspaceIndex workspace, NativeNavigator navigator)
    : IRenameHandler
{
    public RenameRegistrationOptions GetRegistrationOptions(
        RenameCapability capability, ClientCapabilities clientCapabilities) =>
        new() { DocumentSelector = DocumentSyncHandler.Selector, PrepareProvider = false };

    public Task<WorkspaceEdit?> Handle(RenameParams request, CancellationToken cancellationToken)
    {
        // A contract describes natives a host implements; renaming its text would change nothing the host
        // provides and break every use.
        if (context.TryResolveContract(request.TextDocument.Uri, request.Position, out _, out _))
        {
            throw new InvalidOperationException(
                "A .fleti contract is read-only: a native is renamed in the host that declares it.");
        }

        // A workbench language: its binding's uses, the new name checked against the language and Froglet.
        if (context.TryResolveNavigation(request.TextDocument.Uri, request.Position, out TextDocumentState other,
                out Analysis.IDocumentLanguageNavigation navigation, out Registry.ResolvedLanguage language, out int otherOffset))
        {
            (IReadOnlyList<TextSpan> edits, string? problem) = navigation.Rename(other, language, otherOffset, request.NewName);
            if (problem is not null)
                throw new InvalidOperationException(problem);
            return Task.FromResult<WorkspaceEdit?>(new WorkspaceEdit
            {
                Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
                {
                    [request.TextDocument.Uri] = edits
                        .Select(span => new TextEdit { Range = RequestContext.ToRange(other, span), NewText = request.NewName })
                        .ToList(),
                },
            });
        }

        if (!context.TryResolve(request.TextDocument.Uri, request.Position,
                out TextDocumentState document, out SyntaxTree tree, out int offset))
        {
            return Task.FromResult<WorkspaceEdit?>(null);
        }

        RenameRefusal? refusal = ReferenceFinder.Validate(request.NewName);
        if (refusal is not null)
        {
            // Refusing with a reason the user reads beats renaming into a keyword and leaving
            // them with a file that no longer parses.
            throw new InvalidOperationException(refusal.Reason);
        }

        cancellationToken.ThrowIfCancellationRequested();

        SyntaxToken? identifier = SyntaxNavigator.IdentifierAt(tree.Root, offset);
        if (identifier is null)
            return Task.FromResult<WorkspaceEdit?>(null);

        // Renaming every `print` of the project would leave each one calling a function that does not exist.
        if (navigator.ExactNative(document, tree, offset) is { } native)
        {
            throw new InvalidOperationException(
                $"'{identifier.Text}' is declared by the native module '{native.ModuleName}' and cannot be renamed from Froglet code.");
        }

        IReadOnlyList<WorkspaceHit> hits = workspace.FindReferences(document.FilePath, identifier.Text);
        if (hits.Count == 0)
            return Task.FromResult<WorkspaceEdit?>(null);

        // Grouped per file: a rename that touched three files and reported one would leave the
        // project half-renamed and compiling nowhere.
        Dictionary<DocumentUri, IEnumerable<TextEdit>> changes = hits
            .GroupBy(hit => hit.Uri, StringComparer.Ordinal)
            .ToDictionary(
                group => DocumentUri.Parse(group.Key),
                group => (IEnumerable<TextEdit>)group
                    .Select(hit => new TextEdit
                    {
                        Range = RequestContext.ToRange(hit),
                        NewText = request.NewName,
                    })
                    .ToList());

        return Task.FromResult<WorkspaceEdit?>(new WorkspaceEdit { Changes = changes });
    }
}

/// <summary>Answers <c>textDocument/signatureHelp</c>.</summary>
public sealed class SignatureHelpRequestHandler(RequestContext context, LanguageFeatures features)
    : ISignatureHelpHandler
{
    public SignatureHelpRegistrationOptions GetRegistrationOptions(
        SignatureHelpCapability capability, ClientCapabilities clientCapabilities) =>
        new()
        {
            DocumentSelector = DocumentSyncHandler.Selector,
            TriggerCharacters = new Container<string>("(", ","),
        };

    public Task<SignatureHelp?> Handle(SignatureHelpParams request, CancellationToken cancellationToken)
    {
        if (context.TryResolveContract(request.TextDocument.Uri, request.Position, out _, out _))
            return Task.FromResult<SignatureHelp?>(null);

        if (!context.TryResolve(request.TextDocument.Uri, request.Position,
                out TextDocumentState _, out SyntaxTree tree, out int offset))
        {
            return Task.FromResult<SignatureHelp?>(null);
        }

        cancellationToken.ThrowIfCancellationRequested();

        (IReadOnlyList<SignatureHelper.Signature> Signatures, int ActiveSignature, int ActiveParameter)? help =
            SignatureHelper.HelpAll(tree, offset, features.Library);

        if (help is null)
            return Task.FromResult<SignatureHelp?>(null);

        return Task.FromResult<SignatureHelp?>(new SignatureHelp
        {
            ActiveSignature = help.Value.ActiveSignature,
            ActiveParameter = help.Value.ActiveParameter,
            Signatures = new Container<SignatureInformation>(help.Value.Signatures.Select(signature =>
                new SignatureInformation
                {
                    Label = signature.Label,
                    Documentation = signature.Documentation is null
                        ? null
                        : new StringOrMarkupContent(signature.Documentation),
                    Parameters = new Container<ParameterInformation>(
                        signature.Parameters.Select(parameter => new ParameterInformation
                        {
                            Label = new ParameterInformationLabel(parameter),
                        })),
                })),
        });
    }
}

/// <summary>
/// Answers <c>textDocument/foldingRange</c> for the languages whose analyzer folds (a workbench language's
/// <c>@node(fold)</c> nodes and comment runs). For the others it answers nothing, so that an editor keeps its own
/// folding by indentation.
/// </summary>
public sealed class FoldingRangeRequestHandler(RequestContext context) : IFoldingRangeHandler
{
    public FoldingRangeRegistrationOptions GetRegistrationOptions(
        FoldingRangeCapability capability, ClientCapabilities clientCapabilities) =>
        new() { DocumentSelector = DocumentSyncHandler.Selector };

    public Task<Container<FoldingRange>?> Handle(FoldingRangeRequestParam request, CancellationToken cancellationToken)
    {
        if (!context.TryResolveNavigation(request.TextDocument.Uri, position: null, out TextDocumentState document,
                out Analysis.IDocumentLanguageNavigation navigation, out Registry.ResolvedLanguage language, out _))
        {
            return Task.FromResult<Container<FoldingRange>?>(null);
        }

        return Task.FromResult<Container<FoldingRange>?>(new Container<FoldingRange>(
            navigation.Folding(document, language).Select(range => new FoldingRange
            {
                StartLine = range.StartLine,
                EndLine = range.EndLine,
            })));
    }
}
