using System.Net;
using System.Net.Sockets;
using Froglet.Packages;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// How the registry server finds a port when asked for any (port 0). <see cref="HttpListener"/> cannot bind port 0,
/// so the server probes a free port and binds it right after. Regression: the probe looked at 127.0.0.1 only while
/// <c>localhost</c> binds ::1 on macOS, and a port taken between the probe and the bind made <c>Start</c> throw —
/// the end-to-end registry tests failed now and then on a machine running many servers at once.
/// </summary>
public sealed class FrogRegistryServerPortTests : IDisposable
{
    private const int Timeout = 60_000;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-ports-" + Guid.NewGuid().ToString("N"));

    public FrogRegistryServerPortTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact(Timeout = Timeout)]
    public async Task APortTakenBetweenTheProbeAndTheBindIsSkipped()
    {
        using Occupied taken = Occupied.OnBothLoopbacks();
        int candidates = 0;
        await using FrogRegistryServer server = new(Storage())
        {
            // The first candidate is a port some other server holds by the time the bind happens.
            CandidatePort = () => ++candidates == 1 ? taken.Port : FrogRegistryServer.ProbeLoopbackPort()
        };

        server.Start();

        Assert.Equal(2, candidates);
        Assert.NotEqual(taken.Port, server.Address!.Port);
        await AssertAnswers(server);
    }

    [Fact(Timeout = Timeout)]
    public async Task APortHeldOnlyOnIpv6LoopbackNeverBreaksStart()
    {
        // A probe on 127.0.0.1 alone calls this port free; localhost binds ::1 on macOS, where it is not.
        using Occupied ipv6 = Occupied.OnIpv6Loopback();
        bool first = true;
        await using FrogRegistryServer server = new(Storage())
        {
            CandidatePort = () =>
            {
                if (!first)
                    return FrogRegistryServer.ProbeLoopbackPort();
                first = false;
                return ipv6.Port;
            }
        };

        server.Start();

        await AssertAnswers(server);
    }

    [Fact(Timeout = Timeout)]
    public Task TheProbeOffersPortsFreeOnBothLoopbacks() => Task.Run(() =>
    {
        for (int index = 0; index < 50; index++)
        {
            int port = FrogRegistryServer.ProbeLoopbackPort();
            using Occupied both = Occupied.OnBothLoopbacks(port);
            Assert.Equal(port, both.Port);
        }
    });

    [Fact(Timeout = Timeout)]
    public async Task ManyServersStartAtTheSameMoment()
    {
        // Several test classes start registries in parallel: each gets its own port and answers on it.
        FrogRegistryServer[] servers = Enumerable.Range(0, 24).Select(_ => new FrogRegistryServer(Storage())).ToArray();
        try
        {
            await Task.WhenAll(servers.Select(server => Task.Run(() => server.Start())));
            Assert.Equal(servers.Length, servers.Select(server => server.Address!.Port).Distinct().Count());
            await Task.WhenAll(servers.Select(AssertAnswers));
        }
        finally
        {
            foreach (FrogRegistryServer server in servers)
                await server.DisposeAsync();
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task AnExplicitPortThatIsTakenStillFailsLoudly()
    {
        using Occupied taken = Occupied.OnBothLoopbacks();
        await using FrogRegistryServer server = new(Storage());
        Assert.Throws<HttpListenerException>(() => server.Start("localhost", taken.Port));
        Assert.Null(server.Address);
    }

    [Fact(Timeout = Timeout)]
    public async Task DisposingNeverBindsThePortAgain()
    {
        // Regression: DisposeAsync called HttpListener.Stop() then Close(). In .NET's managed HttpListener, Stop()
        // already releases the endpoint, so Close() binds the port anew just to unregister its prefix — and threw
        // "Address already in use" whenever another socket took the port in between (the registry tests that
        // failed now and then, in Froglet.Tests and Froglet.Mcp.Tests, failed in their await-using dispose). Here a
        // thief grabs the port the instant it is released, two hundred times.
        for (int round = 0; round < 200; round++)
        {
            FrogRegistryServer server = new(Storage());
            server.Start();
            IPAddress bound = Dns.GetHostAddresses("localhost")[0];
            int port = server.Address!.Port;
            using CancellationTokenSource stop = new();
            TcpListener? taken = null;
            Task thief = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    TcpListener attempt = new(bound, port);
                    try
                    {
                        attempt.Start();
                        taken = attempt;
                        return;
                    }
                    catch (SocketException)
                    {
                    }
                }
            });
            try
            {
                Assert.Null(await Record.ExceptionAsync(() => server.DisposeAsync().AsTask()));
            }
            finally
            {
                await Task.Delay(1);
                stop.Cancel();
                await thief;
                taken?.Stop();
            }
        }
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private FrogFolderRegistry Storage() => new(Path.Combine(_root, Guid.NewGuid().ToString("N")));

    private static async Task AssertAnswers(FrogRegistryServer server)
    {
        using FrogHttpRegistry http = new(server.Address!);
        Assert.Null(await http.GetIndexAsync("nothing_here"));
    }

    /// <summary>Listening sockets holding a loopback port, the way another server would.</summary>
    private sealed class Occupied : IDisposable
    {
        private readonly List<TcpListener> _listeners;

        private Occupied(List<TcpListener> listeners, int port)
        {
            _listeners = listeners;
            Port = port;
        }

        public int Port { get; }

        public static Occupied OnIpv6Loopback()
        {
            TcpListener ipv6 = new(IPAddress.IPv6Loopback, 0);
            ipv6.Start();
            return new Occupied([ipv6], ((IPEndPoint)ipv6.LocalEndpoint).Port);
        }

        /// <summary>A port held on 127.0.0.1 and on ::1, so localhost cannot bind it whichever it resolves to.</summary>
        public static Occupied OnBothLoopbacks(int port = 0)
        {
            for (int attempt = 0; attempt < 32; attempt++)
            {
                TcpListener ipv4 = new(IPAddress.Loopback, port);
                ipv4.Start();
                int chosen = ((IPEndPoint)ipv4.LocalEndpoint).Port;
                if (!Socket.OSSupportsIPv6)
                    return new Occupied([ipv4], chosen);
                TcpListener ipv6 = new(IPAddress.IPv6Loopback, chosen);
                try
                {
                    ipv6.Start();
                    return new Occupied([ipv4, ipv6], chosen);
                }
                catch (SocketException) when (port == 0)
                {
                    ipv4.Stop(); // that number is busy on ::1: take another
                }
            }
            throw new InvalidOperationException("No port could be held on both loopback addresses.");
        }

        public void Dispose()
        {
            foreach (TcpListener listener in _listeners)
                listener.Stop();
        }
    }
}
