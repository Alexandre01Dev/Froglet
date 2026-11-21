using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Language;

/// <summary>A place in a Froglet source file.</summary>
public sealed record SourceLocation(string FilePath, SourceText Text, TextSpan Span);

/// <summary>
/// Follows imports to the Froglet file that declares a name: a module of the project, or the real source of
/// a package installed with <c>frog</c> (<c>.frog/packages/&lt;name&gt;/</c>).
/// </summary>
/// <remarks>
/// The lookup is the compiler's (<c>SourceModuleGraphBuilder.TryLocateModule</c>), restated: the importing
/// file's own source root first — its folder, or its package's folder — then, when the first segment names an
/// installed package, that package's folder. The compiler additionally refuses a package the project does not
/// depend on (FLET1734); navigation does not, since following an import the build rejects is how the user
/// finds out what it points at.
/// </remarks>
public static class ModuleSourceLocator
{
    /// <summary>
    /// The declaration the name at <paramref name="offset"/> comes from through this file's imports, or the
    /// module file an import's path points at; <see langword="null"/> otherwise.
    /// </summary>
    /// <param name="readText">Reads a file, open buffers first; <see langword="null"/> when it cannot.</param>
    public static SourceLocation? Resolve(
        SyntaxTree tree, string filePath, int offset, Func<string, string?> readText)
    {
        List<ImportDeclarationSyntax> imports = tree.Root.DescendantsAndSelf().OfType<ImportDeclarationSyntax>().ToList();

        // On the import itself: a path segment opens that module, an imported name its declaration.
        foreach (ImportDeclarationSyntax import in imports)
        {
            IReadOnlyList<SyntaxToken> module = ModuleSegments(import);

            for (int index = 0; index < import.PathSegments.Count; index++)
            {
                if (!Covers(import.PathSegments[index], offset))
                    continue;

                return index < module.Count
                    ? OpenModule(filePath, module.Take(index + 1).Select(segment => segment.Text).ToArray(), readText)
                    : Declaration(filePath, module, import.PathSegments[index].Text, readText, orModule: true);
            }

            foreach (SyntaxToken imported in import.ImportedNames)
            {
                if (Covers(imported, offset))
                    return Declaration(filePath, module, imported.Text, readText, orModule: true);
            }
        }

        foreach (IncludeDeclarationSyntax include in tree.Root.DescendantsAndSelf().OfType<IncludeDeclarationSyntax>())
        {
            for (int index = 0; index < include.PathSegments.Count; index++)
            {
                if (Covers(include.PathSegments[index], offset))
                    return OpenModule(filePath, include.PathSegments.Take(index + 1).Select(segment => segment.Text).ToArray(), readText);
            }
        }

        // A use of an imported name: the module that exports it.
        SyntaxToken? identifier = SyntaxNavigator.IdentifierAt(tree.Root, offset);
        if (identifier is null || imports.Count == 0)
            return null;

        string name = identifier.Text;
        if (DeclarationIndex.InScopeAt(DeclarationIndex.Build(tree.Root), offset)
            .Any(declaration => string.Equals(declaration.Name, name, StringComparison.Ordinal)))
        {
            return null;
        }

        foreach (ImportDeclarationSyntax import in imports)
        {
            bool names = import.IsGrouped
                ? import.ImportedNames.Any(imported => string.Equals(imported.Text, name, StringComparison.Ordinal))
                : import.IsWildcard || string.Equals(import.ImportedName, name, StringComparison.Ordinal);

            if (names && Declaration(filePath, ModuleSegments(import), name, readText, orModule: false) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>
    /// The file behind a dotted module path imported from <paramref name="importingFile"/>, or
    /// <see langword="null"/> when no file exists there.
    /// </summary>
    public static string? LocateModule(string importingFile, IReadOnlyList<string> segments)
    {
        if (segments.Count == 0 || segments.Any(segment => segment.Length == 0))
            return null;

        try
        {
            string full = Path.GetFullPath(importingFile);
            string? packageRoot = PackageRootOf(full);
            string root = packageRoot ?? Path.GetDirectoryName(full) ?? ".";

            string local = Path.GetFullPath(Path.Combine(root, Path.Combine([.. segments])) + ".flet");
            if (File.Exists(local))
                return local;

            string? project = Engine.InterfaceFileReader.ProjectDirectoryOf(full);
            if (project is null)
                return null;

            string package = Path.Combine(project, ".frog", "packages", segments[0]);
            string installed = Path.GetFullPath(Path.Combine(package, Path.Combine([.. segments])) + ".flet");
            return File.Exists(installed) ? installed : null;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary><c>.frog/packages/&lt;name&gt;</c> for a file inside an installed package, else <see langword="null"/>.</summary>
    private static string? PackageRootOf(string fullPath)
    {
        string marker = $"{Path.DirectorySeparatorChar}.frog{Path.DirectorySeparatorChar}packages{Path.DirectorySeparatorChar}";
        int start = fullPath.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
            return null;

        int nameStart = start + marker.Length;
        int nameEnd = fullPath.IndexOf(Path.DirectorySeparatorChar, nameStart);
        return nameEnd < 0 ? null : fullPath[..nameEnd];
    }

    /// <summary>The module part of an import: everything for <c>import a.b.{x}</c>, all but the name for <c>import a.b.x</c>.</summary>
    private static IReadOnlyList<SyntaxToken> ModuleSegments(ImportDeclarationSyntax import) =>
        import.IsGrouped || import.IsWildcard
            ? import.PathSegments
            : import.PathSegments.Take(Math.Max(0, import.PathSegments.Count - 1)).ToArray();

    private static SourceLocation? OpenModule(string filePath, IReadOnlyList<string> segments, Func<string, string?> readText)
    {
        string? path = LocateModule(filePath, segments);
        if (path is null)
            return null;

        string? text = readText(path);
        return text is null ? null : new SourceLocation(path, SourceText.From(text, path), new TextSpan(0, 0));
    }

    /// <param name="orModule">Open the module's top when it does not declare the name, rather than nothing.</param>
    private static SourceLocation? Declaration(
        string filePath, IReadOnlyList<SyntaxToken> module, string name, Func<string, string?> readText, bool orModule)
    {
        string? path = LocateModule(filePath, module.Select(segment => segment.Text).ToArray());
        if (path is null)
            return null;

        string? text = readText(path);
        if (text is null)
            return null;

        SourceText source = SourceText.From(text, path);
        Declaration? declaration = DeclarationIndex.Build(SyntaxTree.Parse(source).Root)
            .FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal));

        if (declaration is null && !orModule)
            return null;

        return new SourceLocation(path, source, declaration?.NameSpan ?? new TextSpan(0, 0));
    }

    private static bool Covers(SyntaxToken token, int offset) =>
        token.Text.Length > 0 && offset >= token.Span.Start && offset <= token.Span.End;
}
