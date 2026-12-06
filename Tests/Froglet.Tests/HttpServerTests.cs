using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Http;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The <c>http</c> module end to end: a real server on an ephemeral port, real HTTP requests from another thread,
/// and the test thread draining the scheduler the way a host does — the only thread that runs Froglet.
/// </summary>
public sealed class HttpServerTests
{
    private const string MinimalServer = """
        include http;
        HttpServer server = HttpServer();
        fun home(request: HttpRequest, response: HttpResponse): Void {
            response.text("hello ${request.method}");
        }
        server.get("/", home);
        server.listen(8080);
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Example_AnswersEveryRouteOverRealHttp(bool useIl)
    {
        string filePath = Path.Combine(AppContext.BaseDirectory, "Examples", "web_server", "server.flet");
        Assert.True(File.Exists(filePath), $"Example file was not copied to the test output: {filePath}");
        using ServerHarness server = ServerHarness.Start(File.ReadAllText(filePath), filePath, useIl);

        Assert.Contains($"Froglet server ready at http://127.0.0.1:{server.Port}", server.Output);
        server.Run(async client =>
        {
            HttpResponseMessage home = await client.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, home.StatusCode);
            Assert.Equal("text/html", home.Content.Headers.ContentType?.MediaType);
            Assert.Equal("utf-8", home.Content.Headers.ContentType?.CharSet);
            Assert.Equal("nosniff", Assert.Single(home.Headers.GetValues("X-Content-Type-Options")));
            string homeHtml = await home.Content.ReadAsStringAsync();
            Assert.Contains("<h1>Froglet serves the Web</h1>", homeHtml);
            Assert.Contains("<form method=\"post\" action=\"/echo\">", homeHtml);
            Assert.Contains("<a href=\"/frogs/treefrog\">treefrog</a>", homeHtml);

            HttpResponseMessage all = await client.GetAsync("/api/frogs");
            Assert.Equal(HttpStatusCode.OK, all.StatusCode);
            Assert.Equal("application/json", all.Content.Headers.ContentType?.MediaType);
            using (JsonDocument json = JsonDocument.Parse(await all.Content.ReadAsStringAsync()))
            {
                Assert.Equal(3, json.RootElement.GetProperty("count").GetInt32());
                JsonElement first = json.RootElement.GetProperty("frogs")[0];
                Assert.Equal("treefrog", first.GetProperty("name").GetString());
                Assert.Equal("Hyla arborea", first.GetProperty("species").GetString());
                Assert.Equal(5, first.GetProperty("sizeCm").GetInt32());
            }

            using (JsonDocument filtered = JsonDocument.Parse(await client.GetStringAsync("/api/frogs?color=blue")))
            {
                Assert.Equal(1, filtered.RootElement.GetProperty("count").GetInt32());
                Assert.Equal("dartfrog", filtered.RootElement.GetProperty("frogs")[0].GetProperty("name").GetString());
            }

            HttpResponseMessage frog = await client.GetAsync("/frogs/bullfrog");
            Assert.Equal(HttpStatusCode.OK, frog.StatusCode);
            string frogHtml = await frog.Content.ReadAsStringAsync();
            Assert.Contains("<h1>bullfrog</h1>", frogHtml);
            Assert.Contains("<dd>Lithobates catesbeianus</dd>", frogHtml);
            Assert.Contains("<dd>18 cm</dd>", frogHtml);

            HttpResponseMessage unknown = await client.GetAsync("/frogs/%3Cscript%3E");
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            string unknownHtml = await unknown.Content.ReadAsStringAsync();
            Assert.Contains("“&lt;script&gt;”", unknownHtml);
            Assert.DoesNotContain("<script>", unknownHtml);

            HttpResponseMessage echo = await client.PostAsync("/echo", new FormUrlEncodedContent(
            [
                new KeyValuePair<string, string>("name", "Ada"),
                new KeyValuePair<string, string>("message", "<b>Croak</b> & hello")
            ]));
            Assert.Equal(HttpStatusCode.OK, echo.StatusCode);
            string echoHtml = await echo.Content.ReadAsStringAsync();
            Assert.Contains("<code>POST /echo</code>", echoHtml);
            Assert.Matches(@"type <code>application/x-www-form-urlencoded</code>, [1-9][0-9]* characters\.", echoHtml);
            Assert.Contains("<dt>name</dt><dd>Ada</dd>", echoHtml);
            Assert.Contains("<dt>message</dt><dd>&lt;b&gt;Croak&lt;/b&gt; &amp; hello</dd>", echoHtml);
            Assert.DoesNotContain("<b>Croak", echoHtml);

            HttpResponseMessage missing = await client.GetAsync("/nowhere");
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.Equal("text/html", missing.Content.Headers.ContentType?.MediaType);
            string missingHtml = await missing.Content.ReadAsStringAsync();
            Assert.Contains("<h1>404 — Page not found</h1>", missingHtml);
            Assert.Contains("<code>/nowhere</code>", missingHtml);

            HttpResponseMessage wrongMethod = await client.PostAsync("/", new StringContent(""));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethod.StatusCode);
            Assert.Equal(["GET", "HEAD"], wrongMethod.Content.Headers.Allow.Order());

            HttpResponseMessage head = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/frogs"));
            Assert.Equal(HttpStatusCode.OK, head.StatusCode);
            Assert.True(head.Content.Headers.ContentLength > 0);
            Assert.Empty(await head.Content.ReadAsByteArrayAsync());
        });

        Assert.Contains("GET /api/frogs?color=blue -> 200", server.Log);
        Assert.Contains("POST /echo -> 200", server.Log);
    }

    [Theory]
    [InlineData("GARBAGE\r\n\r\n", 400)]
    [InlineData("GET / HTTP/1.1\r\n\r\n", 400)]
    [InlineData("GET / HTTP/1.1\r\nHost: a\r\nHost: b\r\n\r\n", 400)]
    [InlineData("GET http://example.com/ HTTP/1.1\r\nHost: a\r\n\r\n", 400)]
    [InlineData("GET / HTTP/1.1\r\nHost : a\r\n\r\n", 400)]
    [InlineData("GET / HTTP/1.1\r\nHost: a\r\n folded\r\n\r\n", 400)]
    [InlineData("GET /%ZZ HTTP/1.1\r\nHost: a\r\n\r\n", 400)]
    [InlineData("POST / HTTP/1.1\r\nHost: a\r\nContent-Length: 3\r\nContent-Length: 4\r\n\r\nabcd", 400)]
    [InlineData("POST / HTTP/1.1\r\nHost: a\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n", 501)]
    [InlineData("POST / HTTP/1.1\r\nHost: a\r\nContent-Length: 64\r\n\r\n", 413)]
    [InlineData("GET / HTTP/1.1\r\nHost: a\r\nExpect: something\r\n\r\n", 417)]
    [InlineData("GET / HTTP/2.0\r\nHost: a\r\n\r\n", 505)]
    public void Server_RefusesMalformedAndOversizedRequestsItself(string request, int expectedStatus)
    {
        HttpServerLimits limits = new() { MaxBodyBytes = 16 };
        using ServerHarness server = ServerHarness.Start(MinimalServer, "protocol.flet", useIl: false, limits);

        string response = server.RunRaw(() => server.SendRawAsync(request));

        Assert.StartsWith($"HTTP/1.1 {expectedStatus} ", response);
        Assert.Contains("Connection: close", response);
        Assert.DoesNotContain("hello", response);
    }

    [Fact]
    public void Server_RefusesARequestHeadLargerThanItsLimit()
    {
        HttpServerLimits limits = new() { MaxHeaderBytes = 1024 };
        using ServerHarness server = ServerHarness.Start(MinimalServer, "protocol.flet", useIl: false, limits);

        string response = server.RunRaw(() => server.SendRawAsync(
            $"GET / HTTP/1.1\r\nHost: a\r\nX-Padding: {new string('x', 2048)}\r\n\r\n"));

        Assert.StartsWith("HTTP/1.1 431 ", response);
    }

    [Fact]
    public void Server_KeepsAConnectionAliveAndHonoursExpectContinue()
    {
        const string source = """
            include http;
            HttpServer server = HttpServer();
            fun echo(request: HttpRequest, response: HttpResponse): Void {
                response.status(201).header("X-Froglet", "yes").text(request.body);
            }
            server.post("/", echo);
            server.listen(0);
            """;
        using ServerHarness server = ServerHarness.Start(source, "keepalive.flet", useIl: false);

        string transcript = server.RunRaw(async () =>
        {
            using TcpClient client = new();
            await client.ConnectAsync(IPAddress.Loopback, server.Port);
            NetworkStream stream = client.GetStream();
            StringBuilder seen = new();

            await stream.WriteAsync("POST / HTTP/1.1\r\nHost: a\r\nExpect: 100-continue\r\nContent-Length: 5\r\n\r\n"u8.ToArray());
            seen.Append(await ReadUntilAsync(stream, "\r\n\r\n"));
            await stream.WriteAsync("first"u8.ToArray());
            seen.Append(await ReadUntilAsync(stream, "first"));
            await stream.WriteAsync("POST / HTTP/1.1\r\nHost: a\r\nContent-Length: 6\r\nConnection: close\r\n\r\nsecond"u8.ToArray());
            seen.Append(await ReadToEndAsync(stream));
            return seen.ToString();
        });

        Assert.StartsWith("HTTP/1.1 100 Continue\r\n\r\nHTTP/1.1 201 Created\r\n", transcript);
        Assert.Contains("X-Froglet: yes\r\n", transcript);
        Assert.Contains("Connection: keep-alive\r\n", transcript);
        Assert.EndsWith("Connection: close\r\n\r\nsecond", transcript);
        Assert.Equal(2, CountOccurrences(transcript, "HTTP/1.1 201 Created"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailingHandler_AnswersInternalServerError_AndTheServerKeepsServing(bool useIl)
    {
        const string source = """
            include http;
            HttpServer server = HttpServer();
            List kept = [];
            fun boom(request: HttpRequest, response: HttpResponse): Void {
                throw "boom";
            }
            fun split(request: HttpRequest, response: HttpResponse): Void {
                response.header("X-Injected", "a\r\nSet-Cookie: stolen=1");
            }
            fun keep(request: HttpRequest, response: HttpResponse): Void {
                kept.add(request);
                response.text("kept");
            }
            fun stale(request: HttpRequest, response: HttpResponse): Void {
                response.text(kept[0].path);
            }
            fun fine(request: HttpRequest, response: HttpResponse): Void {
                response.text("ok");
            }
            server.get("/boom", boom);
            server.get("/split", split);
            server.get("/keep", keep);
            server.get("/stale", stale);
            server.get("/", fine);
            server.listen(0);
            """;
        using ServerHarness server = ServerHarness.Start(source, "failing.flet", useIl);

        server.Run(async client =>
        {
            HttpResponseMessage boom = await client.GetAsync("/boom");
            Assert.Equal(HttpStatusCode.InternalServerError, boom.StatusCode);
            Assert.Equal("Internal server error.\n", await boom.Content.ReadAsStringAsync());

            HttpResponseMessage split = await client.GetAsync("/split");
            Assert.Equal(HttpStatusCode.InternalServerError, split.StatusCode);
            Assert.False(split.Headers.Contains("Set-Cookie"));

            Assert.Equal("kept", await client.GetStringAsync("/keep"));
            HttpResponseMessage stale = await client.GetAsync("/stale");
            Assert.Equal(HttpStatusCode.InternalServerError, stale.StatusCode);

            Assert.Equal("ok", await client.GetStringAsync("/"));
        });

        Assert.Contains("Handler for GET /boom failed", server.Log);
        Assert.Contains("FLET3002", server.Log);
        Assert.Contains("FLET3202", server.Log);
    }

    [Fact]
    public void Handler_CanStopItsOwnServer_AndItsAnswerStillArrives()
    {
        const string source = """
            include http;
            HttpServer server = HttpServer();
            fun shutdown(request: HttpRequest, response: HttpResponse): Void {
                server.stop();
                response.text("goodbye, ${server.listening}");
            }
            server.get("/stop", shutdown);
            server.listen(0);
            """;
        using ServerHarness server = ServerHarness.Start(source, "stop.flet", useIl: false);

        string answer = server.Run(client => client.GetStringAsync("/stop"));

        Assert.Equal("goodbye, false", answer);
        Assert.True(server.Loop.RunUntil(() => !server.Http.IsServing, TimeSpan.FromSeconds(5)));
        Assert.Empty(server.Http.Endpoints);
    }

    [Fact]
    public void Listen_ReportsAPortAlreadyInUseAsAFrogletError()
    {
        using TcpListener occupied = new(IPAddress.Loopback, 0);
        occupied.Start();
        int port = ((IPEndPoint)occupied.LocalEndpoint).Port;
        FletEventLoop loop = new();
        using HttpFletModule http = new(loop) { PortOverride = port };
        FletHost host = CreateHost(http, TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(MinimalServer, "busy.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET3201", execution.Error?.Code);
        Assert.False(http.IsServing);
    }

    [Theory]
    [InlineData("server.get(\"no-slash\", home);", "A route path starts with '/'.")]
    [InlineData("server.get(\"/a/{x}/{x}\", home);", "Route parameter 'x' appears twice.")]
    [InlineData("server.route(\"BAD METHOD\", \"/\", home);", "route method must be an HTTP method")]
    [InlineData("server.listen(70000);", "listen port must be an Int between 0 and 65535.")]
    [InlineData("server.listen(0, \"nowhere\");", "listen address 'nowhere' is not an IP address")]
    public void Registration_RefusesInvalidRoutesAndAddresses(string statement, string expectedMessage)
    {
        string source = $$"""
            include http;
            HttpServer server = HttpServer();
            fun home(request: HttpRequest, response: HttpResponse): Void { response.text("x"); }
            {{statement}}
            """;
        using HttpFletModule http = new(new FletEventLoop());
        FletHost host = CreateHost(http, TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(source, "invalid.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Contains(expectedMessage, execution.Error?.Message);
        Assert.False(http.IsServing);
    }

    [Fact]
    public void Compile_RefusesARouteHandlerThatIsNotAFunction()
    {
        using HttpFletModule http = new(new FletEventLoop());
        FletCompilationResult compilation = FletCompilation.Create("""
            include http;
            HttpServer server = HttpServer();
            server.get("/", 42);
            """, "handler.flet").Compile(CreateHost(http, TextWriter.Null));

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1216");
    }

    [Fact]
    public void PhysicalInterface_ExactlyMatchesTheLiveHttpDescriptor()
    {
        using HttpFletModule http = new(new FletQueueScheduler());
        FletHost host = new FletHostBuilder().AddModule(http).Build();
        Assert.Equal("http.fleti", http.Info.InterfaceFileName);

        string physical = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Bundled", "std.http", "interfaces", "http.fleti"));

        Assert.Equal(
            FletLibraryInterfaceGenerator.Generate(host, "http"),
            physical.Replace("\r\n", "\n").Replace('\r', '\n'));
    }

    [Fact]
    public void InvokeFunctionValue_CallsAClosureOnTheVmThatBuiltIt_AndRefusesAnyOther()
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            fun counter() { var n = 0; return fun(step: Int): Int { n += step; return n; }; }
            var tick = counter();
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        using FletVirtualMachine first = new(compilation.Module!, host);
        using FletVirtualMachine second = new(compilation.Module!, host);
        Assert.True(first.Execute().IsSuccess);
        Assert.True(second.Execute().IsSuccess);
        Assert.True(first.TryGetGlobal("tick", out FletValue tick));

        Assert.Equal(FletValue.FromInteger(2), first.InvokeFunctionValue(tick, [FletValue.FromInteger(2)]).Value);
        Assert.Equal(FletValue.FromInteger(5), first.InvokeFunctionValue(tick, [FletValue.FromInteger(3)]).Value);
        Assert.Equal("FLET2028", second.InvokeFunctionValue(tick, [FletValue.FromInteger(1)]).Error?.Code);
        Assert.Equal("FLET2029", first.InvokeFunctionValue(tick, []).Error?.Code);
        Assert.Equal("FLET2028", first.InvokeFunctionValue(FletValue.FromInteger(1), []).Error?.Code);
    }

    [Fact]
    public void InvokeFunctionValue_CallsAClosureOnTheIlModuleThatBuiltIt()
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            fun counter() { var n = 0; return fun(step: Int): Int { n += step; return n; }; }
            export var tick = counter();
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.FailureReason);
        using FletIlCompiledModule module = il.Module!;
        module.Initialize();
        Assert.True(module.TryGetExportedValue("tick", out FletValue tick));

        Assert.Equal(FletValue.FromInteger(4), module.InvokeFunctionValue(tick, [FletValue.FromInteger(4)]).Value);
        Assert.Equal(FletValue.FromInteger(5), module.InvokeFunctionValue(tick, [FletValue.FromInteger(1)]).Value);
        Assert.Equal("FLET2028", module.InvokeFunctionValue(FletValue.FromString("x"), []).Error?.Code);
    }

    [Fact]
    public async Task EventLoop_WakesForWorkPostedFromAnotherThread_AndKeepsAnEarlyWake()
    {
        FletEventLoop loop = new();
        int loopThread = Environment.CurrentManagedThreadId;
        int ranOn = 0;
        Task poster = Task.Run(async () =>
        {
            await Task.Delay(50);
            loop.Post(() => ranOn = Environment.CurrentManagedThreadId);
        });

        Assert.True(loop.RunUntil(() => ranOn != 0, TimeSpan.FromSeconds(10)));
        Assert.Equal(loopThread, ranOn);
        await poster;

        loop.Wake();
        Assert.False(loop.WaitForWork(TimeSpan.FromSeconds(10)));
        Assert.False(loop.RunUntil(() => false, TimeSpan.FromMilliseconds(50)));
    }

    private static FletHost CreateHost(HttpFletModule http, TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddModule(http)
        .Build();

    private static async Task<string> ReadUntilAsync(NetworkStream stream, string marker)
    {
        StringBuilder text = new();
        byte[] buffer = new byte[1];
        while (!text.ToString().EndsWith(marker, StringComparison.Ordinal))
        {
            if (await stream.ReadAsync(buffer) == 0)
                break;
            text.Append((char)buffer[0]);
        }

        return text.ToString();
    }

    private static async Task<string> ReadToEndAsync(NetworkStream stream)
    {
        using MemoryStream received = new();
        await stream.CopyToAsync(received);
        return Encoding.UTF8.GetString(received.ToArray());
    }

    private static int CountOccurrences(string text, string value)
    {
        int count = 0;
        for (int index = text.IndexOf(value, StringComparison.Ordinal);
             index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Unable to locate the repository root.");
    }

    /// <summary>A compiled script with its server listening on a free port, and the loop that runs its handlers.</summary>
    private sealed class ServerHarness : IDisposable
    {
        private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);
        private readonly StringWriter _output;
        private readonly StringWriter _log;
        private readonly IDisposable _runtime;

        private ServerHarness(HttpFletModule http, FletEventLoop loop, IDisposable runtime, StringWriter output,
            StringWriter log)
        {
            Http = http;
            Loop = loop;
            _runtime = runtime;
            _output = output;
            _log = log;
        }

        public HttpFletModule Http { get; }

        public FletEventLoop Loop { get; }

        public int Port => Http.Endpoints.Single().Port;

        public string Output => _output.ToString();

        public string Log => _log.ToString();

        public static ServerHarness Start(string source, string filePath, bool useIl, HttpServerLimits? limits = null)
        {
            StringWriter output = new();
            StringWriter log = new();
            FletEventLoop loop = new();
            HttpFletModule http = new(loop, log, limits) { PortOverride = 0, LogRequests = true };
            FletHost host = CreateHost(http, output);
            FletCompilationResult compilation = FletCompilation.Create(source, filePath).Compile(host);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

            IDisposable runtime;
            if (useIl)
            {
                FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
                Assert.True(il.IsSuccess, il.FailureReason);
                http.AttachRuntime(il.Module!);
                il.Module!.Initialize();
                runtime = il.Module;
            }
            else
            {
                FletVirtualMachine vm = new(compilation.Module!, host);
                http.AttachRuntime(vm);
                FletExecutionResult execution = vm.Execute();
                Assert.True(execution.IsSuccess, execution.Error?.ToString());
                runtime = vm;
            }

            Assert.True(http.IsServing);
            return new ServerHarness(http, loop, runtime, output, log);
        }

        /// <summary>Runs a client scenario on the thread pool while this thread drains the scheduler.</summary>
        public void Run(Func<HttpClient, Task> scenario) => Run(async client =>
        {
            await scenario(client);
            return true;
        });

        public T Run<T>(Func<HttpClient, Task<T>> scenario) => RunRaw(async () =>
        {
            using HttpClient client = new(new SocketsHttpHandler { UseProxy = false })
            {
                BaseAddress = new Uri($"http://127.0.0.1:{Port}"),
                Timeout = Deadline
            };
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
            return await scenario(client);
        });

        public T RunRaw<T>(Func<Task<T>> scenario)
        {
            Task<T> work = Task.Run(scenario);
            work.ContinueWith(_ => Loop.Wake(), TaskScheduler.Default);
            Assert.True(Loop.RunUntil(() => work.IsCompleted, Deadline), "The HTTP scenario did not finish in time.");
            return work.GetAwaiter().GetResult();
        }

        /// <summary>Sends raw bytes and reads until the server closes the connection.</summary>
        public async Task<string> SendRawAsync(string request)
        {
            using TcpClient client = new();
            await client.ConnectAsync(IPAddress.Loopback, Port);
            NetworkStream stream = client.GetStream();
            await stream.WriteAsync(Encoding.Latin1.GetBytes(request));
            return await ReadToEndAsync(stream);
        }

        public void Dispose()
        {
            Http.Dispose();
            _runtime.Dispose();
        }
    }
}
