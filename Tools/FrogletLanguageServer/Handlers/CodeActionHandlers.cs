using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Workspace;
using Froglet.ProjectSystem;
using Froglet.Extensions;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Froglet.LanguageServer.Handlers;

/// <summary>
/// Answers <c>textDocument/codeAction</c>: manifest migration quick fixes and cross-file auto-import quick fixes
/// on undefined symbols (<c>FLET1202</c>, <c>FLET1204</c>, <c>FLET1214</c>).
/// </summary>
public sealed class CodeActionRequestHandler(RequestContext context, WorkspaceIndex workspace) : ICodeActionHandler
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
        if (context.TryResolveOther(request.TextDocument.Uri, position: null, out TextDocumentState document,
                out IDocumentLanguageAnalyzer analyzer, out _, out _) &&
            analyzer is ManifestDocumentAnalyzer)
        {
            return Task.FromResult<CommandOrCodeActionContainer?>(HandleManifest(request, document, cancellationToken));
        }

        if (!context.TryResolve(request.TextDocument.Uri, request.Range.Start, out TextDocumentState fletDoc,
                out SyntaxTree tree, out int offset))
        {
            return Task.FromResult<CommandOrCodeActionContainer?>(none);
        }

        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<Diagnostic>? requestDiagnostics = request.Context?.Diagnostics?.ToList();
        if (requestDiagnostics is null || requestDiagnostics.Count == 0)
            return Task.FromResult<CommandOrCodeActionContainer?>(none);

        List<CommandOrCodeAction> actions = [];
        HashSet<string> offered = new(StringComparer.Ordinal);
        IReadOnlyList<AutoImportCandidate>? allCandidates = null;
        IReadOnlyList<AutoImportCandidate>? typeCandidates = null;
        FletValidationPolicy? policy = null;

        foreach (Diagnostic diagnostic in requestDiagnostics)
        {
            string? code = diagnostic.Code?.String;
            int diagStart = diagnostic.Range is null
                ? offset
                : fletDoc.Coordinates.ToOffset(diagnostic.Range.Start.Line, diagnostic.Range.Start.Character);
            if (code is "FLET1219" or "FLET1245" or "FLINT1003" or "FLINT1005" or AutoImportHelper.UnusedImportCode)
            {
                policy ??= context.ValidationPolicyFor(fletDoc, cancellationToken);
                AddContextualFixes(request, fletDoc, tree, diagnostic, diagStart, actions, offered, policy);
                continue;
            }
            if (code is not ("FLET1202" or "FLET1204" or "FLET1214"))
                continue;
            int diagEnd = diagnostic.Range is null
                ? offset
                : fletDoc.Coordinates.ToOffset(diagnostic.Range.End.Line, diagnostic.Range.End.Character);
            string? symbolName = SyntaxNavigator.IdentifierAt(tree.Root, diagStart)?.Text;
            if (string.IsNullOrEmpty(symbolName) &&
                diagEnd > diagStart &&
                diagStart >= 0 &&
                diagEnd <= fletDoc.Content.Length)
            {
                string slice = fletDoc.Content[diagStart..diagEnd].Trim();
                int dot = slice.IndexOf('.');
                if (dot > 0)
                    slice = slice[..dot];
                if (slice.Length > 0)
                    symbolName = slice;
            }
            symbolName ??= SyntaxNavigator.IdentifierAt(tree.Root, offset)?.Text;
            if (string.IsNullOrEmpty(symbolName))
                continue;

            bool typesOnly = code == "FLET1214";
            IReadOnlyList<AutoImportCandidate> pool = typesOnly
                ? typeCandidates ??= AutoImportHelper.FindCandidates(workspace, fletDoc.FilePath, tree, typesOnly: true)
                : allCandidates ??= AutoImportHelper.FindCandidates(workspace, fletDoc.FilePath, tree, typesOnly: false);

            foreach (AutoImportCandidate candidate in pool)
            {
                if (!string.Equals(candidate.Name, symbolName, StringComparison.Ordinal) ||
                    !offered.Add(candidate.QualifiedName))
                {
                    continue;
                }

                TextEdit edit = AutoImportHelper.CreateImportEdit(
                    fletDoc, tree, candidate.ModuleName, candidate.Name);
                CodeAction action = new()
                {
                    Title = $"Import '{candidate.QualifiedName}'",
                    Kind = CodeActionKind.QuickFix,
                    Diagnostics = new Container<Diagnostic>(diagnostic),
                    Edit = new WorkspaceEdit
                    {
                        Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
                        {
                            [request.TextDocument.Uri] = [edit],
                        },
                    },
                };
                actions.Add(new CommandOrCodeAction(action));
            }
        }

        return Task.FromResult<CommandOrCodeActionContainer?>(new CommandOrCodeActionContainer(actions));
    }

    private static void AddContextualFixes(
        CodeActionParams request, TextDocumentState document, SyntaxTree tree, Diagnostic diagnostic, int offset,
        List<CommandOrCodeAction> actions, HashSet<string> offered, FletValidationPolicy policy)
    {
        void Add(string title, TextSpan span, string text)
        {
            if (!offered.Add($"{title}:{span.Start}"))
                return;
            actions.Add(new CommandOrCodeAction(new CodeAction
            {
                Title = title,
                Kind = CodeActionKind.QuickFix,
                Diagnostics = new Container<Diagnostic>(diagnostic),
                Edit = new WorkspaceEdit
                {
                    Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
                    {
                        [request.TextDocument.Uri] = [new TextEdit
                        {
                            Range = RequestContext.ToRange(document, span),
                            NewText = text,
                        }],
                    },
                },
            }));
        }

        if (diagnostic.Code?.String == AutoImportHelper.UnusedImportCode)
        {
            ImportDeclarationSyntax? import = tree.Root.Statements.OfType<ImportDeclarationSyntax>()
                .FirstOrDefault(candidate => SyntaxNavigator.Contains(candidate.Span, offset));
            if (import is null)
                return;
            if (import.IsGrouped && import.ImportedNames.Count > 1)
            {
                SyntaxToken? name = import.ImportedNames.FirstOrDefault(token => SyntaxNavigator.Contains(token.Span, offset));
                if (name is null)
                    return;
                SyntaxToken? nextComma = import.CommaTokens.FirstOrDefault(comma => comma.Span.Start >= name.Span.End);
                SyntaxToken? previousComma = import.CommaTokens.LastOrDefault(comma => comma.Span.End <= name.Span.Start);
                TextSpan deletion = nextComma is not null
                    ? TextSpan.FromBounds(name.Span.Start, nextComma.Span.End)
                    : previousComma is not null
                        ? TextSpan.FromBounds(previousComma.Span.Start, name.Span.End)
                        : name.Span;
                Add($"Remove unused import '{name.Text}'", deletion, "");
            }
            else
            {
                int end = import.Span.End;
                if (end < document.Content.Length && document.Content[end] == ';')
                    end++;
                Add("Remove unused import", TextSpan.FromBounds(import.Span.Start, end), "");
            }
            return;
        }

        if (diagnostic.Code?.String == "FLINT1005" &&
            tree.Root.DescendantsAndSelf().OfType<AnonymousFunctionExpressionSyntax>().FirstOrDefault(lambda =>
                lambda.ArrowToken is { Text: "=>" } arrow && arrow.Span.Start == offset) is { ArrowToken: { } fatArrow } fatLambda)
        {
            // After `->` a `{` opens a block, so an expression body that starts with one (a Map literal) is
            // parenthesised to keep its value.
            if (fatLambda.ExpressionBody is { } lambdaBody && document.Content[lambdaBody.Span.Start] == '{')
                Add("Write the lambda arrow as '->'", TextSpan.FromBounds(fatArrow.Span.Start, lambdaBody.Span.End),
                    $"-> ({document.Content[lambdaBody.Span.Start..lambdaBody.Span.End]})");
            else
                Add("Write the lambda arrow as '->'", fatArrow.Span, "->");
            return;
        }

        IReadOnlyList<SyntaxNode> path = SyntaxNavigator.PathTo(tree.Root, offset);
        if (diagnostic.Code?.String is "FLINT1003" or "FLINT1005" &&
            SyntaxNavigator.NearestAncestor<VariableDeclarationSyntax>(path) is { IsTypeFirst: true, Type: { } declaredType } variable)
        {
            if (!policy.Forbids("name-first-declaration"))
            {
                string typeText = document.Content[declaredType.Span.Start..declaredType.Span.End];
                string keyword = variable.Keyword?.Text ?? "var";
                Add(variable.Keyword is null ? "Declare explicit mutability with var" : "Use a name-first declaration",
                    TextSpan.FromBounds(variable.Keyword?.Span.Start ?? declaredType.Span.Start, variable.Identifier.Span.End),
                    $"{keyword} {variable.Identifier.Text}: {typeText}");
            }
            return;
        }
        ForStatementSyntax? loop = SyntaxNavigator.NearestAncestor<ForStatementSyntax>(path);
        NameExpressionSyntax? receiver = null;
        if (diagnostic.Code?.String == "FLET1219" && loop?.Collection is NameExpressionSyntax collectionName)
        {
            string? type = DeclarationIndex.InScopeAt(DeclarationIndex.Build(tree.Root), offset)
                .LastOrDefault(declaration => declaration.Name == collectionName.IdentifierToken.Text)?.Detail;
            if (type is null || !FletTypeFacts.IsNullableType(type) ||
                !(FletTypeFacts.IsMapType(type) || FletTypeFacts.IsListType(type) || FletTypeFacts.IsElementCollectionType(type)))
                return;
            receiver = collectionName;
            if (!policy.Forbids("nullable-loop"))
                Add("Skip this loop when the collection is null", new TextSpan(loop.Collection.Span.End, 0), "?");
            string source = document.Content[loop.Collection.Span.Start..loop.Collection.Span.End];
            if (!policy.Forbids("throw"))
                Add("Throw an error when the collection is null", loop.Collection.Span,
                    $"({source} ?? throw Error(\"COLLECTION_REQUIRED\", \"Collection must not be null\"))");
        }
        else if (diagnostic.Code?.String == "FLET1245")
        {
            IndexExpressionSyntax? index = SyntaxNavigator.NearestAncestor<IndexExpressionSyntax>(path);
            if (index is { IsSafe: false } && !policy.Forbids("safe-access"))
            {
                IndexAssignmentExpressionSyntax? indexAssignment =
                    SyntaxNavigator.NearestAncestor<IndexAssignmentExpressionSyntax>(path);
                ReferenceExpressionSyntax? referenceExpression =
                    SyntaxNavigator.NearestAncestor<ReferenceExpressionSyntax>(path);
                bool canUseSafeIndex =
                    (indexAssignment is null ||
                     !ReferenceEquals(indexAssignment.Target, index) ||
                     indexAssignment.OperatorToken.Kind == Froglet.Syntax.SyntaxKind.QuestionQuestionEqualsToken) &&
                    (referenceExpression is null || !ReferenceEquals(referenceExpression.Target, index));
                if (canUseSafeIndex)
                    Add("Use optional indexing '?['", index.OpenBracketToken.Span, "?[");
            }
            receiver = index?.Receiver as NameExpressionSyntax
                ?? SyntaxNavigator.NearestAncestor<MemberAccessExpressionSyntax>(path)?.Receiver as NameExpressionSyntax;
        }
        if (receiver is null)
            return;
        StatementSyntax? statement = path.OfType<StatementSyntax>()
            .LastOrDefault(node => node is ExpressionStatementSyntax or ForStatementSyntax);
        if (statement is null || path.OfType<VariableDeclarationSyntax>().Any())
            return;
        int statementEnd = statement.Span.End;
        if (statementEnd < document.Content.Length && document.Content[statementEnd] == ';')
            statementEnd++;
        int lineStart = document.Content.LastIndexOf('\n', Math.Max(0, statement.Span.Start - 1));
        string prefix = document.Content[(lineStart + 1)..statement.Span.Start];
        if (prefix.Any(character => character is not (' ' or '\t')))
            return;
        string newline = document.Content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string body = document.Content[statement.Span.Start..statementEnd]
            .Replace(newline, newline + "    ", StringComparison.Ordinal);
        Add($"Guard with 'if ({receiver.IdentifierToken.Text} != null)'",
            TextSpan.FromBounds(statement.Span.Start, statementEnd),
            $"if ({receiver.IdentifierToken.Text} != null) {{{newline}{prefix}    {body}{newline}{prefix}}}");
    }

    private CommandOrCodeActionContainer HandleManifest(
        CodeActionParams request, TextDocumentState document, CancellationToken cancellationToken)
    {
        CommandOrCodeActionContainer none = new();

        ManifestMigration? migration = ManifestDocumentAnalyzer.Migration(document);
        cancellationToken.ThrowIfCancellationRequested();
        if (migration is not null && !_clientRenamesFiles)
            migration = migration with { RenameTo = null };
        if (migration is null || (migration.Text is null && migration.RenameTo is null))
            return none;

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
        return new CommandOrCodeActionContainer(new CommandOrCodeAction(action));
    }
}
