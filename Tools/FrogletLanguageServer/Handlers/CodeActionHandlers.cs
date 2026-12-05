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
/// Answers <c>textDocument/codeAction</c>. Today one action, on an old manifest (Docs/MANIFEST.md §5): what
/// <c>frog migrate</c> does — the line format converted to the project block, and a file named
/// <c>froglet.fletproj</c> renamed <see cref="FletProjectManifest.DefaultFileName"/> when the client can rename files.
/// </summary>
public sealed class CodeActionRequestHandler(RequestContext context) : ICodeActionHandler
{
    public const string ConvertTitle = "Convert to the project block";

    public static string RenameTitle => $"Rename to {FletProjectManifest.DefaultFileName}";

    public static string RenameAndConvertTitle => $"Rename to {FletProjectManifest.DefaultFileName} and convert to the project block";

    /// <summary>Whether the client applies a <c>RenameFile</c> in a workspace edit.</summary>
    private bool _clientRenamesFiles;

    public CodeActionRegistrationOptions GetRegistrationOptions(
        CodeActionCapability capability, ClientCapabilities clientCapabilities)
    {
        _clientRenamesFiles = clientCapabilities.Workspace?.WorkspaceEdit.Value is { } edit &&
                              edit.DocumentChanges &&
                              edit.ResourceOperations?.Contains(ResourceOperationKind.Rename) == true;
        return new CodeActionRegistrationOptions
        {
            DocumentSelector = DocumentSyncHandler.Selector,
            CodeActionKinds = new Container<CodeActionKind>(CodeActionKind.QuickFix),
            ResolveProvider = false,
        };
    }

    public Task<CommandOrCodeActionContainer?> Handle(CodeActionParams request, CancellationToken cancellationToken)
    {
        CommandOrCodeActionContainer none = new();
        if (!context.TryResolveOther(request.TextDocument.Uri, position: null, out TextDocumentState document,
                out IDocumentLanguageAnalyzer analyzer, out _, out _) ||
            analyzer is not ManifestDocumentAnalyzer)
        {
            return Task.FromResult<CommandOrCodeActionContainer?>(none);
        }

        ManifestMigration? migration = ManifestDocumentAnalyzer.Migration(document);
        cancellationToken.ThrowIfCancellationRequested();
        if (migration is not null && !_clientRenamesFiles)
            migration = migration with { RenameTo = null };
        if (migration is null || (migration.Text is null && migration.RenameTo is null))
            return Task.FromResult<CommandOrCodeActionContainer?>(none);

        // The action answers the warning it fixes, wherever the request's range is.
        Diagnostic[] fixes = request.Context?.Diagnostics?
            .Where(diagnostic => diagnostic.Code?.String == FletManifestMigration.LineFormatCode)
            .ToArray() ?? [];

        TextEdit[] edits = migration.Text is null
            ? []
            : [new TextEdit { Range = RequestContext.ToRange(document, new TextSpan(0, document.Content.Length)), NewText = migration.Text }];
        WorkspaceEdit edit;
        if (migration.RenameTo is null)
        {
            edit = new WorkspaceEdit { Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>> { [request.TextDocument.Uri] = edits } };
        }
        else
        {
            // The text first, on the file as it is named, then the rename: the client keeps the edited buffer.
            List<WorkspaceEditDocumentChange> changes = [];
            if (edits.Length > 0)
            {
                changes.Add(new WorkspaceEditDocumentChange(new TextDocumentEdit
                {
                    TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = request.TextDocument.Uri },
                    Edits = new TextEditContainer(edits),
                }));
            }
            changes.Add(new WorkspaceEditDocumentChange(new RenameFile
            {
                OldUri = request.TextDocument.Uri,
                NewUri = DocumentUri.FromFileSystemPath(migration.RenameTo),
                Options = new RenameFileOptions { Overwrite = false, IgnoreIfExists = false },
            }));
            edit = new WorkspaceEdit { DocumentChanges = new Container<WorkspaceEditDocumentChange>(changes) };
        }

        CodeAction action = new()
        {
            Title = (migration.Text, migration.RenameTo) switch
            {
                (not null, not null) => RenameAndConvertTitle,
                (null, not null) => RenameTitle,
                _ => ConvertTitle,
            },
            Kind = CodeActionKind.QuickFix,
            IsPreferred = true,
            Diagnostics = fixes.Length == 0 ? null : new Container<Diagnostic>(fixes),
            Edit = edit,
        };
        return Task.FromResult<CommandOrCodeActionContainer?>(new CommandOrCodeActionContainer(new CommandOrCodeAction(action)));
    }
}
