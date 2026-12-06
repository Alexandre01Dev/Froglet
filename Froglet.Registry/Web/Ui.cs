using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Registry.Web;

/// <summary>Long identifiers shown short.</summary>
public static class Truncate
{
    /// <summary>
    /// <paramref name="value"/> with its middle replaced by "…" when it is longer than <paramref name="head"/> +
    /// <paramref name="tail"/> + 1 characters: <c>sha256:0aeb89bd…c3fa1e</c>. A <c>scheme:</c> prefix is kept whole.
    /// </summary>
    public static string Middle(string value, int head = 8, int tail = 6)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(head);
        ArgumentOutOfRangeException.ThrowIfNegative(tail);
        int colon = value.IndexOf(':');
        string prefix = colon is > 0 and < 12 ? value[..(colon + 1)] : "";
        string body = value[prefix.Length..];
        if (body.Length <= head + tail + 1)
            return value;
        return prefix + body[..head] + "…" + body[^tail..];
    }
}

/// <summary>
/// Froglet code coloured on the server, with the compiler's own lexer: keywords, strings, numbers, comments, types
/// (capitalised names), functions (a name before '('), punctuation. <see cref="Tokens"/> gives the pieces as text with
/// their kind; the pages write each as a text node, in a span of the kind's class. Past <see cref="MaxChars"/>, or if
/// the lexer throws, the code is one plain piece.
/// </summary>
public static class FrogletHighlighter
{
    public const int MaxChars = 64 * 1024;

    /// <summary>The code cut into pieces of a kind (keyword, string, number, comment, type, function, punct, or "" for plain).</summary>
    public static IReadOnlyList<SiteModels.Token> Tokens(string code)
    {
        List<SiteModels.Token> pieces = [];
        if (code.Length > MaxChars)
            return Plain(pieces, code);
        IReadOnlyList<SyntaxToken> tokens;
        try
        {
            tokens = new Lexer(SourceText.From(code)).LexAll();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Plain(pieces, code);
        }
        int position = 0;
        for (int index = 0; index < tokens.Count; index++)
        {
            SyntaxToken token = tokens[index];
            if (token.Kind == SyntaxKind.EndOfFileToken)
                break;
            int start = Math.Clamp(token.Position, position, code.Length);
            Gap(pieces, code[position..start]);
            int end = Math.Clamp(start + token.Text.Length, start, code.Length);
            Add(pieces, KindOf(token, Next(tokens, index)) ?? "", code[start..end]);
            position = end;
        }
        Gap(pieces, code[position..]);
        return pieces;
    }

    private static IReadOnlyList<SiteModels.Token> Plain(List<SiteModels.Token> pieces, string code)
    {
        Add(pieces, "", code);
        return pieces;
    }

    /// <summary>A piece, joined to the one before when both are of the same kind.</summary>
    private static void Add(List<SiteModels.Token> pieces, string kind, string text)
    {
        if (text.Length == 0)
            return;
        if (pieces.Count > 0 && pieces[^1].K == kind && kind.Length == 0)
            pieces[^1] = pieces[^1] with { T = pieces[^1].T + text };
        else
            pieces.Add(new SiteModels.Token(kind, text));
    }

    /// <summary>The class froglet-code.js gives a kind of piece (the editor colours as the page does).</summary>
    internal static string ClassOfKind(string kind) => kind switch
    {
        "keyword" => "tok-kw",
        "string" => "tok-str",
        "number" => "tok-num",
        "comment" => "tok-com",
        "type" => "tok-type",
        "function" => "tok-fn",
        _ => "tok-punct",
    };

    private static SyntaxToken? Next(IReadOnlyList<SyntaxToken> tokens, int index) => index + 1 < tokens.Count ? tokens[index + 1] : null;

    internal static string? ClassOf(SyntaxToken token, SyntaxToken? next) => KindOf(token, next) is { } kind ? ClassOfKind(kind) : null;

    internal static string? KindOf(SyntaxToken token, SyntaxToken? next)
    {
        SyntaxKind kind = token.Kind;
        string name = kind.ToString();
        if (name.EndsWith("Keyword", StringComparison.Ordinal))
            return "keyword";
        if (kind is SyntaxKind.StringToken or SyntaxKind.InterpolatedStringToken)
            return "string";
        if (kind is SyntaxKind.NumberToken or SyntaxKind.UnitNumberToken)   // 1s, 12px: numbers too
            return "number";
        if (kind == SyntaxKind.IdentifierToken)
        {
            if (next?.Kind == SyntaxKind.OpenParenthesisToken)
                return "function";
            return token.Text.Length > 0 && char.IsUpper(token.Text[0]) ? "type" : null;
        }
        return name.EndsWith("Token", StringComparison.Ordinal) && kind != SyntaxKind.BadToken ? "punct" : null;
    }

    /// <summary>What lies between tokens: whitespace and comments (<c>//</c> to the end of the line, <c>/* … */</c>).</summary>
    private static void Gap(List<SiteModels.Token> pieces, string gap)
    {
        int index = 0;
        while (index < gap.Length)
        {
            int line = gap.IndexOf("//", index, StringComparison.Ordinal);
            int block = gap.IndexOf("/*", index, StringComparison.Ordinal);
            int start = line < 0 ? block : block < 0 ? line : Math.Min(line, block);
            if (start < 0)
            {
                Add(pieces, "", gap[index..]);
                return;
            }
            Add(pieces, "", gap[index..start]);
            int end;
            if (start == line)
            {
                int newline = gap.IndexOf('\n', start);
                end = newline < 0 ? gap.Length : newline;
            }
            else
            {
                int close = gap.IndexOf("*/", start + 2, StringComparison.Ordinal);
                end = close < 0 ? gap.Length : close + 2;
            }
            Add(pieces, "comment", gap[start..end]);
            index = end;
        }
    }
}
