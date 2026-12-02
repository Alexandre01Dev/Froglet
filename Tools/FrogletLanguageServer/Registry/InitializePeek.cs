using System.Text;
using System.Text.Json;

namespace Froglet.LanguageServer.Registry;

/// <summary>
/// Reads the client's first message (initialize) before the protocol layer starts, to learn the workspace folders and
/// load their language packages (.froglet/languages, .frog/packages/*/languages) while nothing is registered yet.
/// OmniSharp 0.19.9 builds each handler's registration options, document selector and token legend included, when the
/// server is built, before any OnInitialize callback: a package loaded there would be served by no handler and missing
/// from the legend. The bytes read are handed back unchanged, in front of the rest of the input.
/// </summary>
public static class InitializePeek
{
    /// <summary>A header block longer than this is not LSP: nothing is parsed, everything is replayed.</summary>
    public const int MaximumHeaderBytes = 8 * 1024;

    /// <summary>An initialize message larger than this is replayed without being read for its folders.</summary>
    public const int MaximumBodyBytes = 16 * 1024 * 1024;

    /// <summary>The input to give the protocol layer, and the folders the first message named (none if it named none).</summary>
    public static async Task<(Stream Input, IReadOnlyList<string> Roots)> ReadAsync(
        Stream input, CancellationToken cancellationToken = default)
    {
        MemoryStream consumed = new();
        int contentLength = -1;
        bool headersEnded = false;
        StringBuilder line = new();
        byte[] one = new byte[1];

        // Headers: lines ended by CRLF, until an empty line.
        while (consumed.Length < MaximumHeaderBytes)
        {
            int read = await input.ReadAsync(one, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return (new ReplayStream(consumed.ToArray(), input), []);
            consumed.WriteByte(one[0]);
            if (one[0] != (byte)'\n')
            {
                if (one[0] != (byte)'\r')
                    line.Append((char)one[0]);
                continue;
            }

            string header = line.ToString();
            line.Clear();
            if (header.Length == 0)
            {
                headersEnded = true;
                break;
            }
            int colon = header.IndexOf(':');
            if (colon > 0
                && header[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(header[(colon + 1)..].Trim(), out int length))
            {
                contentLength = length;
            }
        }

        // Headers that never ended within their cap (a full block of header lines, no empty one) are not read on into
        // the body: everything is replayed for the protocol layer to judge.
        if (!headersEnded || contentLength < 0 || contentLength > MaximumBodyBytes)
            return (new ReplayStream(consumed.ToArray(), input), []);

        byte[] body = new byte[contentLength];
        int filled = 0;
        while (filled < contentLength)
        {
            int read = await input.ReadAsync(body.AsMemory(filled), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            filled += read;
        }
        consumed.Write(body, 0, filled);

        IReadOnlyList<string> roots = filled == contentLength ? RootsOf(body) : [];
        return (new ReplayStream(consumed.ToArray(), input), roots);
    }

    /// <summary>The local folders an initialize request names: its workspace folders, else its root.</summary>
    public static IReadOnlyList<string> RootsOf(ReadOnlySpan<byte> json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json.ToArray());
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("method", out JsonElement method) || method.GetString() != "initialize"
                || !root.TryGetProperty("params", out JsonElement parameters) || parameters.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            List<string> roots = [];
            if (parameters.TryGetProperty("workspaceFolders", out JsonElement folders) && folders.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement folder in folders.EnumerateArray())
                {
                    if (folder.ValueKind == JsonValueKind.Object && folder.TryGetProperty("uri", out JsonElement uri)
                        && LocalPath(uri.GetString()) is { } path)
                    {
                        roots.Add(path);
                    }
                }
            }

            if (roots.Count == 0 && parameters.TryGetProperty("rootUri", out JsonElement rootUri)
                && LocalPath(rootUri.ValueKind == JsonValueKind.String ? rootUri.GetString() : null) is { } rootPath)
            {
                roots.Add(rootPath);
            }

            return roots;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? LocalPath(string? uri)
    {
        if (uri is null || !Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) || !parsed.IsFile)
            return null;
        return parsed.LocalPath;
    }

    /// <summary>The bytes already read, then the rest of the input.</summary>
    private sealed class ReplayStream(byte[] prefix, Stream inner) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_position < prefix.Length)
            {
                int count = Math.Min(buffer.Length, prefix.Length - _position);
                prefix.AsSpan(_position, count).CopyTo(buffer);
                _position += count;
                return count;
            }
            return inner.Read(buffer);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position < prefix.Length)
            {
                int count = Math.Min(buffer.Length, prefix.Length - _position);
                prefix.AsMemory(_position, count).CopyTo(buffer);
                _position += count;
                return ValueTask.FromResult(count);
            }
            return inner.ReadAsync(buffer, cancellationToken);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
