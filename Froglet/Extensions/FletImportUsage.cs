using Froglet.Diagnostics;
using Froglet.Lexing;
using Froglet.Syntax;

namespace Froglet.Extensions;

/// <summary>Conservative name-based import usage, shared by the editor and project validation.</summary>
public static class FletImportUsage
{
    public const string UnusedImportCode = "FROG2201";

    public static IEnumerable<Diagnostic> FindUnusedImports(
        SyntaxTree tree, FletDiagnosticSeverity severity = FletDiagnosticSeverity.Warning)
    {
        ImportDeclarationSyntax[] imports = tree.Root.Statements.OfType<ImportDeclarationSyntax>().ToArray();
        if (imports.Length == 0)
            yield break;
        HashSet<string> mentioned = new(StringComparer.Ordinal);
        Lexer lexer = new(tree.Text);
        int importIndex = 0;
        for (SyntaxToken token = lexer.Lex(); token.Kind != SyntaxKind.EndOfFileToken; token = lexer.Lex())
        {
            while (importIndex < imports.Length && imports[importIndex].Span.End <= token.Span.Start)
                importIndex++;
            if (token.Kind == SyntaxKind.IdentifierToken &&
                (importIndex == imports.Length || token.Span.End <= imports[importIndex].Span.Start))
                mentioned.Add(token.Text);
        }
        // Interpolation expressions are children in the tree but encapsulated in a string token by the lexer.
        foreach (NameExpressionSyntax name in tree.Root.DescendantsAndSelf().OfType<NameExpressionSyntax>())
            mentioned.Add(name.IdentifierToken.Text);
        foreach (ImportDeclarationSyntax import in imports)
        {
            if (import.IsWildcard)
                continue;
            IEnumerable<SyntaxToken> names = import.IsGrouped ? import.ImportedNames : import.PathSegments.TakeLast(1);
            foreach (SyntaxToken name in names)
            {
                if (name.Text.Length == 0 || mentioned.Contains(name.Text))
                    continue;
                yield return new Diagnostic(UnusedImportCode,
                    $"Import '{import.ModuleQualifiedName}.{name.Text}' is not used in this file.",
                    tree.Text.FilePath, name.Span, tree.Text.GetPosition(name.Span.Start)) { Severity = severity };
            }
        }
    }
}
