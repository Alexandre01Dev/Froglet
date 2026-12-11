using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Workspace;
using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;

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
public static partial class AutoImportHelper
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
