using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Extensions;

/// <summary>One allocator per module. A key belongs to a single expansion, never to the spelling at the call site.</summary>
internal sealed class FletFreshNames
{
    private readonly HashSet<string> _reserved = new(StringComparer.Ordinal);
    private readonly Dictionary<object, Dictionary<string, string>> _names = new(ReferenceEqualityComparer.Instance);
    private int _next;

    public FletFreshNames(SourceText source)
    {
        foreach (SyntaxToken token in new Lexer(source).LexAll())
            if (token.Kind == SyntaxKind.IdentifierToken)
                _reserved.Add(token.Text);
    }

    public string Local(object scope, string key)
    {
        if (!_names.TryGetValue(scope, out var names))
            _names.Add(scope, names = new(StringComparer.Ordinal));
        if (!names.TryGetValue(key, out string? name))
        {
            do name = $"__fl{_next++}";
            while (!_reserved.Add(name));
            names.Add(key, name);
        }
        return name;
    }

    // Only literal templates can ask for a fresh identifier. Captures are always caller-owned.
    public string Template(object scope, string name) =>
        name.StartsWith("__local_", StringComparison.Ordinal) ? Local(scope, name) : name;
}
