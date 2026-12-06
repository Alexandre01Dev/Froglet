using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Handlers;
using Froglet.LanguageServer.Workspace;
using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Froglet.LanguageServer.Language;

/// <summary>An exported declaration in another module of the workspace that can be auto-imported.</summary>
public sealed record AutoImportCandidate(
    string Name,
    string ModuleName,
    string QualifiedName,
    DeclarationKind Kind,
    string? Detail);

/// <summary>
/// Discovers exported symbols from other project files and creates the <c>import</c> edit that brings them into scope.
/// </summary>
public static class AutoImportHelper
{
    public const string UnusedImportCode = Froglet.Extensions.FletImportUsage.UnusedImportCode;

    public static IEnumerable<Froglet.Diagnostics.Diagnostic> FindUnusedImports(
        TextDocumentState document, SyntaxTree tree)
        => Froglet.Extensions.FletImportUsage.FindUnusedImports(tree);

    public static IReadOnlyList<AutoImportCandidate> FindCandidates(
        WorkspaceIndex workspace,
        string currentFilePath,
        SyntaxTree currentTree,
        bool typesOnly = false)
    {
        string fullCurrent;
        try
        {
            fullCurrent = Path.GetFullPath(currentFilePath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
            return [];
        }

        HashSet<string> localNames = new(StringComparer.Ordinal);
        foreach (Declaration decl in DeclarationIndex.Build(currentTree.Root))
        {
            if (decl.Name.Length > 0)
                localNames.Add(decl.Name);
        }

        HashSet<string> importedNames = new(StringComparer.Ordinal);
        HashSet<string> wildcardModules = new(StringComparer.Ordinal);
        foreach (ImportDeclarationSyntax import in currentTree.Root.DescendantsAndSelf().OfType<ImportDeclarationSyntax>())
        {
            if (import.IsWildcard)
            {
                wildcardModules.Add(import.ModuleQualifiedName);
            }
            else if (import.IsGrouped)
            {
                foreach (SyntaxToken nameToken in import.ImportedNames)
                {
                    if (nameToken.Text.Length > 0)
                        importedNames.Add(nameToken.Text);
                }
            }
            else if (import.ImportedName.Length > 0)
            {
                importedNames.Add(import.ImportedName);
            }
        }

        string rootDir = Path.GetDirectoryName(fullCurrent) ?? ".";
        List<AutoImportCandidate> candidates = [];

        foreach (IndexedFile file in workspace.FilesFor(fullCurrent))
        {
            if (PathsEqual(file.FilePath, fullCurrent))
                continue;

            string? moduleName = ComputeModuleName(fullCurrent, rootDir, file.FilePath);
            if (moduleName is null || wildcardModules.Contains(moduleName))
                continue;

            foreach (Declaration decl in file.Declarations)
            {
                if (!decl.IsExported || decl.Name.Length == 0 || decl.Kind == DeclarationKind.Variable)
                    continue;

                if (typesOnly && !IsTypeDeclaration(decl.Kind))
                    continue;

                if (localNames.Contains(decl.Name) || importedNames.Contains(decl.Name))
                    continue;

                candidates.Add(new AutoImportCandidate(
                    decl.Name,
                    moduleName,
                    $"{moduleName}.{decl.Name}",
                    decl.Kind,
                    decl.Detail));
            }
        }

        return candidates;
    }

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

    internal static bool IsTypeDeclaration(DeclarationKind kind) =>
        kind is DeclarationKind.Class or DeclarationKind.Struct or DeclarationKind.Interface or
            DeclarationKind.Record or DeclarationKind.Enum;

    private static string? ComputeModuleName(string currentFilePath, string rootDir, string targetFilePath)
    {
        try
        {
            string rel = Path.GetRelativePath(rootDir, targetFilePath);
            if (!rel.EndsWith(".flet", StringComparison.OrdinalIgnoreCase) ||
                rel.StartsWith("..", StringComparison.Ordinal) ||
                Path.IsPathRooted(rel))
            {
                return null;
            }

            string withoutExt = rel[..^".flet".Length];
            string[] segments = withoutExt.Split(['/', '\\'], StringSplitOptions.None);
            if (segments.Length == 0 || segments.Any(segment => segment.Length == 0 || segment.StartsWith('.')))
                return null;

            string? resolved = ModuleSourceLocator.LocateModule(currentFilePath, segments);
            if (resolved is null || !PathsEqual(resolved, targetFilePath))
                return null;

            return string.Join('.', segments);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
            return null;
        }
    }

    private static bool PathsEqual(string left, string right)
    {
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), comparison);
    }
}
