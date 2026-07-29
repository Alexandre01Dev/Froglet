using Froglet.LanguageServer.Documents;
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
                    SemanticTokenBuilder.TokenTypeLegend.Select(legendName => new SemanticTokenType(legendName))),
                TokenModifiers = new Container<SemanticTokenModifier>(
                    SemanticTokenBuilder.TokenModifierLegend.Select(name => new SemanticTokenModifier(name))),
            },
            Full = true,
            Range = false,
        };

    protected override Task<SemanticTokensDocument> GetSemanticTokensDocument(
        ITextDocumentIdentifierParams @params, CancellationToken cancellationToken) =>
        Task.FromResult(new SemanticTokensDocument(RegistrationOptions.Legend));

    protected override Task Tokenize(
        SemanticTokensBuilder builder, ITextDocumentIdentifierParams identifier, CancellationToken cancellationToken)
    {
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
public sealed class ReferencesRequestHandler(RequestContext context, WorkspaceIndex workspace)
    : IReferencesHandler
{
    public ReferenceRegistrationOptions GetRegistrationOptions(
        ReferenceCapability capability, ClientCapabilities clientCapabilities) =>
        new() { DocumentSelector = DocumentSyncHandler.Selector };

    public Task<LocationContainer?> Handle(ReferenceParams request, CancellationToken cancellationToken)
    {
        if (!context.TryResolve(request.TextDocument.Uri, request.Position,
                out TextDocumentState document, out SyntaxTree tree, out int offset))
        {
            return Task.FromResult<LocationContainer?>(new LocationContainer());
        }

        cancellationToken.ThrowIfCancellationRequested();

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
public sealed class RenameRequestHandler(RequestContext context, WorkspaceIndex workspace)
    : IRenameHandler
{
    public RenameRegistrationOptions GetRegistrationOptions(
        RenameCapability capability, ClientCapabilities clientCapabilities) =>
        new() { DocumentSelector = DocumentSyncHandler.Selector, PrepareProvider = false };

    public Task<WorkspaceEdit?> Handle(RenameParams request, CancellationToken cancellationToken)
    {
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
        if (!context.TryResolve(request.TextDocument.Uri, request.Position,
                out TextDocumentState _, out SyntaxTree tree, out int offset))
        {
            return Task.FromResult<SignatureHelp?>(null);
        }

        cancellationToken.ThrowIfCancellationRequested();

        (SignatureHelper.Signature Signature, int ActiveParameter)? help =
            SignatureHelper.Help(tree, offset, features.Library);

        if (help is null)
            return Task.FromResult<SignatureHelp?>(null);

        return Task.FromResult<SignatureHelp?>(new SignatureHelp
        {
            ActiveSignature = 0,
            ActiveParameter = help.Value.ActiveParameter,
            Signatures = new Container<SignatureInformation>(new SignatureInformation
            {
                Label = help.Value.Signature.Label,
                Documentation = help.Value.Signature.Documentation is null
                    ? null
                    : new StringOrMarkupContent(help.Value.Signature.Documentation),
                Parameters = new Container<ParameterInformation>(
                    help.Value.Signature.Parameters.Select(parameter => new ParameterInformation
                    {
                        Label = new ParameterInformationLabel(parameter),
                    })),
            }),
        });
    }
}
