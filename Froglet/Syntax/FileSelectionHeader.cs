using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>
/// A <c>target jvm</c> or <c>platform android, ios</c> line at the start of a file (FROGLET_SPEC.md §15.4.16): the
/// file belongs to the programs of those targets or platforms only. Read by platform selection, which blanks it.
/// </summary>
public sealed record FileSelectionHeader(SyntaxToken Keyword, IReadOnlyList<SyntaxToken> Names)
{
    /// <summary>Whether it is a <c>target</c> line (else a <c>platform</c> line).</summary>
    public bool IsTarget => Keyword.Text == "target";

    /// <summary>From the word to the last name.</summary>
    public TextSpan Span => TextSpan.FromBounds(Keyword.Span.Start, Names.Count == 0 ? Keyword.Span.End : Names[^1].Span.End);
}
