using System.Text;
using Froglet.Lexing;
using Froglet.Registry.Security;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Registry.Web;

/// <summary>
/// The site's icons: simple 24×24 strokes drawn for frogpkg (no icon set copied), coloured by the text around them.
/// Constant markup, hence <see cref="Html.Raw"/>.
/// </summary>
public static class Icons
{
    private static Html Svg(string paths, string? css = null) =>
        Html.Raw($"<svg class=\"icon{(css is null ? "" : " " + css)}\" viewBox=\"0 0 24 24\" aria-hidden=\"true\" focusable=\"false\">{paths}</svg>");

    public static Html Search => Svg("<circle cx=\"11\" cy=\"11\" r=\"7\"/><path d=\"m20 20-3.5-3.5\"/>");
    public static Html Copy => Svg("<rect x=\"9\" y=\"9\" width=\"12\" height=\"12\" rx=\"2\"/><path d=\"M5 15V5a2 2 0 0 1 2-2h10\"/>", "icon-copy");
    public static Html Done => Svg("<path d=\"M20 6 9 17l-5-5\"/>", "icon-done");
    public static Html Shield => Svg("<path d=\"M12 3 4 6v6c0 5 3.5 8 8 9 4.5-1 8-4 8-9V6z\"/><path d=\"m9 12 2 2 4-4\"/>");
    public static Html ShieldOff => Svg("<path d=\"M12 3 4 6v6c0 5 3.5 8 8 9 4.5-1 8-4 8-9V6z\"/><path d=\"M12 8v5m0 3v.01\"/>");
    public static Html Package => Svg("<path d=\"M21 8 12 3 3 8v8l9 5 9-5z\"/><path d=\"m3 8 9 5 9-5M12 13v8\"/>");
    public static Html Download => Svg("<path d=\"M12 3v12m-5-5 5 5 5-5M5 21h14\"/>");
    public static Html Sun => Svg("<circle cx=\"12\" cy=\"12\" r=\"4\"/><path d=\"M12 2v2m0 16v2M4.9 4.9l1.4 1.4m11.4 11.4 1.4 1.4M2 12h2m16 0h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4\"/>");
    public static Html Moon => Svg("<path d=\"M20 14.5A8 8 0 1 1 9.5 4a6.5 6.5 0 0 0 10.5 10.5z\"/>");
    public static Html Book => Svg("<path d=\"M4 19V5a2 2 0 0 1 2-2h14v16H6a2 2 0 0 0-2 2zm0 0a2 2 0 0 0 2 2h14\"/>");
    public static Html Tag => Svg("<path d=\"M3 12V4h8l10 10-8 8z\"/><circle cx=\"7.5\" cy=\"7.5\" r=\"1.5\"/>");
    public static Html Clock => Svg("<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M12 7v5l3 2\"/>");
    public static Html Alert => Svg("<path d=\"M12 3 2 21h20zM12 10v5m0 3v.01\"/>");
    public static Html Link => Svg("<path d=\"M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1\"/>");
    public static Html User => Svg("<circle cx=\"12\" cy=\"8\" r=\"4\"/><path d=\"M4 21a8 8 0 0 1 16 0\"/>");
    public static Html Key => Svg("<circle cx=\"8\" cy=\"15\" r=\"4\"/><path d=\"m11 12 9-9m-3 3 3 3\"/>");
    public static Html Chevron => Svg("<path d=\"m6 9 6 6 6-6\"/>");

    /// <summary>The frogpkg mark: a frog's face. Its colours come from the theme (classes, never inline style).</summary>
    public static Html Logo => Html.Raw("""
        <svg class="logo" viewBox="0 0 32 32" aria-hidden="true" focusable="false"><rect class="body" x="2" y="10" width="28" height="19" rx="9.5"/><circle class="body" cx="9.5" cy="10" r="6"/><circle class="body" cx="22.5" cy="10" r="6"/><circle class="eye" cx="9.5" cy="10" r="3.2"/><circle class="eye" cx="22.5" cy="10" r="3.2"/><circle class="pupil" cx="10.2" cy="10.4" r="1.5"/><circle class="pupil" cx="23.2" cy="10.4" r="1.5"/><path class="mouth" d="M10 21c3.5 3 8.5 3 12 0"/></svg>
        """);

    /// <summary>A copy button for <paramref name="text"/> (app.js copies the attribute's value; without script it does nothing).</summary>
    public static Html CopyButton(string text, string label = "Copy") =>
        Html.Of($"<button type=\"button\" class=\"btn btn-icon\" data-copy=\"{text}\" aria-label=\"{label}\" title=\"{label}\">{Copy}{Done}</button>");
}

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

    /// <summary>A hash or key id, short, with the whole value in its title and a button that copies it.</summary>
    public static Html Hash(string value, string label = "Copy") =>
        Html.Of($"<span class=\"hash\"><code title=\"{value}\">{Middle(value)}</code>{Icons.CopyButton(value, label)}</span>");
}

/// <summary>
/// Froglet code coloured on the server, with the compiler's own lexer: keywords, strings, numbers, comments, types
/// (capitalised names), functions (a name before '('), punctuation. Every piece of text is HTML-encoded; only the
/// spans are markup. Past <see cref="MaxChars"/>, or if the lexer throws, the code is shown plain.
/// </summary>
public static class FrogletHighlighter
{
    public const int MaxChars = 64 * 1024;

    public static Html Highlight(string code)
    {
        if (code.Length > MaxChars)
            return Html.Encode(code);
        IReadOnlyList<SyntaxToken> tokens;
        try
        {
            tokens = new Lexer(SourceText.From(code)).LexAll();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Html.Encode(code);
        }
        StringBuilder html = new(code.Length * 2);
        int position = 0;
        for (int index = 0; index < tokens.Count; index++)
        {
            SyntaxToken token = tokens[index];
            if (token.Kind == SyntaxKind.EndOfFileToken)
                break;
            int start = Math.Clamp(token.Position, position, code.Length);
            Gap(html, code[position..start]);
            int end = Math.Clamp(start + token.Text.Length, start, code.Length);
            string text = code[start..end];
            string? css = ClassOf(token, Next(tokens, index));
            if (css is null)
                html.Append(Html.Encoder.Encode(text));
            else
                html.Append("<span class=\"").Append(css).Append("\">").Append(Html.Encoder.Encode(text)).Append("</span>");
            position = end;
        }
        Gap(html, code[position..]);
        return Html.Raw(html.ToString());
    }

    private static SyntaxToken? Next(IReadOnlyList<SyntaxToken> tokens, int index) => index + 1 < tokens.Count ? tokens[index + 1] : null;

    internal static string? ClassOf(SyntaxToken token, SyntaxToken? next)
    {
        SyntaxKind kind = token.Kind;
        string name = kind.ToString();
        if (name.EndsWith("Keyword", StringComparison.Ordinal))
            return "tok-kw";
        if (kind is SyntaxKind.StringToken or SyntaxKind.InterpolatedStringToken)
            return "tok-str";
        if (kind is SyntaxKind.NumberToken or SyntaxKind.UnitNumberToken)   // 1s, 12px: numbers too
            return "tok-num";
        if (kind == SyntaxKind.IdentifierToken)
        {
            if (next?.Kind == SyntaxKind.OpenParenthesisToken)
                return "tok-fn";
            return token.Text.Length > 0 && char.IsUpper(token.Text[0]) ? "tok-type" : null;
        }
        return name.EndsWith("Token", StringComparison.Ordinal) && kind != SyntaxKind.BadToken ? "tok-punct" : null;
    }

    /// <summary>What lies between tokens: whitespace and comments (<c>//</c> to the end of the line, <c>/* … */</c>).</summary>
    private static void Gap(StringBuilder html, string gap)
    {
        int index = 0;
        while (index < gap.Length)
        {
            int line = gap.IndexOf("//", index, StringComparison.Ordinal);
            int block = gap.IndexOf("/*", index, StringComparison.Ordinal);
            int start = line < 0 ? block : block < 0 ? line : Math.Min(line, block);
            if (start < 0)
            {
                html.Append(Html.Encoder.Encode(gap[index..]));
                return;
            }
            html.Append(Html.Encoder.Encode(gap[index..start]));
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
            html.Append("<span class=\"tok-com\">").Append(Html.Encoder.Encode(gap[start..end])).Append("</span>");
            index = end;
        }
    }
}
