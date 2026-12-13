using Froglet.Compilation;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Language;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;
using Froglet.Workbench;

namespace Froglet.LanguageServer.Handlers;

/// <summary>Public names of a mapped path include, with the original buffer each name came from.</summary>
internal sealed record ProjectExports(SourceText Source, IReadOnlyList<Declaration> Members, SyntaxToken Member)
{
    public static ProjectExports? At(FletParseResult parse, int offset, Func<string, string?> readText)
    {
        if (parse.Manifest is not { } project)
            return null;
        SyntaxTree tree = parse.SyntaxTree;
        var access = SyntaxNavigator.NearestAncestor<MemberAccessExpressionSyntax>(SyntaxNavigator.PathTo(tree.Root, offset));
        if (access is null || offset < access.DotToken.Span.End)
            return null;
        Stack<string> parts = new();
        ExpressionSyntax root = access.Receiver;
        while (root is MemberAccessExpressionSyntax nested)
        {
            parts.Push(nested.NameToken.Text);
            root = nested.Receiver;
        }
        if (root is not NameExpressionSyntax receiver)
            return null;
        var include = tree.Root.Statements.OfType<IncludeDeclarationSyntax>()
            .FirstOrDefault(i => i.Alias?.Text == receiver.IdentifierToken.Text);
        if (include is null)
            return null;
        try
        {
            string? path = include.FilePath is { } relative
                ? FletModularity.ProjectInclude(tree.Text.FilePath, relative, project)
                : FletModularity.DatasetPath(project, include.ModuleQualifiedName);
            if (path is null ||
                FletModularity.LanguageFor(path, project) is not { } entry ||
                new FileInfo(path).Length > 4L * WorkbenchDocumentAnalyzer.MaximumLength ||
                readText(path) is not { Length: <= WorkbenchDocumentAnalyzer.MaximumLength } text)
                return null;
            var language = WorkbenchCatalog.Load(entry);
            if (!language.Module || project.Syntax.Denied.Any(d => d.Name == language.Id || d.Name == entry.Extensions[0][1..]))
                return null;
            var source = SourceText.From(text, path);
            var lowered = WorkbenchEngine.Lower(language, source);
            if (!lowered.IsClean || lowered.Map is null)
                return null;
            var children = lowered.DataObjects;
            foreach (string part in parts)
            {
                var parent = children.FirstOrDefault(c => c.Name == part);
                if (parent is null)
                    return null;
                children = parent.Members;
            }
            List<Declaration> members = children.Select(child => new Declaration(
                child.Name, child.Members.Count > 0 ? DeclarationKind.Import : DeclarationKind.Constant,
                child.Span, child.Span, child.TypeName, [])).ToList();
            if (parts.Count > 0)
                return new(source, members, access.NameToken);
            foreach (var item in DeclarationIndex.Build(SyntaxTree.Parse(lowered.Froglet!).Root))
                if (item.IsExported && lowered.Map.TryMapToSource(item.NameSpan, out var span))
                    members.Add(item with { NameSpan = span });
            return new(source, members, access.NameToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or FgramException)
        {
            // Diagnostics belong to the imported document. Fall back to the ordinary Froglet features.
            return null;
        }
    }
}
