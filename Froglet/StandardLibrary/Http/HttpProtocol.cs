using System.Globalization;
using System.Text;

namespace Froglet.StandardLibrary.Http;

/// <summary>A request the server refuses itself, with the status that says why.</summary>
internal sealed class HttpProtocolException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>A parsed request line and header block, checked against the server limits.</summary>
internal sealed class HttpRequestHead
{
    public required string Method { get; init; }

    public required string Target { get; init; }

    /// <summary>The percent-decoded path, without the query.</summary>
    public required string Path { get; init; }

    /// <summary>The path's segments, each decoded on its own so an encoded '/' stays inside its segment.</summary>
    public required string[] PathSegments { get; init; }

    public required IReadOnlyList<KeyValuePair<string, string>> Query { get; init; }

    /// <summary>Header fields in arrival order, with the names as the client spelled them.</summary>
    public required IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; }

    /// <summary>Header values by lowercased name; a repeated field is joined with ", ".</summary>
    public required IReadOnlyDictionary<string, string> HeaderMap { get; init; }

    public required int MinorVersion { get; init; }

    public required int ContentLength { get; init; }

    public required bool ExpectContinue { get; init; }

    public required bool KeepAlive { get; init; }

    public string? Header(string lowercaseName) =>
        HeaderMap.TryGetValue(lowercaseName, out string? value) ? value : null;
}

/// <summary>
/// Parses HTTP/1.0 and HTTP/1.1 request heads. The grammar is applied strictly — no whitespace before a colon,
/// no folded lines, one Host, one Content-Length, no Transfer-Encoding — because every leniency is a way for a
/// proxy in front and this server to disagree about where a request ends.
/// </summary>
internal static class HttpRequestParser
{
    public static HttpRequestHead Parse(string head, HttpServerLimits limits)
    {
        string[] lines = head.Split("\r\n");
        (string method, string target, int minorVersion) = ParseRequestLine(lines[0]);

        List<KeyValuePair<string, string>> headers = new(Math.Min(lines.Length - 1, limits.MaxHeaderCount));
        Dictionary<string, string> headerMap = new(StringComparer.Ordinal);
        for (int index = 1; index < lines.Length; index++)
        {
            string line = lines[index];
            if (line.Length == 0)
                throw new HttpProtocolException(400, "Empty header line.");
            if (line[0] is ' ' or '\t')
                throw new HttpProtocolException(400, "Folded header lines are not accepted.");
            if (headers.Count == limits.MaxHeaderCount)
                throw new HttpProtocolException(431, "Too many header fields.");

            int colon = line.IndexOf(':');
            if (colon <= 0 || !HttpText.IsToken(line.AsSpan(0, colon)))
                throw new HttpProtocolException(400, "Malformed header field name.");
            string value = line[(colon + 1)..].Trim(' ', '\t');
            if (!HttpText.IsValidReceivedHeaderValue(value))
                throw new HttpProtocolException(400, "Header field value holds a control character.");

            string name = line[..colon];
            headers.Add(new KeyValuePair<string, string>(name, value));
            string key = name.ToLowerInvariant();
            headerMap[key] = headerMap.TryGetValue(key, out string? previous) ? previous + ", " + value : value;
        }

        int hostCount = headers.Count(header => string.Equals(header.Key, "host", StringComparison.OrdinalIgnoreCase));
        if (hostCount > 1 || (minorVersion == 1 && hostCount == 0))
            throw new HttpProtocolException(400, "An HTTP/1.1 request carries exactly one Host header.");
        if (headerMap.ContainsKey("transfer-encoding"))
            throw new HttpProtocolException(501, "Transfer-Encoding request bodies are not supported; send Content-Length.");

        int contentLength = ParseContentLength(headers, limits);
        bool expectContinue = false;
        if (headerMap.TryGetValue("expect", out string? expect))
        {
            if (!string.Equals(expect, "100-continue", StringComparison.OrdinalIgnoreCase))
                throw new HttpProtocolException(417, "Only 'Expect: 100-continue' is understood.");
            expectContinue = minorVersion == 1;
        }

        (string path, string[] segments, List<KeyValuePair<string, string>> query) = ParseTarget(target);
        return new HttpRequestHead
        {
            Method = method,
            Target = target,
            Path = path,
            PathSegments = segments,
            Query = query,
            Headers = headers,
            HeaderMap = headerMap,
            MinorVersion = minorVersion,
            ContentLength = contentLength,
            ExpectContinue = expectContinue,
            KeepAlive = WantsKeepAlive(headerMap, minorVersion)
        };
    }

    private static (string Method, string Target, int MinorVersion) ParseRequestLine(string line)
    {
        int firstSpace = line.IndexOf(' ');
        int lastSpace = line.LastIndexOf(' ');
        if (firstSpace <= 0 || lastSpace == firstSpace || line.IndexOf(' ', firstSpace + 1) != lastSpace)
            throw new HttpProtocolException(400, "Malformed request line.");

        string method = line[..firstSpace];
        string target = line[(firstSpace + 1)..lastSpace];
        string version = line[(lastSpace + 1)..];
        if (!HttpText.IsToken(method))
            throw new HttpProtocolException(400, "Malformed request method.");

        int minorVersion = version switch
        {
            "HTTP/1.1" => 1,
            "HTTP/1.0" => 0,
            _ when version.Length == 8 && version.StartsWith("HTTP/", StringComparison.Ordinal) &&
                   char.IsAsciiDigit(version[5]) && version[6] == '.' && char.IsAsciiDigit(version[7]) => -1,
            _ => throw new HttpProtocolException(400, "Malformed HTTP version.")
        };
        if (minorVersion < 0)
            throw new HttpProtocolException(505, "Only HTTP/1.0 and HTTP/1.1 are served.");

        if (target.Length == 0 || target[0] != '/')
            throw new HttpProtocolException(400, "The request target must be an absolute path.");
        foreach (char character in target)
        {
            if (character <= 0x20 || character >= 0x7F || character == '#')
                throw new HttpProtocolException(400, "The request target holds a character that must be encoded.");
        }

        return (method, target, minorVersion);
    }

    private static (string Path, string[] Segments, List<KeyValuePair<string, string>> Query) ParseTarget(string target)
    {
        int question = target.IndexOf('?');
        string rawPath = question < 0 ? target : target[..question];
        string rawQuery = question < 0 ? string.Empty : target[(question + 1)..];

        if (!HttpText.TryPercentDecode(rawPath, plusIsSpace: false, out string path))
            throw new HttpProtocolException(400, "The request path is not validly percent-encoded.");

        string[] rawSegments = rawPath.Split('/');
        List<string> segments = new(rawSegments.Length);
        // The leading '/' produces an empty first piece; a trailing '/' an empty last one. Both carry no segment.
        for (int index = 1; index < rawSegments.Length; index++)
        {
            if (index == rawSegments.Length - 1 && rawSegments[index].Length == 0)
                break;
            if (!HttpText.TryPercentDecode(rawSegments[index], plusIsSpace: false, out string segment))
                throw new HttpProtocolException(400, "The request path is not validly percent-encoded.");
            segments.Add(segment);
        }

        if (!HttpText.TryParseForm(rawQuery, out List<KeyValuePair<string, string>> query))
            throw new HttpProtocolException(400, "The query string is not validly percent-encoded.");
        return (path, segments.ToArray(), query);
    }

    private static int ParseContentLength(List<KeyValuePair<string, string>> headers, HttpServerLimits limits)
    {
        string? declared = null;
        foreach (KeyValuePair<string, string> header in headers)
        {
            if (!string.Equals(header.Key, "content-length", StringComparison.OrdinalIgnoreCase))
                continue;
            // A list such as "5, 5" or two fields that disagree both make the body length ambiguous.
            if (declared is not null && !string.Equals(declared, header.Value, StringComparison.Ordinal))
                throw new HttpProtocolException(400, "Conflicting Content-Length headers.");
            declared = header.Value;
        }

        if (declared is null)
            return 0;
        if (declared.Length == 0 || !declared.All(char.IsAsciiDigit))
            throw new HttpProtocolException(400, "Malformed Content-Length.");
        if (!long.TryParse(declared, NumberStyles.None, CultureInfo.InvariantCulture, out long length) ||
            length > limits.MaxBodyBytes)
        {
            throw new HttpProtocolException(413, "The request body is larger than this server accepts.");
        }

        return (int)length;
    }

    private static bool WantsKeepAlive(Dictionary<string, string> headerMap, int minorVersion)
    {
        bool close = false;
        bool keepAlive = false;
        if (headerMap.TryGetValue("connection", out string? connection))
        {
            foreach (string option in connection.Split(',', StringSplitOptions.TrimEntries))
            {
                close |= string.Equals(option, "close", StringComparison.OrdinalIgnoreCase);
                keepAlive |= string.Equals(option, "keep-alive", StringComparison.OrdinalIgnoreCase);
            }
        }

        return !close && (minorVersion == 1 || keepAlive);
    }
}

/// <summary>Reads request heads and bodies from one connection, never buffering more than the limits allow.</summary>
internal sealed class HttpConnectionReader(Stream stream, int maxHeadBytes)
{
    private static readonly byte[] Terminator = "\r\n\r\n"u8.ToArray();
    private byte[] _buffer = new byte[Math.Min(8192, maxHeadBytes + Terminator.Length)];
    private int _start;
    private int _end;

    /// <summary>Whether bytes of a request that has not been read yet are waiting in the buffer.</summary>
    public bool HasBufferedData => _end > _start;

    /// <summary>
    /// Reads one request head, without its blank line, decoded as Latin-1 so each byte stays one character.
    /// </summary>
    /// <returns><see langword="null"/> when the client closed the connection between requests.</returns>
    public async Task<string?> ReadHeadAsync(CancellationToken cancellation)
    {
        int scanFrom = _start;
        while (true)
        {
            // A client may send stray blank lines between requests; RFC 9112 lets a server skip them.
            while (scanFrom == _start && _end - _start >= 2 && _buffer[_start] == '\r' && _buffer[_start + 1] == '\n')
                scanFrom = _start += 2;

            int terminator = _buffer.AsSpan(scanFrom, _end - scanFrom).IndexOf(Terminator);
            if (terminator >= 0)
            {
                int headEnd = scanFrom + terminator;
                if (headEnd - _start > maxHeadBytes)
                    throw new HttpProtocolException(431, "The request head is larger than this server accepts.");
                string head = Encoding.Latin1.GetString(_buffer, _start, headEnd - _start);
                _start = headEnd + Terminator.Length;
                return head;
            }

            if (_end - _start > maxHeadBytes)
                throw new HttpProtocolException(431, "The request head is larger than this server accepts.");

            scanFrom = Math.Max(_start, _end - (Terminator.Length - 1));
            int scanOffset = scanFrom - _start;
            MakeRoom();
            scanFrom = _start + scanOffset;
            int read = await stream.ReadAsync(_buffer.AsMemory(_end), cancellation).ConfigureAwait(false);
            if (read == 0)
            {
                if (_end == _start)
                    return null;
                throw new HttpProtocolException(400, "The connection closed in the middle of a request head.");
            }

            _end += read;
        }
    }

    /// <summary>Reads exactly <paramref name="length"/> body bytes, starting with any already buffered.</summary>
    public async Task<byte[]> ReadBodyAsync(int length, CancellationToken cancellation)
    {
        if (length == 0)
            return [];

        byte[] body = new byte[length];
        int copied = Math.Min(length, _end - _start);
        _buffer.AsSpan(_start, copied).CopyTo(body);
        _start += copied;
        while (copied < length)
        {
            int read = await stream.ReadAsync(body.AsMemory(copied), cancellation).ConfigureAwait(false);
            if (read == 0)
                throw new HttpProtocolException(400, "The connection closed before the declared body arrived.");
            copied += read;
        }

        return body;
    }

    private void MakeRoom()
    {
        if (_start == _end)
        {
            _start = _end = 0;
        }
        else if (_start > 0)
        {
            Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
            _end -= _start;
            _start = 0;
        }

        if (_end == _buffer.Length)
        {
            int capacity = maxHeadBytes + Terminator.Length + 1;
            if (_buffer.Length >= capacity)
                throw new HttpProtocolException(431, "The request head is larger than this server accepts.");
            Array.Resize(ref _buffer, Math.Min(capacity, _buffer.Length * 2));
        }
    }
}

/// <summary>A complete response, ready to be written by the connection that received the request.</summary>
internal sealed class HttpResponseData
{
    public required int Status { get; init; }

    public required IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; }

    public required byte[] Body { get; init; }

    /// <summary>Whether the connection must close after this response, as it must after a protocol error.</summary>
    public bool CloseConnection { get; init; }

    /// <summary>A plain-text response the server writes on its own, such as a 404 or a 503.</summary>
    public static HttpResponseData Text(int status, string text, bool closeConnection = false) => new()
    {
        Status = status,
        Headers = [new KeyValuePair<string, string>("Content-Type", "text/plain; charset=utf-8")],
        Body = Encoding.UTF8.GetBytes(text),
        CloseConnection = closeConnection
    };

    /// <summary>Serializes the status line, headers and — unless the request was HEAD — the body.</summary>
    public byte[] Serialize(bool keepAlive, bool includeBody)
    {
        bool bodyAllowed = Status is not (204 or 304) and >= 200;
        StringBuilder head = new(256);
        head.Append("HTTP/1.1 ").Append(Status.ToString(CultureInfo.InvariantCulture)).Append(' ')
            .Append(HttpText.ReasonPhrase(Status)).Append("\r\n");
        bool hasDate = false;
        bool hasServer = false;
        bool hasNoSniff = false;
        foreach (KeyValuePair<string, string> header in Headers)
        {
            hasDate |= string.Equals(header.Key, "Date", StringComparison.OrdinalIgnoreCase);
            hasServer |= string.Equals(header.Key, "Server", StringComparison.OrdinalIgnoreCase);
            hasNoSniff |= string.Equals(header.Key, "X-Content-Type-Options", StringComparison.OrdinalIgnoreCase);
            head.Append(header.Key).Append(": ").Append(header.Value).Append("\r\n");
        }

        if (!hasDate)
            head.Append("Date: ").Append(DateTimeOffset.UtcNow.ToString("r", CultureInfo.InvariantCulture)).Append("\r\n");
        if (!hasServer)
            head.Append("Server: Froglet\r\n");
        if (!hasNoSniff)
            head.Append("X-Content-Type-Options: nosniff\r\n");
        if (bodyAllowed)
            head.Append("Content-Length: ").Append(Body.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        head.Append(keepAlive ? "Connection: keep-alive\r\n" : "Connection: close\r\n");
        head.Append("\r\n");

        int headLength = Encoding.ASCII.GetByteCount(head.ToString());
        int bodyLength = bodyAllowed && includeBody ? Body.Length : 0;
        byte[] bytes = new byte[headLength + bodyLength];
        Encoding.ASCII.GetBytes(head.ToString(), bytes);
        Body.AsSpan(0, bodyLength).CopyTo(bytes.AsSpan(headLength));
        return bytes;
    }
}
