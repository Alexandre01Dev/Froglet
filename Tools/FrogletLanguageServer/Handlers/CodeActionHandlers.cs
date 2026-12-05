using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.ProjectSystem;
using Froglet.Text;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Froglet.LanguageServer.Handlers;

/// <summary>
/// Answers <c>textDocument/codeAction</c>. Today one action: « Convert to the project block » on a
/// <c>froglet.fletproj</c> still written in the line format (Docs/MANIFEST.md §5), the text <c>frog migrate</c> writes.
/// </summary>
public sealed class CodeActionRequestHandler(RequestContext context) : ICodeActionHandler
{
    public const string ConvertTitle = "Convert to the project block";

    public CodeActionRegistrationOptions GetRegistrationOptions(
        CodeActionCapability capability, ClientCapabilities clientCapabilities) =>
        new()
        {
            DocumentSelector = DocumentSyncHandler.Selector,
            CodeActionKinds = new Container<CodeActionKind>(CodeActionKind.QuickFix),
            ResolveProvider = false,
        };

    public Task<CommandOrCodeActionContainer?> Handle(CodeActionParams request, CancellationToken cancellationToken)
    {
        if (!context.TryResolveOther(request.TextDocument.Uri, position: null, out TextDocumentState document,
                out IDocumentLanguageAnalyzer analyzer, out _, out _) ||
            analyzer is not ManifestDocumentAnalyzer)
        {
            return Task.FromResult<CommandOrCodeActionContainer?>(new CommandOrCodeActionContainer());
        }

        string? converted = ManifestDocumentAnalyzer.Convert(document);
        cancellationToken.ThrowIfCancellationRequested();
        if (converted is null)
            return Task.FromResult<CommandOrCodeActionContainer?>(new CommandOrCodeActionContainer());

        // The action answers the warning it fixes, wherever the request's range is.
        Diagnostic[] fixes = request.Context?.Diagnostics?
            .Where(diagnostic => diagnostic.Code?.String == FletManifestMigration.LineFormatCode)
            .ToArray() ?? [];
        CodeAction action = new()
        {
            Title = ConvertTitle,
            Kind = CodeActionKind.QuickFix,
            IsPreferred = true,
            Diagnostics = fixes.Length == 0 ? null : new Container<Diagnostic>(fixes),
            Edit = new WorkspaceEdit
            {
                Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
                {
                    [request.TextDocument.Uri] =
                    [
                        new TextEdit
                        {
                            Range = RequestContext.ToRange(document, new TextSpan(0, document.Content.Length)),
                            NewText = converted,
                        },
                    ],
                },
            },
        };
        return Task.FromResult<CommandOrCodeActionContainer?>(new CommandOrCodeActionContainer(new CommandOrCodeAction(action)));
    }
}
