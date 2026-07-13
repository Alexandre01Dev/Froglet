using Froglet.Diagnostics;
using Froglet.Parsing;
using Froglet.Text;

namespace Froglet.Syntax;

public sealed class SyntaxTree
{
    private SyntaxTree(SourceText text, CompilationUnitSyntax root, IReadOnlyList<Diagnostic> diagnostics)
    {
        Text = text;
        Root = root;
        Diagnostics = diagnostics;
    }

    public SourceText Text { get; }

    public CompilationUnitSyntax Root { get; }

    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    public static SyntaxTree Parse(string text, string filePath = "<memory>") =>
        Parse(SourceText.From(text, filePath));

    public static SyntaxTree Parse(SourceText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Parser parser = new(text);
        CompilationUnitSyntax root = parser.ParseCompilationUnit();
        return new SyntaxTree(text, root, parser.Diagnostics.ToArray());
    }
}
