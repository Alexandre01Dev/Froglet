using System.Text.RegularExpressions;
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
        // A caller can use another lexer or hide a name in a string interpolation.
        foreach (Match match in Regex.Matches(source.ToString(), @"__fl[0-9]+", RegexOptions.NonBacktracking))
            _reserved.Add(match.Value);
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
