using System.Net;
using System.Net.Sockets;
using System.Text;
using Froglet.Packages;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// What one request may cost the registry server (<see cref="FrogRegistryServer"/>): bodies only where a publish takes
/// one and never over the limit, a bounded request target, a deadline per request that drops a client sending or
/// reading a trickle, and URL segments and storage paths that cannot leave the registry's folder.
/// Requests are written by hand on a socket, so the server sees exactly the bytes a hostile client would send.
/// </summary>
public sealed class FrogRegistryServerLimitsTests : IDisposable
{
    private const int Timeout = 60_000;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-limits-" + Guid.NewGuid().ToString("N"));

    public FrogRegistryServerLimitsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // ───────────────────────────── paths ─────────────────────────────

    [Theory]
    [InlineData("json", true)]
    [InlineData("1.0.0-beta.1.zip", true)]
    [InlineData("v1", true)]
    [InlineData("", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData("../etc", false)]
    [InlineData("a\\b", false)]
    [InlineData("..\\..\\x", false)]
    [InlineData("C:", false)]
    [InlineData("c:x", false)]
    [InlineData("a\0b", false)]
    [InlineData("a\nb", false)]
    [InlineData("a\u007fb", false)]
    [InlineData("/etc", false)]
    public void Only_plain_segments_pass(string segment, bool plain) =>
        Assert.Equal(plain, FrogRegistryServer.IsPlainSegment(segment));

    [Fact]
    public void Overlong_segments_do_not_pass()
    {
        Assert.True(FrogRegistryServer.IsPlainSegment(new string('a', 256)));
        Assert.False(FrogRegistryServer.IsPlainSegment(new string('a', 257)));
    }

    [Fact]
    public void Every_storage_path_stays_inside_the_registry()
    {
        FrogFolderRegistry storage = new(Path.Combine(_root, "registry"));
        string packages = Path.Combine(storage.Root, "packages");
        Assert.Equal(Path.Combine(packages, "json"), storage.PackageFolder("json"));
        Assert.Equal(Path.Combine(packages, "json", "1.2.3-rc.1.zip"), storage.ArchivePath("json", "1.2.3-rc.1"));

        foreach (string name in new[] { "..", ".", "", "a/../../x", "../outside", "x/y", Path.Combine(_root, "elsewhere") })
            Assert.Throws<FrogPackageException>(() => storage.PackageFolder(name));
        foreach (string version in new[] { "../../x", "1.0.0/../../../x", "1.0.0/x", "1.0.0\n", "1.0.0\0" })
            Assert.Throws<FrogPackageException>(() => storage.ArchivePath("json", version));
    }

    [Fact(Timeout = Timeout)]
    public async Task Url_segments_that_could_leave_the_registry_are_refused()
    {
        await using FrogRegistryServer server = Start();
        foreach (string target in new[]
                 {
                     "/v1/packages/a%00b", "/v1/packages/C:%5Cwindows", "/v1/packages/..%2F..%2Fetc", "/v1/packages/%2Fetc%2Fpasswd",
                     "/v1/packages/json/..%5C..%5Cx.zip", "/v1/search%0A", "/v1/packages/json/1.0.0%0A.zip"
                 })
        {
            Reply reply = await Send(server, $"GET {target} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
            Assert.True(reply.Status == 400, $"{target}: {reply.Status}");
            Assert.Contains("Invalid path", reply.Body);
        }

        // A plain request still works.
        Assert.Equal(404, (await Send(server, "GET /v1/packages/json HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n")).Status);
    }

    [Fact(Timeout = Timeout)]
    public async Task Nothing_outside_the_storage_is_ever_served()
    {
        // A file one level above the storage, named as an archive would be.
        File.WriteAllText(Path.Combine(_root, "secret.zip"), "not for clients");
        await using FrogRegistryServer server = Start();
        foreach (string target in new[]
                 {
                     "/v1/packages/..%2Fsecret.zip", "/v1/packages/%2E%2E/secret.zip", "/v1/packages/json/..%2F..%2F..%2Fsecret.zip",
                     "/v1/packages/json/%2E%2E%2F%2E%2E%2F%2E%2E%2Fsecret.zip", "/v1/packages/../../secret.zip"
                 })
        {
            Reply reply = await Send(server, $"GET {target} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
            Assert.True(reply.Status is >= 400 and < 500, $"{target}: {reply.Status}");
            Assert.DoesNotContain("not for clients", reply.Body);
        }
    }

    // ───────────────────────────── bodies ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task A_body_on_a_route_that_takes_none_is_refused_and_the_connection_closed()
    {
        await using FrogRegistryServer server = Start();
        Reply reply = await Send(server, "GET /v1/search?q=x HTTP/1.1\r\nHost: localhost\r\nContent-Length: 5\r\n\r\nhello");
        Assert.Equal(413, reply.Status);
        Assert.Contains("takes no request body", reply.Body);
        Assert.Contains("connection: close", reply.Head, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = Timeout)]
    public async Task An_announced_oversized_upload_is_refused_unread_and_the_connection_closed_under_a_trickle()
    {
        await using FrogRegistryServer server = Start(new FrogRegistryServerOptions { MaxPublishBytes = 4096 });
        using TcpClient client = await Connect(server);
        NetworkStream stream = client.GetStream();
        await Write(stream, "PUT /v1/packages HTTP/1.1\r\nHost: localhost\r\nContent-Length: 10000000\r\n\r\n");

        // Answered at once, before a single byte of the body.
        using CancellationTokenSource answer = new(TimeSpan.FromSeconds(10));
        Reply reply = await ReadReply(stream, answer.Token);
        Assert.Equal(413, reply.Status);
        Assert.Contains("over the registry limit", reply.Body);
        Assert.Contains("connection: close", reply.Head, StringComparison.OrdinalIgnoreCase);

        // And the server hangs up rather than draining the 10 MB a client keeps sending.
        Assert.True(await ClosedWhileTrickling(stream, TimeSpan.FromSeconds(8)), "the server kept reading the refused upload");
    }

    [Fact(Timeout = Timeout)]
    public async Task An_unannounced_oversized_upload_is_refused_once_past_the_limit()
    {
        await using FrogRegistryServer server = Start(new FrogRegistryServerOptions { MaxPublishBytes = 4096 });
        StringBuilder request = new("PUT /v1/packages HTTP/1.1\r\nHost: localhost\r\nTransfer-Encoding: chunked\r\n\r\n");
        for (int chunk = 0; chunk < 4; chunk++)
            request.Append("800\r\n").Append('x', 0x800).Append("\r\n");
        request.Append("0\r\n\r\n");
        Reply reply = await Send(server, request.ToString());
        Assert.Equal(413, reply.Status);
        Assert.Contains("over the registry limit", reply.Body);
    }

    [Fact(Timeout = Timeout)]
    public async Task An_overlong_request_target_is_refused()
    {
        await using FrogRegistryServer server = Start();
        Reply reply = await Send(server, $"GET /v1/search?q={new string('a', 3000)} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
        Assert.Equal(414, reply.Status);
        Reply shorter = await Send(server, $"GET /v1/search?q={new string('a', 1000)} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
        Assert.Equal(200, shorter.Status);
    }

    [Fact(Timeout = Timeout)]
    public async Task An_oversized_request_head_is_refused_before_any_handler_and_the_connection_closed()
    {
        // The listener bounds the head itself, on every platform: HTTP.sys (Windows) at 16 KiB by default, .NET's own
        // listener (Linux, macOS) at 64 KiB in all, with a 400 and a closed connection. 65 KiB of complete header
        // lines, without the blank line that would end the head, passes both.
        List<string> handled = [];
        await using FrogRegistryServer server = Start();
        server.RequestLogged = (_, path, _) => { lock (handled) handled.Add(path); };
        StringBuilder request = new("GET /v1/search?q=x HTTP/1.1\r\nHost: localhost\r\n");
        for (int line = 0; request.Length < 65 * 1024; line++)
            request.Append("X-Pad-").Append(line).Append(": ").Append('a', 1000).Append("\r\n");
        using TcpClient client = await Connect(server);
        NetworkStream stream = client.GetStream();
        await Write(stream, request.ToString());
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));
        Reply reply = await ReadReply(stream, timeout.Token);
        Assert.InRange(reply.Status, 400, 431);
        Assert.NotEqual(404, reply.Status);
        byte[] rest = new byte[256];
        int read;
        try
        {
            while ((read = await stream.ReadAsync(rest, timeout.Token)) > 0)
            {
                // Whatever follows the refusal does not matter; the connection must end.
            }
        }
        catch (IOException)
        {
            // Reset rather than closed: ended all the same.
        }
        lock (handled)
            Assert.Empty(handled);
    }

    // ───────────────────────────── time ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task A_client_that_stops_sending_its_upload_is_dropped_at_the_deadline()
    {
        List<int> statuses = [];
        await using FrogRegistryServer server = Start(new FrogRegistryServerOptions { RequestTimeout = TimeSpan.FromSeconds(1) });
        server.RequestLogged = (_, _, status) => { lock (statuses) statuses.Add(status); };
        using TcpClient client = await Connect(server);
        NetworkStream stream = client.GetStream();
        await Write(stream, "PUT /v1/packages HTTP/1.1\r\nHost: localhost\r\nContent-Length: 1000\r\n\r\n0123456789");

        // Nothing more is sent: the server must hang up on its own, long before this test gives up.
        using CancellationTokenSource wait = new(TimeSpan.FromSeconds(10));
        bool closed;
        try
        {
            byte[] buffer = new byte[4096];
            while (await stream.ReadAsync(buffer, wait.Token) > 0)
            {
                // Whatever the server says before hanging up does not matter.
            }
            closed = true;
        }
        catch (IOException)
        {
            closed = true;
        }
        catch (OperationCanceledException)
        {
            closed = false;
        }
        Assert.True(closed, "the server waited on the stalled upload past its deadline");
        for (int attempt = 0; attempt < 50 && !statuses.Contains(408); attempt++)
            await Task.Delay(100);
        lock (statuses)
            Assert.Contains(408, statuses);
    }

    [Fact]
    public void Limits_out_of_range_are_refused()
    {
        FrogFolderRegistry storage = new(Path.Combine(_root, "registry"));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new FrogRegistryServer(storage, options: new FrogRegistryServerOptions { MaxPublishBytes = FrogArchive.MaxArchiveBytes + 1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new FrogRegistryServer(storage, options: new FrogRegistryServerOptions { MaxPublishBytes = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new FrogRegistryServer(storage, options: new FrogRegistryServerOptions { RequestTimeout = TimeSpan.Zero }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new FrogRegistryServer(storage, options: new FrogRegistryServerOptions { HeaderTimeout = TimeSpan.FromHours(2) }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new FrogRegistryServer(storage, options: new FrogRegistryServerOptions { MaxUrlLength = 10 }));
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private FrogRegistryServer Start(FrogRegistryServerOptions? options = null)
    {
        FrogRegistryServer server = new(new FrogFolderRegistry(Path.Combine(_root, "registry")), options: options);
        server.Start();
        return server;
    }

    private sealed record Reply(int Status, string Head, string Body);

    private static async Task<TcpClient> Connect(FrogRegistryServer server)
    {
        TcpClient client = new();
        await client.ConnectAsync(server.Address!.Host, server.Address.Port);
        return client;
    }

    private static Task Write(NetworkStream stream, string text) => stream.WriteAsync(Encoding.ASCII.GetBytes(text)).AsTask();

    /// <summary>Sends <paramref name="request"/> on a new connection and reads one reply.</summary>
    private static async Task<Reply> Send(FrogRegistryServer server, string request)
    {
        using TcpClient client = await Connect(server);
        NetworkStream stream = client.GetStream();
        await Write(stream, request);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));
        return await ReadReply(stream, timeout.Token);
    }

    /// <summary>One reply: its head, then a body of the Content-Length it announces.</summary>
    private static async Task<Reply> ReadReply(NetworkStream stream, CancellationToken cancellation)
    {
        List<byte> bytes = [];
        byte[] one = new byte[1];
        while (!EndsWithBlankLine(bytes))
        {
            if (await stream.ReadAsync(one, cancellation) == 0)
                throw new IOException("The connection closed before the reply's head ended: " + Encoding.ASCII.GetString(bytes.ToArray()));
            bytes.Add(one[0]);
        }
        string head = Encoding.ASCII.GetString(bytes.ToArray());
        int status = int.Parse(head.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
        string? lengthLine = head.Split("\r\n").FirstOrDefault(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
        int length = lengthLine is null ? 0 : int.Parse(lengthLine["Content-Length:".Length..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
        byte[] body = new byte[length];
        await stream.ReadExactlyAsync(body, cancellation);
        return new Reply(status, head, Encoding.UTF8.GetString(body));
    }

    private static bool EndsWithBlankLine(List<byte> bytes) =>
        bytes.Count >= 4 && bytes[^4] == '\r' && bytes[^3] == '\n' && bytes[^2] == '\r' && bytes[^1] == '\n';

    /// <summary>Keeps sending body bytes; true when the server closes the connection within <paramref name="within"/>.</summary>
    private static async Task<bool> ClosedWhileTrickling(NetworkStream stream, TimeSpan within)
    {
        byte[] trickle = new byte[1024];
        Array.Fill(trickle, (byte)'x');
        byte[] buffer = new byte[256];
        DateTime end = DateTime.UtcNow + within;
        Task<int> read = stream.ReadAsync(buffer).AsTask();
        while (DateTime.UtcNow < end)
        {
            try
            {
                await stream.WriteAsync(trickle);
            }
            catch (IOException)
            {
                return true;
            }
            await Task.WhenAny(read, Task.Delay(50));
            if (read.IsCompleted)
            {
                if (read.IsFaulted || read.Result == 0)
                    return true;
                read = stream.ReadAsync(buffer).AsTask();
            }
        }
        return false;
    }
}
