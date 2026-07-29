namespace Froglet.LanguageServer.Documents;

/// <summary>How an LSP client counts the <c>character</c> field of a position.</summary>
/// <remarks>
/// LSP 3.17 made this negotiable. The default is UTF-16 and every client supports it, so
/// UTF-16 is what the server falls back to when the client says nothing.
/// </remarks>
public enum PositionEncoding
{
    /// <summary>Characters are UTF-16 code units — the protocol default.</summary>
    Utf16,

    /// <summary>Characters are UTF-8 bytes.</summary>
    Utf8,

    /// <summary>Characters are Unicode code points.</summary>
    Utf32,
}

/// <summary>Wire names of <see cref="PositionEncoding"/>, as they appear in the protocol.</summary>
public static class PositionEncodingNames
{
    public const string Utf16 = "utf-16";
    public const string Utf8 = "utf-8";
    public const string Utf32 = "utf-32";

    public static string ToWire(PositionEncoding encoding) => encoding switch
    {
        PositionEncoding.Utf8 => Utf8,
        PositionEncoding.Utf32 => Utf32,
        _ => Utf16,
    };

    /// <summary>
    /// Picks the encoding to use given what the client offered, in the client's own order of
    /// preference. Anything unrecognised is ignored rather than refused.
    /// </summary>
    public static PositionEncoding Negotiate(IEnumerable<string>? clientEncodings)
    {
        if (clientEncodings is null)
            return PositionEncoding.Utf16;

        foreach (string candidate in clientEncodings)
        {
            switch (candidate)
            {
                case Utf8:
                    return PositionEncoding.Utf8;
                case Utf16:
                    return PositionEncoding.Utf16;
                case Utf32:
                    return PositionEncoding.Utf32;
            }
        }

        return PositionEncoding.Utf16;
    }
}
