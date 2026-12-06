namespace Froglet.StandardLibrary.Dom.Server;

/// <summary>
/// The selectors a server document answers (<c>querySelectorAll</c>, <c>closest</c>, <c>matches</c>): a list of
/// complex selectors (<c>,</c>), each compound selectors joined by descendant (space) or child (<c>&gt;</c>)
/// combinators; a compound is a tag or <c>*</c>, <c>#id</c>, <c>.class</c>, <c>[name]</c>, <c>[name=value]</c>
/// (quoted or not). Anything else is refused: a server page is the compiler's own code and std.ui's.
/// </summary>
public sealed class FletServerSelector
{
    private sealed record Compound(string? Tag, List<(string Kind, string Name, string? Value)> Tests);

    private readonly List<List<(char Combinator, Compound Compound)>> _alternatives;

    private FletServerSelector(List<List<(char, Compound)>> alternatives) => _alternatives = alternatives;

    /// <summary>Reads <paramref name="text"/>; throws <see cref="InvalidOperationException"/> on a selector it does not take.</summary>
    public static FletServerSelector Parse(string text)
    {
        List<List<(char, Compound)>> alternatives = [];
        foreach (string part in text.Split(','))
        {
            List<(char, Compound)> chain = [];
            char combinator = ' ';
            int position = 0;
            string selector = part.Trim();
            if (selector.Length == 0)
                throw new InvalidOperationException($"'{text}' is not a selector.");
            while (position < selector.Length)
            {
                if (selector[position] == ' ')
                {
                    position++;
                    continue;
                }
                if (selector[position] == '>')
                {
                    combinator = '>';
                    position++;
                    continue;
                }
                chain.Add((combinator, ReadCompound(selector, ref position, text)));
                combinator = ' ';
            }
            alternatives.Add(chain);
        }
        return new FletServerSelector(alternatives);
    }

    private static Compound ReadCompound(string selector, ref int position, string text)
    {
        string? tag = null;
        List<(string, string, string?)> tests = [];
        int start = position;
        while (position < selector.Length && (char.IsAsciiLetterOrDigit(selector[position]) || selector[position] is '-' or '*'))
            position++;
        if (position > start)
            tag = selector[start..position] == "*" ? null : selector[start..position];
        while (position < selector.Length && selector[position] is not (' ' or '>'))
        {
            char kind = selector[position++];
            if (kind is '#' or '.')
            {
                int nameStart = position;
                while (position < selector.Length && (char.IsAsciiLetterOrDigit(selector[position]) || selector[position] is '-' or '_'))
                    position++;
                tests.Add((kind == '#' ? "id" : "class", selector[nameStart..position], null));
                continue;
            }
            if (kind == '[')
            {
                int close = selector.IndexOf(']', position);
                if (close < 0)
                    throw new InvalidOperationException($"'{text}' is not a selector.");
                string inside = selector[position..close];
                position = close + 1;
                int equals = inside.IndexOf('=');
                if (equals < 0)
                {
                    tests.Add(("has", inside.Trim(), null));
                }
                else
                {
                    string value = inside[(equals + 1)..].Trim();
                    if (value.Length >= 2 && value[0] is '"' or '\'' && value[^1] == value[0])
                        value = value[1..^1];
                    tests.Add(("equals", inside[..equals].Trim(), value));
                }
                continue;
            }
            throw new InvalidOperationException($"'{text}' is a selector a server page does not take.");
        }
        return new Compound(tag, tests);
    }

    /// <summary>Whether <paramref name="element"/> matches.</summary>
    public bool Matches(FletServerNode element) =>
        element.Kind == FletServerNodeKind.Element && _alternatives.Any(chain => MatchesChain(element, chain, chain.Count - 1));

    /// <summary>The descendants of <paramref name="root"/> that match, in document order.</summary>
    public IEnumerable<FletServerNode> All(FletServerNode root) => root.Descendants().Where(Matches);

    private static bool MatchesChain(FletServerNode element, List<(char Combinator, Compound Compound)> chain, int index)
    {
        if (!MatchesCompound(element, chain[index].Compound))
            return false;
        if (index == 0)
            return true;
        if (chain[index].Combinator == '>')
            return element.Parent is { Kind: FletServerNodeKind.Element } parent && MatchesChain(parent, chain, index - 1);
        for (FletServerNode? ancestor = element.Parent; ancestor is { Kind: FletServerNodeKind.Element }; ancestor = ancestor.Parent)
        {
            if (MatchesChain(ancestor, chain, index - 1))
                return true;
        }
        return false;
    }

    private static bool MatchesCompound(FletServerNode element, Compound compound)
    {
        if (compound.Tag is { } tag && !string.Equals(element.Name, tag, element.IsSvg ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
            return false;
        foreach ((string kind, string name, string? value) in compound.Tests)
        {
            bool ok = kind switch
            {
                "id" => element.GetAttribute("id") == name,
                "class" => element.Classes.Contains(name),
                "has" => element.GetAttribute(name) is not null,
                _ => element.GetAttribute(name) == value
            };
            if (!ok)
                return false;
        }
        return true;
    }
}
