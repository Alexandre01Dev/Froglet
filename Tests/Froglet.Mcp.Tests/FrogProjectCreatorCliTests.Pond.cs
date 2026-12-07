using System.Net;
using System.Net.Sockets;
using System.Text;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// <c>frog setup</c>'s pond part and <c>frog doctor</c>'s pond line, against a folder registry holding a fake
/// <c>frogengine.pond</c> (a Froglet program that prints what the real pond prints) and a server in this process that
/// answers as <c>pond view --serve</c> does. The real package is tried by hand against the real pond (see the lot's notes).
/// </summary>
public sealed partial class FrogProjectCreatorCliTests
{
    private const string FakeToken = "0123456789abcdefghijklmnopqrstuvwxyz-_ABCDEF";

    /// <summary>What the fake pond's server answers; <c>Page</c>/<c>Engine</c> are what its <c>info</c> op says.</summary>
    private sealed class FakePondServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _stop = new();
        public int Port { get; }
        public bool Page { get; init; } = true;
        public bool Engine { get; init; } = true;
        public List<string> Requests { get; } = [];

        public FakePondServer(bool page = true, bool engine = true)
        {
            Page = page;
            Engine = engine;
            TcpListener probe = new(IPAddress.Loopback, 0);
            probe.Start();
            Port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _ = Task.Run(Serve);
        }

        private async Task Serve()
        {
            while (!_stop.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }
                string path = context.Request.Url!.AbsolutePath;
                lock (Requests)
                    Requests.Add($"{context.Request.HttpMethod} {context.Request.Url!.PathAndQuery} token={context.Request.Headers["X-Pond-Token"] == FakeToken}");
                string body;
                int status = 200;
                string type = "text/html";
                if (path == "/embed")
                {
                    body = context.Request.QueryString["host"] == "http://froglet-host.localhost"
                        ? (Page ? "<html><script data-channel=\"fetch:api/message\"></script></html>" : "<html><p>Tadpole's page is not installed with this pond</p></html>")
                        : "embed needs ?host=";
                    status = context.Request.QueryString["host"] == "http://froglet-host.localhost" ? 200 : 400;
                }
                else if (path == "/api/message" && context.Request.Headers["X-Pond-Token"] == FakeToken)
                {
                    using StreamReader reader = new(context.Request.InputStream);
                    string request = await reader.ReadToEndAsync();
                    string answer = request.Contains("\\\"op\\\":\\\"files\\\"", StringComparison.Ordinal)
                        ? "{\"id\":2,\"ok\":{\"files\":[]}}"
                        : "{\"id\":1,\"ok\":{\"pond\":1,\"page\":" + (Page ? "true" : "false") + ",\"engine\":" + (Engine ? "true" : "false") +
                          ",\"engine_problem\":" + (Engine ? "null" : "\"dotnet not found: install the .NET 10 runtime (https://dotnet.microsoft.com/download), or set POND_DOTNET\"") +
                          ",\"version\":\"0.2.0\"}}";
                    body = System.Text.Json.JsonSerializer.Serialize(new { channel = "api", payload = answer });
                    type = "application/json";
                }
                else
                {
                    body = "{\"error\":\"missing token\"}";
                    status = 403;
                }
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                context.Response.StatusCode = status;
                context.Response.ContentType = type;
                context.Response.OutputStream.Write(bytes);
                context.Response.Close();
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Close();
        }
    }

    /// <summary>
    /// A fake <c>frogengine.pond</c> published to a folder registry: a Froglet command that answers <c>--version</c> with
    /// the lines of pond 0.2 and <c>view</c> with the serve line of a server at <paramref name="port"/>.
    /// </summary>
    private async Task<string> PublishFakePond(string registry, string version, int port, string pageLine, string engineLine)
    {
        string serveLine = "{\\\"pond\\\":1,\\\"url\\\":\\\"http://127.0.0.1:" + port + "/embed#token=" + FakeToken + "\\\",\\\"port\\\":" + port +
                           ",\\\"token\\\":\\\"" + FakeToken + "\\\",\\\"project\\\":\\\"/fake\\\"}";
        string source = string.Join("\n",
            "/// A fake pond for frog setup's tests.",
            "export fun main(args: List<String>): Int {",
            "    var mode = \"\"",
            "    for (a in args) {",
            "        if (mode == \"\") {",
            "            mode = a",
            "        }",
            "    }",
            "    if (mode == \"--version\") {",
            "        print(\"pond " + version + "\")",
            "        print(\"features: view view-serve view-check\")",
            "        print(\"page: " + pageLine + "\")",
            "        print(\"engine: " + engineLine + "\")",
            "        return 0",
            "    }",
            "    if (mode == \"view\") {",
            "        print(\"" + serveLine + "\")",
            "        return 0",
            "    }",
            "    return 64",
            "}",
            "");
        string folder = $"fake-pond-{version}-{port}";
        _folder.Write($"{folder}/pond.flet", source);
        _folder.Write($"{folder}/project.pad", string.Join("\n",
            "project frogengine.pond {",
            $"    version     = \"{version}\"",
            "    froglet     = \"0.1\"",
            "    description = \"A fake pond for frog setup's tests\"",
            "    license     = \"MIT\"",
            "    include std",
            "    commands {",
            "        pond { function = main, description = \"A fake pond\" }",
            "    }",
            "}",
            ""));
        _folder.Write($"{folder}/LICENSE-MIT", "MIT");
        FrogRun published = await Frog(folder, null, "publish", "--registry", registry, "--no-sign");
        ExpectExit(0, published);
        return folder;
    }
    /// <summary>The launchers of a tool are links to the installed frog.exe on Windows: a copy of this frog goes in the frog home.</summary>
    private void PutFrogInTheHome()
    {
        if (!OperatingSystem.IsWindows())
            return;
        string bin = _folder.Full("frog-home/bin");
        Directory.CreateDirectory(bin);
        CopyTree(Path.GetDirectoryName(RepositoryLayout.FrogAssemblyPath)!, bin);
    }

    /// <summary>The command a tool adds must not be hidden by a pond of the machine's own: its ~/.frog/bin leaves the PATH of the frog under test.</summary>
    private void WithoutTheUsersFrogBin() =>
        _environment["PATH"] = string.Join(Path.PathSeparator,
            (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Where(entry => !entry.Contains(".frog", StringComparison.OrdinalIgnoreCase)));

    private string OlderPond(string text = "an older pond")
    {
        string bin = _folder.Full("frog-home/bin");
        Directory.CreateDirectory(bin);
        string file = Path.Combine(bin, OperatingSystem.IsWindows() ? "pond.exe" : "pond");
        File.WriteAllText(file, OperatingSystem.IsWindows() ? text : "#!/bin/sh\necho \"pond 0.1.0\"\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return file;
    }

    private async Task<(string Registry, FakePondServer Server)> FakePondSetUp(string pageLine = "FAKEHOME/view", string engineLine = "FAKEHOME/engine/tadpole.dll",
        bool page = true, bool engine = true, string version = "0.2.0")
    {
        FakePondServer server = new(page, engine);
        string registry = _folder.Full("registry");
        Directory.CreateDirectory(registry);
        await PublishFakePond(registry, version, server.Port, pageLine, engineLine);
        PutFrogInTheHome();
        _environment["FROG_REGISTRY"] = registry;
        WithoutTheUsersFrogBin();
        return (registry, server);
    }

    [Fact(Timeout = Timeout)]
    public async Task SetupInstallsPondPutsAnOlderOneAsideAndChecksItsPage()
    {
        (string registry, FakePondServer server) = await FakePondSetUp();
        using FakePondServer __ = server;
        string older = OlderPond();

        FrogRun setup = await Frog(null, null, "setup", "--only", "pond");
        ExpectExit(0, setup);
        string all = setup.Output + setup.Error;
        Assert.Contains("an older pond", all);
        Assert.Contains("pond 0.2.0 with page and engine", setup.Output);
        Assert.Contains("pond --version: 0.2.0", setup.Output);
        Assert.Contains("/embed answers 200 with the token, the page is served", setup.Output);
        Assert.Contains("the Tadpole engine answers", setup.Output);

        // The older pond is kept, not lost, and the launcher took its place.
        string[] kept = Directory.GetFiles(_folder.Full("frog-home/bin/backup"));
        Assert.Single(kept);
        Assert.StartsWith("pond-", Path.GetFileName(kept[0]));
        Assert.NotEqual(File.ReadAllText(kept[0]), "");
        Assert.True(File.Exists(older), "the launcher is where the older pond was");
        Assert.True(File.Exists(_folder.Full("frog-home/tools/frogengine.pond/tool.json")));

        // The page was asked the way an editor asks, with the editor's origin and the token.
        lock (server.Requests)
        {
            Assert.Contains(server.Requests, request => request.StartsWith("GET /embed?host=", StringComparison.Ordinal) && request.EndsWith("token=True", StringComparison.Ordinal));
            Assert.Contains(server.Requests, request => request.StartsWith("POST /api/message", StringComparison.Ordinal) && request.EndsWith("token=True", StringComparison.Ordinal));
        }

        // Again: nothing changes, and it still checks.
        FrogRun again = await Frog(null, null, "setup", "--only", "pond");
        ExpectExit(0, again);
        Assert.Contains("is up to date", again.Output + again.Error);
        Assert.Contains("pond 0.2.0 with page and engine", again.Output);
        Assert.Contains("Nothing to do.", again.Output);
        Assert.Single(Directory.GetFiles(_folder.Full("frog-home/bin/backup")));
        _ = registry;
    }

    [Fact(Timeout = Timeout)]
    public async Task SetupSaysTheGraphEngineIsMissingButKeepsPondWithItsPage()
    {
        (string _, FakePondServer server) = await FakePondSetUp(engineLine: "none (dotnet not found: install the .NET 10 runtime)", engine: false);
        using FakePondServer __ = server;

        FrogRun setup = await Frog(null, null, "setup", "--only", "pond");
        ExpectExit(0, setup);
        Assert.Contains("pond 0.2.0 with page, without the graph engine", setup.Output);
        Assert.Contains("dotnet not found", setup.Output);
        Assert.Contains(".NET 10 runtime", setup.Output);

        FrogRun doctor = await Frog(null, null, "doctor");
        string line = doctor.Output.Split('\n').First(text => text.Contains("pond ", StringComparison.Ordinal) && text.Contains("page", StringComparison.Ordinal));
        Assert.Contains("page ✓", line);
        Assert.Contains("engine ✗ none", line);
    }

    [Fact(Timeout = Timeout)]
    public async Task SetupFailsWithTheExactFixWhenPondServesNoPage()
    {
        (string _, FakePondServer server) = await FakePondSetUp(pageLine: "none (`frog setup` installs it)", page: false);
        using FakePondServer __ = server;

        FrogRun setup = await Frog(null, null, "setup", "--only", "pond");
        ExpectExit(1, setup);
        string all = setup.Output + setup.Error;
        Assert.Contains("pond serves its API only", all);
        Assert.Contains("frog tool update frogengine.pond", all);
        Assert.DoesNotContain("with page and engine", all);

        FrogRun doctor = await Frog(null, null, "doctor");
        ExpectExit(1, doctor);
        Assert.Contains("page ✗ none", doctor.Output);
    }

    [Fact(Timeout = Timeout)]
    public async Task SetupPutsTheOlderPondBackWhenThePackageIsNotThere()
    {
        string registry = _folder.Full("empty-registry");
        Directory.CreateDirectory(registry);
        PutFrogInTheHome();
        _environment["FROG_REGISTRY"] = registry;
        WithoutTheUsersFrogBin();
        string older = OlderPond("an older pond that stays");

        FrogRun setup = await Frog(null, null, "setup", "--only", "pond");
        ExpectExit(1, setup);
        string all = setup.Output + setup.Error;
        Assert.Contains("frogengine.pond", all);
        Assert.Contains("--no-pond", all);
        Assert.Equal(OperatingSystem.IsWindows() ? "an older pond that stays" : File.ReadAllText(older), File.ReadAllText(older));
        Assert.True(File.Exists(older), "the older pond is back where it was");
        Assert.Empty(Directory.GetFiles(_folder.Full("frog-home/bin/backup")));
    }

    [Fact(Timeout = Timeout)]
    public async Task NoPondLeavesPondOutOfTheDefaultSetup()
    {
        // An empty release folder: nothing to install, so the other parts say so; pond is not looked at.
        string release = _folder.Full("release");
        Directory.CreateDirectory(release);
        File.WriteAllText(Path.Combine(release, "release.json"), "{\"version\":\"9.9.9\",\"tag\":\"frog-v9.9.9\",\"files\":{}}");
        FrogRun setup = await Frog(null, null, "setup", "--no-pond", "--from", release, "--yes");
        Assert.DoesNotContain("pond ·", setup.Output + setup.Error);
        Assert.DoesNotContain("frogengine.pond", setup.Output + setup.Error);

        FrogRun only = await Frog(null, null, "setup", "--only", "nothing");
        ExpectExit(64, only);
        Assert.Contains("pond", only.Output + only.Error);
    }

    [Fact(Timeout = Timeout)]
    public async Task DoctorSaysPondIsNotInstalledAndHowToGetIt()
    {
        WithoutTheUsersFrogBin();
        FrogRun doctor = await Frog(null, null, "doctor");
        string line = doctor.Output.Split('\n').First(text => text.Contains("pond ", StringComparison.Ordinal) || text.Contains("pond  ", StringComparison.Ordinal));
        Assert.Contains("not installed", doctor.Output);
        Assert.Contains("frog setup --only pond", doctor.Output);
        _ = line;
    }
}
