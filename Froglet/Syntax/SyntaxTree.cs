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

    /// <summary>True when the file starts with a <c>strict;</c> header (no semantics yet).</summary>
    public bool IsStrict => Root.IsStrict;

    public static SyntaxTree Parse(string text, string filePath = "<memory>") =>
        Parse(SourceText.From(text, filePath));

    public static SyntaxTree Parse(SourceText text) => Parse(text, extensions: null);

    /// <summary>
    /// Parses with an optional registry of activated JSON-declared syntax extensions. The base
    /// grammar is unchanged; the registry only adds identifier-led forms at controlled positions.
    /// </summary>
    public static SyntaxTree Parse(SourceText text, Froglet.Extensions.FletActiveSyntaxSet? extensions)
    {
        ArgumentNullException.ThrowIfNull(text);
        Parser parser = new(text, extensions);
        CompilationUnitSyntax root = parser.ParseCompilationUnit();
        return new SyntaxTree(text, root, parser.Diagnostics.ToArray());
    }

    /// <summary>Wraps a lowered root over the original text; used by the extension lowering pass.</summary>
    internal static SyntaxTree FromLoweredRoot(
        SourceText text,
        CompilationUnitSyntax root,
        IReadOnlyList<Diagnostic> diagnostics) => new(text, root, diagnostics);
}
