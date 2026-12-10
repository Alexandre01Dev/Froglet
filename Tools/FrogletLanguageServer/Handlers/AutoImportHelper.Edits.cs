using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Handlers;
using Froglet.LanguageServer.Workspace;
using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Froglet.LanguageServer.Language;

/// <summary>The language server's half of <see cref="AutoImportHelper"/>: the import as an LSP edit (the shared half
/// is compiled into froglet-mcp too, which has no LSP types).</summary>
public static partial class AutoImportHelper
{
    public static TextEdit CreateImportEdit(
        TextDocumentState document,
        SyntaxTree tree,
        string moduleName,
        string symbolName)
    {
        List<ImportDeclarationSyntax> imports = tree.Root.DescendantsAndSelf()
            .OfType<ImportDeclarationSyntax>()
            .ToList();

        ImportDeclarationSyntax? grouped = imports.FirstOrDefault(import =>
            import.IsGrouped &&
            import.CloseBraceToken is not null &&
            string.Equals(import.ModuleQualifiedName, moduleName, StringComparison.Ordinal));

        if (grouped is not null)
        {
            bool hasNames = grouped.ImportedNames.Count > 0;
            bool trailingComma = hasNames && grouped.CommaTokens.Any(comma =>
                comma.Span.Start >= grouped.ImportedNames[^1].Span.End);
            int insertAt = trailingComma
                ? grouped.CommaTokens[^1].Span.End
                : hasNames ? grouped.ImportedNames[^1].Span.End : grouped.CloseBraceToken!.Span.Start;
            string insertion = trailingComma ? $" {symbolName}" : hasNames ? $", {symbolName}" : symbolName;
            return new TextEdit
            {
                Range = RequestContext.ToRange(document, new TextSpan(insertAt, 0)),
                NewText = insertion,
            };
        }

        string content = document.Content;
        string newline = content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string statement = $"import {moduleName}.{{{symbolName}}};";

        if (imports.Count > 0)
        {
            ImportDeclarationSyntax lastImport = imports.MaxBy(import => import.Span.End)!;
            int lineEnd = content.IndexOf('\n', Math.Min(lastImport.Span.End, content.Length));
            if (lineEnd >= 0)
            {
                return new TextEdit
                {
                    Range = RequestContext.ToRange(document, new TextSpan(lineEnd + 1, 0)),
                    NewText = statement + newline,
                };
            }

            return new TextEdit
            {
                Range = RequestContext.ToRange(document, new TextSpan(content.Length, 0)),
                NewText = newline + statement + newline,
            };
        }

        string separator = content.Length > 0 && !content.StartsWith('\r') && !content.StartsWith('\n')
            ? newline
            : string.Empty;
        return new TextEdit
        {
            Range = RequestContext.ToRange(document, new TextSpan(0, 0)),
            NewText = statement + newline + separator,
        };
    }
}
