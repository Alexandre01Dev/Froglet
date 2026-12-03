using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;

namespace Froglet.Registry.Security;

/// <summary>
/// A fragment of HTML the registry trusts: its own markup, or text that went through <see cref="Encode"/> or
/// <see cref="SafeMarkdown"/>. Pages are written with <see cref="Of"/>, whose holes are <b>encoded unless they are
/// already <see cref="Html"/></b> — so a string that reaches a page without going through an encoder is text, never
/// markup, and an XSS needs a deliberate <see cref="Raw"/>, which only constant markup uses.
/// </summary>
public readonly struct Html
{
    private readonly string? _value;

    private Html(string value) => _value = value;

    public static Html Empty => new("");

    /// <summary>Markup written by the registry itself. Never pass untrusted text here.</summary>
    public static Html Raw(string trustedMarkup) => new(trustedMarkup);

    /// <summary>Text made safe for an element's content or a double-quoted attribute value.</summary>
    public static Html Encode(string? text) => new(Encoder.Encode(text ?? ""));

    /// <summary>A page fragment: string holes are encoded, <see cref="Html"/> holes kept.</summary>
    public static Html Of([InterpolatedStringHandlerArgument] ref Builder builder) => builder.ToHtml();

    /// <summary>Joins fragments.</summary>
    public static Html Join(IEnumerable<Html> parts)
    {
        StringBuilder text = new();
        foreach (Html part in parts)
            text.Append(part.ToString());
        return new Html(text.ToString());
    }

    public override string ToString() => _value ?? "";

    /// <summary>
    /// The encoder: every character outside basic Latin letters and digits that matters in HTML (&amp; &lt; &gt;
    /// " ' and the backtick) is a character reference, and so is anything outside the Basic Latin range.
    /// </summary>
    internal static readonly HtmlEncoder Encoder = HtmlEncoder.Default;

    /// <summary>Encodes the holes of <see cref="Of"/>.</summary>
    [InterpolatedStringHandler]
    public ref struct Builder
    {
        private readonly StringBuilder _text;

        public Builder(int literalLength, int formattedCount) => _text = new StringBuilder(literalLength + formattedCount * 16);

        public void AppendLiteral(string literal) => _text.Append(literal);

        public void AppendFormatted(Html html) => _text.Append(html.ToString());

        public void AppendFormatted(string? text) => _text.Append(Encoder.Encode(text ?? ""));

        public void AppendFormatted(int value) => _text.Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture));

        public void AppendFormatted(long value) => _text.Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture));

        public void AppendFormatted<T>(T value) => _text.Append(Encoder.Encode(
            Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? ""));

        public void AppendFormatted<T>(T value, string? format) where T : IFormattable =>
            _text.Append(Encoder.Encode(value.ToString(format, System.Globalization.CultureInfo.InvariantCulture)));

        internal Html ToHtml() => Raw(_text.ToString());
    }
}

/// <summary>URLs that can be placed in an <c>href</c> or <c>src</c> attribute.</summary>
public static class SafeUrl
{
    /// <summary>
    /// An absolute <c>http</c> or <c>https</c> URL from untrusted text (a manifest's upstream, a README link), or
    /// null: <c>javascript:</c>, <c>data:</c>, <c>vbscript:</c>, protocol-relative <c>//host</c>, URLs with control
    /// characters or credentials, and anything that does not parse are refused.
    /// </summary>
    public static string? External(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2048)
            return null;
        string trimmed = text.Trim();
        if (trimmed.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            return null;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
            return null;
        if (uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0 || uri.Host.Length == 0)
            return null;
        return uri.AbsoluteUri;
    }

    /// <summary>A path inside the registry made of encoded segments: <c>/packages/json/1.0.0</c>.</summary>
    public static string Path(params string[] segments) =>
        "/" + string.Join('/', segments.Select(Uri.EscapeDataString));
}
