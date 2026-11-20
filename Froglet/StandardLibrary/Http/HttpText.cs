using System.Text;

namespace Froglet.StandardLibrary.Http;

/// <summary>The text rules HTTP imposes: tokens, header values, percent-encoding, forms and HTML escaping.</summary>
internal static class HttpText
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Whether <paramref name="value"/> is an RFC 9110 token, the grammar of methods and header names.</summary>
    public static bool IsToken(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
            return false;
        foreach (char character in value)
        {
            if (!IsTokenCharacter(character))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Whether a response header value is safe to write: visible ASCII, spaces and tabs only. Refusing CR and LF is
    /// what keeps a script from splitting the response; refusing the rest keeps the bytes unambiguous.
    /// </summary>
    public static bool IsSafeHeaderValue(ReadOnlySpan<char> value)
    {
        foreach (char character in value)
        {
            if (character != '\t' && (character < 0x20 || character > 0x7E))
                return false;
        }

        return true;
    }

    /// <summary>Whether a received header value holds no control character other than a tab.</summary>
    public static bool IsValidReceivedHeaderValue(ReadOnlySpan<char> value)
    {
        foreach (char character in value)
        {
            if ((character < 0x20 && character != '\t') || character == 0x7F)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Decodes percent-escapes as UTF-8; with <paramref name="plusIsSpace"/>, as a form does, '+' is a space.
    /// </summary>
    /// <returns><see langword="false"/> for a malformed escape or bytes that are not UTF-8.</returns>
    public static bool TryPercentDecode(ReadOnlySpan<char> value, bool plusIsSpace, out string decoded)
    {
        if (value.IndexOfAny('%', '+') < 0)
        {
            decoded = value.ToString();
            return true;
        }

        byte[] bytes = new byte[Encoding.UTF8.GetMaxByteCount(value.Length)];
        int length = 0;
        int index = 0;
        while (index < value.Length)
        {
            char character = value[index];
            if (character == '%')
            {
                if (index + 2 >= value.Length ||
                    !TryHexDigit(value[index + 1], out int high) ||
                    !TryHexDigit(value[index + 2], out int low))
                {
                    decoded = string.Empty;
                    return false;
                }

                bytes[length++] = (byte)((high << 4) | low);
                index += 3;
            }
            else if (character == '+' && plusIsSpace)
            {
                bytes[length++] = (byte)' ';
                index++;
            }
            else
            {
                // Encode a whole run of literal characters at once, so a surrogate pair stays one code point.
                int end = index + 1;
                while (end < value.Length && value[end] != '%' && !(plusIsSpace && value[end] == '+'))
                    end++;
                length += Encoding.UTF8.GetBytes(value[index..end], bytes.AsSpan(length));
                index = end;
            }
        }

        try
        {
            decoded = StrictUtf8.GetString(bytes, 0, length);
            return true;
        }
        catch (DecoderFallbackException)
        {
            decoded = string.Empty;
            return false;
        }
    }

    /// <summary>
    /// Parses <c>application/x-www-form-urlencoded</c> text, the shape of a query string and of a posted form.
    /// When a name repeats, the first value is kept.
    /// </summary>
    /// <returns><see langword="false"/> when a pair is not validly percent-encoded.</returns>
    public static bool TryParseForm(ReadOnlySpan<char> text, out List<KeyValuePair<string, string>> pairs)
    {
        pairs = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        while (!text.IsEmpty)
        {
            int separator = text.IndexOf('&');
            ReadOnlySpan<char> pair = separator < 0 ? text : text[..separator];
            text = separator < 0 ? [] : text[(separator + 1)..];
            if (pair.IsEmpty)
                continue;

            int equals = pair.IndexOf('=');
            ReadOnlySpan<char> rawName = equals < 0 ? pair : pair[..equals];
            ReadOnlySpan<char> rawValue = equals < 0 ? [] : pair[(equals + 1)..];
            if (!TryPercentDecode(rawName, plusIsSpace: true, out string name) ||
                !TryPercentDecode(rawValue, plusIsSpace: true, out string value))
            {
                return false;
            }

            if (seen.Add(name))
                pairs.Add(new KeyValuePair<string, string>(name, value));
        }

        return true;
    }

    /// <summary>Escapes the five characters that let text change the meaning of HTML around it.</summary>
    public static string EscapeHtml(string text)
    {
        if (text.AsSpan().IndexOfAny("&<>\"'") < 0)
            return text;

        StringBuilder builder = new(text.Length + 16);
        foreach (char character in text)
        {
            builder.Append(character switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&#39;",
                _ => null
            } ?? character.ToString());
        }

        return builder.ToString();
    }

    /// <summary>The media type of a <c>Content-Type</c> value, lowercased and without its parameters.</summary>
    public static string MediaType(string? contentType)
    {
        if (string.IsNullOrEmpty(contentType))
            return string.Empty;
        int semicolon = contentType.IndexOf(';');
        return (semicolon < 0 ? contentType : contentType[..semicolon]).Trim().ToLowerInvariant();
    }

    /// <summary>The standard reason phrase of a status code, or a generic one for codes without a name.</summary>
    public static string ReasonPhrase(int status) => status switch
    {
        100 => "Continue",
        200 => "OK",
        201 => "Created",
        202 => "Accepted",
        204 => "No Content",
        301 => "Moved Permanently",
        302 => "Found",
        303 => "See Other",
        304 => "Not Modified",
        307 => "Temporary Redirect",
        308 => "Permanent Redirect",
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        408 => "Request Timeout",
        409 => "Conflict",
        410 => "Gone",
        411 => "Length Required",
        413 => "Content Too Large",
        414 => "URI Too Long",
        415 => "Unsupported Media Type",
        417 => "Expectation Failed",
        422 => "Unprocessable Content",
        429 => "Too Many Requests",
        431 => "Request Header Fields Too Large",
        500 => "Internal Server Error",
        501 => "Not Implemented",
        502 => "Bad Gateway",
        503 => "Service Unavailable",
        505 => "HTTP Version Not Supported",
        >= 200 and < 300 => "Success",
        >= 300 and < 400 => "Redirection",
        >= 400 and < 500 => "Client Error",
        _ => "Server Error"
    };

    private static bool IsTokenCharacter(char character) =>
        character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or
            '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or '-' or '.' or '^' or '_' or '`' or '|' or '~';

    private static bool TryHexDigit(char character, out int value)
    {
        value = character switch
        {
            >= '0' and <= '9' => character - '0',
            >= 'a' and <= 'f' => character - 'a' + 10,
            >= 'A' and <= 'F' => character - 'A' + 10,
            _ => -1
        };
        return value >= 0;
    }
}
