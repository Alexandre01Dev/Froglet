using Froglet.Diagnostics;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Extensions;

internal sealed partial class FletModulePolicy
{
    private readonly Dictionary<string, List<(string Name, TextSpan Span)>> _blocks = new(StringComparer.Ordinal);

    private void AddRestriction(SourceText source, string name, int start, int end)
    {
        if (!_blocks.TryGetValue(source.FilePath, out var blocks))
            _blocks[source.FilePath] = blocks = [];
        blocks.Add((name, TextSpan.FromBounds(start, end)));
    }

    internal IEnumerable<string> DisabledAt(string path, int offset)
    {
        if (_blocks.TryGetValue(path, out var blocks))
            foreach (var (name, span) in blocks)
                if (offset >= span.Start && offset <= span.End)
                    yield return name;
    }

    private int OriginalPosition(SourceText source, int offset) =>
        Maps.TryGetValue(source.FilePath, out var map) && map.TryMapToSource(new(offset, 0), out var span)
            ? span.Start : offset;

    // Inspect extension nodes before lowering so a generated loop cannot trigger a source-only restriction.
    public void CheckBlocks(SyntaxTree tree, DiagnosticBag diagnostics)
    {
        var source = tree.Text;
        if (!_blocks.ContainsKey(source.FilePath))
            return;
        foreach (var node in tree.Root.DescendantsAndSelf())
        {
            (SyntaxToken? head, string? feature) = node switch
            {
                ExtensionDeclarationSyntax d => (d.KeywordToken, d.FeatureName),
                ExtensionExpressionSyntax e => (e.KeywordToken, e.FeatureName),
                AnnotationStatementSyntax a => (a.AtToken, a.QualifiedName),
                _ => ((SyntaxToken?)null, (string?)null)
            };
            if (head is null)
                continue;
            var denied = DisabledAt(source.FilePath, OriginalPosition(source, head.Position));
            if (denied.Any(name => name == feature || name == head.Text))
                diagnostics.Report("FLET1759", $"'{feature}' is disabled in this block.", source, head.Span);
        }
    }
}
