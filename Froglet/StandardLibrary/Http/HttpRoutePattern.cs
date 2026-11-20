namespace Froglet.StandardLibrary.Http;

/// <summary>
/// A route path such as <c>/frogs/{name}</c>: literal segments compared exactly, and <c>{name}</c> segments that
/// capture one non-empty decoded segment. A trailing slash is not significant, on either side.
/// </summary>
internal sealed class HttpRoutePattern
{
    private readonly string?[] _literals;
    private readonly string?[] _parameters;

    private HttpRoutePattern(string text, string?[] literals, string?[] parameters)
    {
        Text = text;
        _literals = literals;
        _parameters = parameters;
    }

    public string Text { get; }

    /// <summary>Parses a pattern, or explains in <paramref name="error"/> why it is not one.</summary>
    public static HttpRoutePattern? TryParse(string text, out string error)
    {
        error = string.Empty;
        if (text.Length == 0 || text[0] != '/')
        {
            error = "A route path starts with '/'.";
            return null;
        }

        string[] pieces = text.Length == 1 ? [] : text[1..].TrimEnd('/').Split('/');
        string?[] literals = new string?[pieces.Length];
        string?[] parameters = new string?[pieces.Length];
        HashSet<string> names = new(StringComparer.Ordinal);
        for (int index = 0; index < pieces.Length; index++)
        {
            string piece = pieces[index];
            if (piece.Length == 0)
            {
                error = "A route path cannot contain an empty segment ('//').";
                return null;
            }

            if (piece[0] == '{')
            {
                string name = piece.Length > 2 && piece[^1] == '}' ? piece[1..^1] : string.Empty;
                if (!IsIdentifier(name))
                {
                    error = $"Route parameter '{piece}' must look like '{{name}}'.";
                    return null;
                }
                if (!names.Add(name))
                {
                    error = $"Route parameter '{name}' appears twice.";
                    return null;
                }

                parameters[index] = name;
            }
            else
            {
                if (piece.Contains('{') || piece.Contains('}') || piece.Contains('?') || piece.Contains('#'))
                {
                    error = $"Route segment '{piece}' mixes text and parameter syntax.";
                    return null;
                }

                literals[index] = piece;
            }
        }

        return new HttpRoutePattern(text, literals, parameters);
    }

    /// <summary>Matches decoded request segments, returning the captured parameters, or null.</summary>
    public Dictionary<string, string>? Match(string[] segments)
    {
        if (segments.Length != _literals.Length)
            return null;

        Dictionary<string, string>? captured = null;
        for (int index = 0; index < segments.Length; index++)
        {
            if (_literals[index] is { } literal)
            {
                if (!string.Equals(literal, segments[index], StringComparison.Ordinal))
                    return null;
            }
            else
            {
                if (segments[index].Length == 0)
                    return null;
                captured ??= new Dictionary<string, string>(StringComparer.Ordinal);
                captured[_parameters[index]!] = segments[index];
            }
        }

        return captured ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    private static bool IsIdentifier(string value) =>
        value.Length > 0 &&
        (char.IsAsciiLetter(value[0]) || value[0] == '_') &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
}
