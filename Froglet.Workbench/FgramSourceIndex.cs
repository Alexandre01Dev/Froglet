using Froglet.Text;

namespace Froglet.Workbench;

/// <summary>UTF-16 offsets into one grammar. Structurally equal expressions can occur at different positions.</summary>
public sealed class FgramSourceIndex
{
    public Dictionary<Expression, TextSpan> Elements { get; } = new(ReferenceEqualityComparer.Instance);
    public Dictionary<string, TextSpan> Patterns { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, TextSpan> Templates { get; } = new(StringComparer.Ordinal);
    public int TokensEnd { get; internal set; } = -1;
    public int RulesEnd { get; internal set; } = -1;
}
