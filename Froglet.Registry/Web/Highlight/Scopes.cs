namespace Froglet.Registry.Web.Highlight;

/// <summary>The kinds of coloured text the site has a colour for, in light and dark (site.moss, style tok).</summary>
public enum TokenKind : byte
{
    Plain, Keyword, String, Number, Comment, Type, Function, Punct, Constant, Heading, Strong, Emphasis, Deleted,
}

/// <summary>
/// A TextMate scope name (string.quoted.double.json, entity.name.function.rust...) reduced to the kind the site
/// colours it as. A scope with no kind of its own (meta.*, variable.other...) keeps the kind of the scope around it;
/// meta.embedded, source.* and text.* start again from plain (code inside Markdown or a template string).
/// </summary>
public static class Scopes
{
    public static string NameOf(TokenKind kind) => kind switch
    {
        TokenKind.Plain => "",
        TokenKind.Keyword => "keyword",
        TokenKind.String => "string",
        TokenKind.Number => "number",
        TokenKind.Comment => "comment",
        TokenKind.Type => "type",
        TokenKind.Function => "function",
        TokenKind.Punct => "punct",
        TokenKind.Constant => "constant",
        TokenKind.Heading => "heading",
        TokenKind.Strong => "strong",
        TokenKind.Emphasis => "emphasis",
        TokenKind.Deleted => "deleted",
        _ => "",
    };

    /// <summary>The kind of text under <paramref name="names"/> (one or more scopes, space-separated) inside <paramref name="outer"/>.</summary>
    public static TokenKind KindOf(string? names, TokenKind outer)
    {
        if (string.IsNullOrEmpty(names))
            return outer;
        TokenKind kind = outer;
        foreach (string scope in names.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            kind = One(scope, kind);
        return kind;
    }

    private static bool Is(string scope, string prefix) =>
        scope.StartsWith(prefix, StringComparison.Ordinal) && (scope.Length == prefix.Length || scope[prefix.Length] == '.');

    private static TokenKind One(string scope, TokenKind outer)
    {
        if (Is(scope, "comment") || Is(scope, "punctuation.definition.comment"))
            return TokenKind.Comment;
        if (Is(scope, "meta.embedded") || Is(scope, "source") || Is(scope, "text"))
            return TokenKind.Plain;
        if (Is(scope, "punctuation"))   // a string's quotes stay string, a heading's '#' heading
            return outer == TokenKind.Plain ? (Is(scope, "punctuation.definition.string") ? TokenKind.String : TokenKind.Punct) : outer;
        if (Is(scope, "string.other.link") || Is(scope, "markup.underline.link"))
            return TokenKind.Function;
        if (Is(scope, "string") || Is(scope, "markup.inline.raw") || Is(scope, "markup.raw") || Is(scope, "markup.fenced_code") || Is(scope, "markup.inserted"))
            return TokenKind.String;
        if (Is(scope, "constant.numeric"))
            return TokenKind.Number;
        if (Is(scope, "constant") || Is(scope, "support.constant"))
            return TokenKind.Constant;
        if (Is(scope, "keyword.operator"))
            return TokenKind.Punct;
        if (Is(scope, "keyword") || Is(scope, "storage") || Is(scope, "entity.name.tag") || Is(scope, "variable.language"))
            return TokenKind.Keyword;
        if (Is(scope, "entity.name.function") || Is(scope, "support.function"))
            return TokenKind.Function;
        if (Is(scope, "entity.name.section") || Is(scope, "markup.heading"))
            return TokenKind.Heading;
        if (Is(scope, "entity.name") || Is(scope, "support.type") || Is(scope, "support.class") || Is(scope, "entity.other.inherited-class")
            || Is(scope, "entity.other.attribute-name"))
            return TokenKind.Type;
        if (Is(scope, "markup.bold"))
            return TokenKind.Strong;
        if (Is(scope, "markup.italic"))
            return TokenKind.Emphasis;
        if (Is(scope, "markup.quote"))
            return TokenKind.Comment;
        if (Is(scope, "markup.deleted"))
            return TokenKind.Deleted;
        return outer;
    }
}
