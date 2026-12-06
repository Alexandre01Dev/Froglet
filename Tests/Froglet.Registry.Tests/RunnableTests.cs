using Froglet.ProjectSystem;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Registry.Web;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// Runnable examples (class A): the examples a page marks, the project they compile in (archives checked against
/// their integrity, pure Froglet only), the registry's runnable API and pages, and the sandboxed frame the code runs
/// in. The run itself happens in the reader's browser; the registry never executes package code.
/// </summary>
public sealed partial class RunnableTests
{
    [Fact]
    public void ExamplesAreTheFencesMarkedRunWithTheirOutput()
    {
        string page = """
            # Title

            ```froglet run
            print(1);
            ```

            ```output
            1
            ```

            ```froglet
            print("static");
            ```

            ~~~flet run
            print(2);
            ~~~
            ```output
            2
            ```

            ```froglet run
            print(3);
            ```
            Some text, then an output block too far away.
            ```output
            not this one
            ```
            """;
        IReadOnlyList<FrogRunnableExample> examples = FrogRunnableExamples.Extract("README.md", page);
        Assert.Equal(3, examples.Count);
        Assert.Equal(("print(1);", "1", 3), (examples[0].Code, examples[0].ExpectedOutput, examples[0].Line));
        Assert.Equal(("print(2);", "2"), (examples[1].Code, examples[1].ExpectedOutput));
        Assert.Equal(("print(3);", (string?)null), (examples[2].Code, examples[2].ExpectedOutput));
        Assert.Single(FrogRunnableExamples.Extract("x.md", "```froglet run\nprint(1);")); // an unclosed fence runs to the end
        Assert.All(examples, example => Assert.Equal("console", example.Surface));
        Assert.Equal("preview", FrogRunnableExamples.Extract("x.md", "```froglet run surface=preview\nprint(1);\n```").Single().Surface);
        Assert.Equal("console", FrogRunnableExamples.SurfaceOf("run"));
        Assert.True(FrogRunnableExamples.ShowsValues("run"));
        Assert.False(FrogRunnableExamples.ShowsValues("run values=off"));
        Assert.True(FrogRunnableExamples.ShowsValues("run values=offish"));
        Assert.True(FrogRunnableExamples.SameOutput("a  \r\nb\n\n", "a\nb"));
        Assert.False(FrogRunnableExamples.SameOutput("a\nb", "a\nc"));
    }

    private static (byte[] Json, byte[] Text) LibraryArchives(RegistryFixture registry, string textVersion = "0.1.0", string capabilities = "")
    {
        byte[] text = registry.Archive("text", textVersion, source: "export fun bracket(word: String): String { return \"[\" + word + \"]\"; }\n",
            manifestExtra: capabilities);
        byte[] json = registry.Archive("json", "1.0.0", source: "import text.{bracket};\nexport fun quote(value: String): String { return \"\\\"\" + bracket(value) + \"\\\"\"; }\n",
            manifestExtra: "dependency text ^0.1.0");
        return (json, text);
    }

    [Fact]
    public async Task AnExampleCompilesAndRunsInAWorkspaceOfVerifiedPackages()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (byte[] json, byte[] text) = LibraryArchives(registry);
        string root = Path.Combine(registry.Root, "workspace");
        string entry = FrogRunnableWorkspace.Prepare(root,
        [
            new FrogRunnablePackage("json", "1.0.0", FrogArchive.Integrity(json), json),
            new FrogRunnablePackage("text", "0.1.0", FrogArchive.Integrity(text), text),
        ]);
        Assert.Equal(Path.Combine(root, FrogRunnableWorkspace.EntryFileName), entry);
        Assert.Contains("include std", File.ReadAllText(Path.Combine(root, $"{FletProjectManifest.DefaultFileName}")));

        // As the playground compiles it: the example imports the package and its dependency.
        const string Example = "import json.{quote};\nimport text.{bracket};\nprint(quote(\"frog\"));\nprint(bracket(\"x\"));\n";
        File.WriteAllText(entry, Example);
        StringWriter output = new();
        FletHost host = new FletHostBuilder().AddStandardLoweringHandlers().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create(Example, entry).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        using FletVirtualMachine machine = new(compilation.Module!, host);
        Assert.True(machine.Execute(new FletExecutionOptions { InstructionBudget = 1_000_000 }).IsSuccess);
        Assert.Equal("\"[frog]\"\n[x]\n", output.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheWorkspaceIncludesTheHostModulesItIsGivenAndOnlyValidNames()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (byte[] json, byte[] text) = LibraryArchives(registry);
        string root = Path.Combine(registry.Root, "workspace");
        FrogRunnablePackage[] packages =
        [
            new FrogRunnablePackage("json", "1.0.0", FrogArchive.Integrity(json), json),
            new FrogRunnablePackage("text", "0.1.0", FrogArchive.Integrity(text), text),
        ];
        FrogRunnableWorkspace.Prepare(root, packages, ["io", "my_mod2"]);
        string manifest = File.ReadAllText(Path.Combine(root, FletProjectManifest.DefaultFileName));
        Assert.Contains("    include std\n    include io\n    include my_mod2\n    dependencies {\n", manifest);

        Directory.Delete(root, recursive: true);
        foreach (string bad in new[] { "", "Io", "1io", "io\n    include http", "a b", new string('a', 65) })
        {
            FrogPackageException refused = Assert.Throws<FrogPackageException>(() => FrogRunnableWorkspace.Prepare(root, packages, [bad]));
            Assert.Contains("Invalid host module name", refused.Message);
            Assert.False(Directory.Exists(root));
        }
        FrogRunnableWorkspace.Prepare(root, packages, [new string('a', 64)]);
    }

    [Fact]
    public async Task AnArchiveThatDoesNotMatchItsIntegrityIsRefusedAndNothingIsWritten()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (byte[] json, byte[] text) = LibraryArchives(registry);
        string root = Path.Combine(registry.Root, "workspace");
        byte[] tampered = (byte[])text.Clone();
        tampered[^30] ^= 0x55;
        FrogPackageException refused = Assert.Throws<FrogPackageException>(() => FrogRunnableWorkspace.Prepare(root,
        [
            new FrogRunnablePackage("json", "1.0.0", FrogArchive.Integrity(json), json),
            new FrogRunnablePackage("text", "0.1.0", FrogArchive.Integrity(text), tampered),
        ]));
        Assert.Contains("integrity of text 0.1.0 does not match", refused.Message);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task OnlyPureFrogletPackagesWithTheirWholeClosureRun()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string root = Path.Combine(registry.Root, "workspace");
        FrogRunnablePackage Package(byte[] archive, string name, string version) => new(name, version, FrogArchive.Integrity(archive), archive);

        (byte[] json, byte[] text) = LibraryArchives(registry);
        Assert.Contains("needs text ^0.1.0", Assert.Throws<FrogPackageException>(() =>
            FrogRunnableWorkspace.Prepare(root, [Package(json, "json", "1.0.0")])).Message);
        (byte[] _, byte[] tooNew) = LibraryArchives(registry, textVersion: "0.2.0");
        Assert.Contains("needs text ^0.1.0", Assert.Throws<FrogPackageException>(() =>
            FrogRunnableWorkspace.Prepare(root, [Package(json, "json", "1.0.0"), Package(tooNew, "text", "0.2.0")])).Message);
        Assert.Contains("listed twice", Assert.Throws<FrogPackageException>(() =>
            FrogRunnableWorkspace.Prepare(root, [Package(text, "text", "0.1.0"), Package(text, "text", "0.1.0")])).Message);
        Assert.Contains("holds", Assert.Throws<FrogPackageException>(() =>
            FrogRunnableWorkspace.Prepare(root, [Package(text, "text", "0.9.0")])).Message);

        byte[] network = registry.Archive("weather", source: "include http;\nexport fun f(): Int { return 1; }\n", manifestExtra: "capabilities net\ninclude http");
        Assert.Contains("needs net", Assert.Throws<FrogPackageException>(() =>
            FrogRunnableWorkspace.Prepare(root, [Package(network, "weather", "1.0.0")])).Message);
        Assert.Throws<FrogPackageException>(() => FrogRunnableWorkspace.Prepare(root, []));
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task TheRunnableApiListsTheClosureWithItsIntegritiesAndSaysWhyNot()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 100);
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        (byte[] json, byte[] text) = LibraryArchives(registry);
        await registry.PublishAsync(token, text);
        await registry.PublishAsync(token, json);
        await registry.PublishAsync(token, registry.Archive("weather", source: "include http;\nexport fun f(): Int { return 1; }\n",
            manifestExtra: "capabilities net\ninclude http"));

        HttpResponseMessage response = await registry.Http.GetAsync("api/v2/packages/json/1.0.0/runnable");
        Assert.Equal("public, max-age=60, stale-while-revalidate=300", response.Headers.CacheControl!.ToString());
        Assert.Equal("*", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        using JsonDocument answer = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(answer.RootElement.GetProperty("runnable").GetBoolean());
        Dictionary<string, (string Integrity, string Url)> packages = answer.RootElement.GetProperty("packages").EnumerateArray()
            .ToDictionary(p => p.GetProperty("name").GetString()!, p => (p.GetProperty("integrity").GetString()!, p.GetProperty("url").GetString()!));
        Assert.Equal(FrogArchive.Integrity(json), packages["json"].Integrity);
        Assert.Equal(FrogArchive.Integrity(text), packages["text"].Integrity);
        Assert.Equal("/v1/packages/text/0.1.0.zip", packages["text"].Url);
        // The archives the frame downloads are readable cross-origin and anonymously.
        HttpResponseMessage archive = await registry.Http.GetAsync(packages["text"].Url);
        Assert.Equal("*", archive.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.False(archive.Headers.Contains("Access-Control-Allow-Credentials"));

        using JsonDocument refused = JsonDocument.Parse(await registry.Http.GetStringAsync("api/v2/packages/weather/1.0.0/runnable"));
        Assert.False(refused.RootElement.GetProperty("runnable").GetBoolean());
        Assert.Contains("net", refused.RootElement.GetProperty("reason").GetString());
        Assert.Empty(refused.RootElement.GetProperty("packages").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("api/v2/packages/json/9.9.9/runnable")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("api/v2/packages/..%2fx/1.0.0/runnable")).StatusCode);
    }

    [Fact]
    public async Task PagesTurnRunFencesIntoExamplesOnlyWhereTheyCanRun()
    {
        string playground = Path.Combine(Path.GetTempPath(), "playground-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(playground);
        try
        {
            await using RegistryFixture registry = await RegistryFixture.StartAsync(options =>
            {
                options.PublishPerMinute = 100;
                options.PlaygroundDirectory = playground;
            });
            string token = await registry.TokenAsync(await registry.UserAsync("alice"));
            const string Readme = "# Greet\n\n```froglet run\nimport greet.{hello};\nprint(hello(\"you\"));\n```\n\n```output\nhi you\n```\n\n" +
                                  "```froglet run surface=preview\nprint(2);\n```\n\n```froglet run values=off\nprint(3);\n```\n";
            await registry.PublishAsync(token, registry.Archive("greet", files: new Dictionary<string, string> { ["README.md"] = Readme }));
            await registry.PublishAsync(token, registry.Archive("netty", source: "include http;\nexport fun f(): Int { return 1; }\n",
                manifestExtra: "capabilities net\ninclude http", files: new Dictionary<string, string> { ["README.md"] = Readme }));

            string page = await registry.Http.GetStringAsync("/packages/greet");
            Assert.Contains("data-froglet-run data-package=\"greet\" data-version=\"1.0.0\" data-surface=\"console\"", page);
            Assert.Equal(2, RunnableBlock().Count(page));
            // values=off on a fence: that example shows no values after a run; the others do (no attribute).
            Assert.Single(ValuesOff().Matches(page));
            Assert.Contains("data-surface=\"console\" data-values=\"off\"><pre><code class=\"language-froglet\"><span class=\"tok-fn\">print</span>", page);
            Assert.Contains("<div class=\"run-bar\" hidden>", page);                 // revealed by the script only
            Assert.Contains("data-run>Run</button>", page);
            Assert.Contains("data-edit>Edit</button>", page);
            Assert.Contains("<span class=\"tok-kw\">import</span>", page);            // still coloured
            Assert.Contains("<div class=\"label\">Expected output</div>", page);
            Assert.Contains("This example needs an output this site cannot show yet.", page);   // surface=preview
            // A page view costs no request more: the playground is named in a meta tag, nothing from /run/ is loaded.
            RunHost run = RunHost.Of(playground)!;
            int port = registry.Address.Port;
            Assert.Contains($"<meta name=\"froglet-run\" content=\"/run/b/{run.Build}/\" data-frames=\"http://run.localhost:{port}/run/b/{run.Build}/\" data-size=\"{run.Size}\">", page);
            Assert.DoesNotMatch("(src|href)=\"/run/", page);
            Assert.DoesNotContain("modulepreload", page);
            Assert.DoesNotContain("prefetch", page);

            string refused = await registry.Http.GetStringAsync("/packages/netty");
            Assert.DoesNotContain("data-froglet-run", refused);
            Assert.Contains("Not runnable in the browser", refused);
            Assert.DoesNotContain("name=\"froglet-run\"", refused);

            await registry.RunJobsAsync();
            Assert.Contains("data-froglet-run", await registry.Http.GetStringAsync("/docs/greet/1.0.0/"));

            string csp = (await registry.Http.GetAsync("/packages/greet")).Headers.GetValues("Content-Security-Policy").Single();
            WebSecurityTests.AssertStrictPolicy(csp);
            Assert.Contains($"frame-src http://run.localhost:{port};", csp);   // the run origin, and only it
        }
        finally
        {
            Directory.Delete(playground, recursive: true);
        }
    }

    [Fact]
    public async Task WithoutAPlaygroundExamplesStayStatic()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet", files: new Dictionary<string, string>
        {
            ["README.md"] = "```froglet run\nprint(1);\n```\n",
        }));
        string page = await registry.Http.GetStringAsync("/packages/greet");
        Assert.DoesNotContain("name=\"froglet-run\"", page);
        Assert.DoesNotContain("/run/", page);
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/run/runtime.html")).StatusCode);
    }

    [Fact]
    public async Task TheRunFrameIsServedSandboxedFromItsFolderOnly()
    {
        string playground = Path.Combine(Path.GetTempPath(), "playground-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(playground, "_framework"));
        File.WriteAllText(Path.Combine(playground, "runtime.html"), "<!doctype html><title>frame</title>");
        File.WriteAllText(Path.Combine(playground, "_framework", "dotnet.js"), "export const dotnet = {};");
        File.WriteAllBytes(Path.Combine(playground, "_framework", "dotnet.js.br"), [1, 2, 3]);
        File.WriteAllText(Path.Combine(playground, "secret.txt"), "not served");
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "outside.js"), "outside");
        try
        {
            await using RegistryFixture registry = await RegistryFixture.StartAsync(options =>
            {
                options.PlaygroundDirectory = playground;
            });
            RunHost run = RunHost.Of(playground)!;
            HttpResponseMessage frame = await registry.Http.GetAsync($"/run/b/{run.Build}/runtime.html");
            Assert.Equal(HttpStatusCode.OK, frame.StatusCode);
            string csp = frame.Headers.GetValues("Content-Security-Policy").Single();
            Assert.StartsWith("sandbox allow-scripts;", csp);
            Assert.DoesNotContain("allow-same-origin", csp);
            Assert.DoesNotContain("allow-top-navigation", csp);
            Assert.DoesNotContain("allow-popups", csp);
            Assert.DoesNotContain("allow-forms", csp);
            Assert.Contains("connect-src 'self'", csp);
            Assert.Contains("frame-ancestors 'self'", csp);
            Assert.DoesNotContain("'unsafe-eval'", csp);   // 'wasm-unsafe-eval' only: WebAssembly, never eval
            Assert.Equal("SAMEORIGIN", frame.Headers.GetValues("X-Frame-Options").Single());
            Assert.Equal("*", frame.Headers.GetValues("Access-Control-Allow-Origin").Single());
            Assert.False(frame.Headers.Contains("Set-Cookie"));
            // Under the build's id, a year of caching; at the stable address, five minutes; both revalidate cheaply.
            Assert.Equal("public, max-age=31536000, immutable", frame.Headers.CacheControl!.ToString());
            HttpResponseMessage stable = await registry.Http.GetAsync("/run/runtime.html");
            Assert.Equal("public, max-age=300", stable.Headers.CacheControl!.ToString());
            Assert.StartsWith("sandbox allow-scripts;", stable.Headers.GetValues("Content-Security-Policy").Single());
            using HttpRequestMessage again = new(HttpMethod.Get, "/run/runtime.html");
            again.Headers.IfNoneMatch.Add(stable.Headers.ETag!);
            Assert.Equal(HttpStatusCode.NotModified, (await registry.Http.SendAsync(again)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/run/b/0123456789abcdef/runtime.html")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/run/b/" + run.Build + "/secret.txt")).StatusCode);

            using HttpRequestMessage brotli = new(HttpMethod.Get, "/run/_framework/dotnet.js");
            brotli.Headers.TryAddWithoutValidation("Accept-Encoding", "br");
            HttpResponseMessage compressed = await registry.Http.SendAsync(brotli);
            Assert.Equal("br", compressed.Content.Headers.ContentEncoding.Single());
            Assert.Equal("text/javascript", compressed.Content.Headers.ContentType!.MediaType);
            Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/run/monaco/vs/loader.js")).StatusCode);

            foreach (string path in new[] { "/run/secret.txt", "/run/../outside.js", "/run/%2e%2e/outside.js", "/run/..%2foutside.js",
                         "/run/_framework/..%2f..%2foutside.js", "/run/monaco/..%2fruntime.html", $"/run/b/{run.Build}/..%2fsecret.txt", $"/run/b/{run.Build}/%2e%2e/outside.js", "/run/monaco/%2e%2e/%2e%2e/outside.js", "/run/.hidden.js", "/run/a//b.js", "/run/" })
            {
                HttpResponseMessage response = await registry.Http.GetAsync(path);
                Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, $"{path}: {response.StatusCode}");
                Assert.DoesNotContain("outside", await response.Content.ReadAsStringAsync());
            }
        }
        finally
        {
            Directory.Delete(playground, recursive: true);
            File.Delete(Path.Combine(Path.GetTempPath(), "outside.js"));
        }
    }

    private static async Task<HttpResponseMessage> OnRunHost(RegistryFixture registry, HttpMethod method, string path, string? host = null)
    {
        using HttpRequestMessage request = new(method, path);
        request.Headers.Host = host ?? $"run.localhost:{registry.Address.Port}";
        if (method == HttpMethod.Put)
            request.Content = new ByteArrayContent([1, 2, 3]);
        return await registry.Http.SendAsync(request);
    }

    /// <summary>
    /// The run host (run.localhost on a local registry): a real origin for the frames, so they can start a worker and
    /// use the HTTP cache, still sandboxed, framed by the registry only, and serving nothing but the frames' files,
    /// the runnable API and the archives.
    /// </summary>
    [Fact]
    public async Task TheRunHostServesTheFramesAndNothingElse()
    {
        string playground = Path.Combine(Path.GetTempPath(), "playground-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(playground);
        File.WriteAllText(Path.Combine(playground, "runtime.html"), "<!doctype html><title>frame</title>");
        try
        {
            await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PlaygroundDirectory = playground);
            string token = await registry.TokenAsync(await registry.UserAsync("alice"));
            await registry.PublishAsync(token, registry.Archive("greet"));
            int port = registry.Address.Port;
            RunHost run = RunHost.Of(playground)!;

            HttpResponseMessage frame = await OnRunHost(registry, HttpMethod.Get, $"/run/b/{run.Build}/runtime.html");
            Assert.Equal(HttpStatusCode.OK, frame.StatusCode);
            string csp = frame.Headers.GetValues("Content-Security-Policy").Single();
            Assert.StartsWith("sandbox allow-scripts allow-same-origin;", csp);
            Assert.DoesNotContain("allow-top-navigation", csp);
            Assert.DoesNotContain("allow-popups", csp);
            Assert.DoesNotContain("allow-forms", csp);
            Assert.DoesNotContain("allow-modals", csp);
            Assert.Contains("connect-src 'self';", csp);
            // The runtime frame has nothing to style or show: no style, font or image source, inline or not.
            Assert.Contains("style-src 'none'; font-src 'none'; img-src 'none';", csp);
            Assert.Contains($"frame-ancestors http://127.0.0.1:{port} http://localhost:{port};", csp);
            Assert.DoesNotContain("'unsafe-eval'", csp);
            Assert.False(frame.Headers.Contains("X-Frame-Options"));          // framed cross-origin: frame-ancestors decides
            Assert.Equal("public, max-age=31536000, immutable", frame.Headers.CacheControl!.ToString());
            Assert.Equal(HttpStatusCode.OK, (await OnRunHost(registry, HttpMethod.Get, "/api/v2/packages/greet/1.0.0/runnable")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await OnRunHost(registry, HttpMethod.Get, "/v1/packages/greet/1.0.0.zip")).StatusCode);

            foreach ((HttpMethod method, string path) in new[]
                     {
                         (HttpMethod.Get, "/"), (HttpMethod.Get, "/account"), (HttpMethod.Get, "/login"), (HttpMethod.Get, "/packages/greet"),
                         (HttpMethod.Get, "/docs/greet/1.0.0/"), (HttpMethod.Get, "/api/v2/packages/greet"), (HttpMethod.Get, "/v1/packages/greet"),
                         (HttpMethod.Get, "/static/app.js"), (HttpMethod.Put, "/v1/packages"), (HttpMethod.Post, "/logout"),
                         (HttpMethod.Post, "/api/v2/me/keys"), (HttpMethod.Get, "/api/v2/packages/greet/1.0.0/runnable/x"),
                     })
            {
                HttpResponseMessage response = await OnRunHost(registry, method, path);
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{method} {path} on the run host: {response.StatusCode}");
                Assert.False(response.Headers.Contains("Set-Cookie"));
            }
            // The registry's own host is unchanged: its pages are not the run host's.
            Assert.Equal(HttpStatusCode.OK, (await registry.Http.GetAsync("/packages/greet")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await OnRunHost(registry, HttpMethod.Get, "/packages/greet", $"run.localhost.evil:{port}")).StatusCode);
        }
        finally
        {
            Directory.Delete(playground, recursive: true);
        }
    }

    [Fact]
    public async Task AConfiguredRunOriginIsAnotherHostOrTheRegistryDoesNotStart()
    {
        string playground = Path.Combine(Path.GetTempPath(), "playground-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(playground);
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => RegistryFixture.StartAsync(options =>
            {
                options.PublicUrl = new Uri("https://frogpkg.example");
                options.RunOrigin = new Uri("https://frogpkg.example:8443");
            }));
            await Assert.ThrowsAsync<InvalidOperationException>(() => RegistryFixture.StartAsync(options =>
                options.RunOrigin = new Uri("https://run.frogpkg.example/frames/")));

            // A public registry without a run origin: examples stay static.
            await using (RegistryFixture registry = await RegistryFixture.StartAsync(options =>
                         {
                             options.PublicUrl = new Uri("https://frogpkg.example");
                             options.PlaygroundDirectory = playground;
                         }))
            {
                string token = await registry.TokenAsync(await registry.UserAsync("alice"));
                await registry.PublishAsync(token, registry.Archive("greet", files: new Dictionary<string, string> { ["README.md"] = "```froglet run\nprint(1);\n```\n" }));
                string page = await registry.Http.GetStringAsync("/packages/greet");
                Assert.DoesNotContain("name=\"froglet-run\"", page);
                Assert.Contains("frame-src 'none'", (await registry.Http.GetAsync("/packages/greet")).Headers.GetValues("Content-Security-Policy").Single());
            }

            // With one: pages name it, frame it, and it is the run host.
            await using (RegistryFixture registry = await RegistryFixture.StartAsync(options =>
                         {
                             options.PublicUrl = new Uri("https://frogpkg.example");
                             options.RunOrigin = new Uri("https://frogpkg-run.example");
                             options.PlaygroundDirectory = playground;
                         }))
            {
                string token = await registry.TokenAsync(await registry.UserAsync("alice"));
                await registry.PublishAsync(token, registry.Archive("greet", files: new Dictionary<string, string> { ["README.md"] = "```froglet run\nprint(1);\n```\n" }));
                HttpResponseMessage page = await registry.Http.GetAsync("/packages/greet");
                Assert.Contains("data-frames=\"https://frogpkg-run.example/run/b/", await page.Content.ReadAsStringAsync());
                Assert.Contains("frame-src https://frogpkg-run.example;", page.Headers.GetValues("Content-Security-Policy").Single());
                HttpResponseMessage onRun = await OnRunHost(registry, HttpMethod.Get, "/account", "frogpkg-run.example");
                Assert.Equal(HttpStatusCode.NotFound, onRun.StatusCode);
                Assert.Contains("frame-ancestors https://frogpkg.example;", onRun.Headers.GetValues("Content-Security-Policy").Single());
                // run.localhost means nothing to a public registry.
                Assert.Equal(HttpStatusCode.OK, (await OnRunHost(registry, HttpMethod.Get, "/packages/greet", "run.localhost")).StatusCode);
            }
        }
        finally
        {
            Directory.Delete(playground, recursive: true);
        }
    }

    [Fact]
    public async Task TextFilesWithoutABrotliCopyAreCompressedOnce()
    {
        string playground = Path.Combine(Path.GetTempPath(), "playground-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(playground, "lib"));
        string text = string.Concat(Enumerable.Repeat("export const answer = () => 42;\n", 400));
        File.WriteAllText(Path.Combine(playground, "lib", "big.js"), text);
        try
        {
            await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PlaygroundDirectory = playground);
            for (int round = 0; round < 2; round++)
            {
                using HttpRequestMessage request = new(HttpMethod.Get, "/run/lib/big.js");
                request.Headers.TryAddWithoutValidation("Accept-Encoding", "br");
                HttpResponseMessage response = await registry.Http.SendAsync(request);
                Assert.Equal("br", response.Content.Headers.ContentEncoding.Single());
                byte[] body = await response.Content.ReadAsByteArrayAsync();
                Assert.True(body.Length < text.Length / 10, $"{body.Length} bytes");
                using System.IO.Compression.BrotliStream brotli = new(new MemoryStream(body), System.IO.Compression.CompressionMode.Decompress);
                Assert.Equal(text, new StreamReader(brotli).ReadToEnd());
                Assert.EndsWith("-br\"", response.Headers.ETag!.Tag);
            }
            // Without Brotli in Accept-Encoding, the file as it is.
            Assert.Equal(text, await registry.Http.GetStringAsync("/run/lib/big.js"));
        }
        finally
        {
            Directory.Delete(playground, recursive: true);
        }
    }

    /// <summary>The scripts of the component, read as text: what they may and may not do.</summary>
    [Fact]
    public void TheComponentsScriptsKeepTheFramesIsolated()
    {
        string wwwroot = Path.Combine(RepositoryRoot(), "Web", "Froglet.Playground.Wasm", "wwwroot");
        string Read(string name) => File.ReadAllText(Path.Combine(wwwroot, name));
        string host = Read("froglet-runnable.js");
        // One frame (the runtime), from the run origin, refused on the page's own; still sandboxed. No editor frame:
        // the block is its own editor, and nothing of Monaco is left.
        Assert.Single(SandboxAttribute().Matches(host));
        Assert.Contains("frame.setAttribute(\"sandbox\", \"allow-scripts allow-same-origin\");", host);
        Assert.Single(SandboxedFrameCall().Matches(host));
        Assert.Contains("if (origin === location.origin || origin === \"null\")", host);
        Assert.Contains("if (event.source !== this.frame.contentWindow || event.origin !== this.origin) return;", host);
        Assert.DoesNotContain("\"*\")", host);                                           // posts to the frames' origin only
        Assert.Contains("parseRuntimeToHost(event.data)", host);                          // and takes only what parses
        Assert.Contains("span.textContent = text;", host);                                 // output is text
        Assert.DoesNotContain("editor.html", host);
        Assert.False(File.Exists(Path.Combine(wwwroot, "editor.html")));
        Assert.False(File.Exists(Path.Combine(wwwroot, "editor-frame.js")));

        string code = Read("froglet-code.js");
        // What a run or the language server sends (values, messages, completion labels) is text, cut to a length.
        Assert.Contains("chip.textContent = valueLabel(entries);", code);
        Assert.Contains("item.textContent = value;", code);
        Assert.Contains("            line.textContent = label;", code);
        Assert.Contains("label.textContent = item.label.slice(0, MAX_LABEL_CHARS);", code);
        Assert.Contains("detail.textContent = item.detail.slice(0, MAX_LABEL_CHARS);", code);
        Assert.Contains("node.textContent = body;", code);
        // The frame belongs to what scrolls: the values at the ends of the lines scroll inside it and are cut by it
        // (regression: drawn past the frame, over the page). A long value is cut, its whole label in its title.
        Assert.Contains("this.stack.style[`border${side}`] =", code);
        Assert.Contains("pre.style.border = \"0\";", code);
        Assert.Contains("chip.title = ", code);
        // The language server's answers (hover, signature, completion doc) are text; its only link is a checked
        // documentation path, opened without opener or referrer.
        Assert.Contains("element.textContent = String(part.text).slice(0, 2000);", code);
        Assert.Contains("strong.textContent = activeLabel;", code);
        Assert.Contains("note.textContent = doc;", code);
        Assert.Contains("element.rel = \"noopener noreferrer\";", code);
        Assert.Contains("window.open(page, \"_blank\", \"noopener,noreferrer\");", code);
        string css = Read("froglet-code.css");
        Assert.Matches(@"\.fc-value \{[^}]*max-width: 44ch; overflow: hidden; text-overflow: ellipsis;", css);

        string runtime = Read("runtime-frame.js");
        Assert.Contains("if (event.source !== window.parent) return;", runtime);
        Assert.Contains("parseHostToRuntime(event.data)", runtime);
        Assert.Contains("credentials: \"omit\"", runtime);
        Assert.Contains("/^\\/v1\\/packages\\/", runtime);                          // archives from the registry's v1 only
        Assert.Contains("outputLimit: MAX_OUTPUT_CHARS, trace: request.trace,", runtime);
        Assert.Contains("}, { timeoutMs: TIMEOUT_MS });", runtime);

        // The page's own script imports the component on a click, and from the build's folder only.
        string app = File.ReadAllText(Path.Combine(RepositoryRoot(), "Froglet.Registry", "Web", "Assets", "app.js"));
        Assert.Contains("/^\\/run\\/b\\/[0-9a-f]{16}\\/$/.test(runBase) && framesOrigin && framesOrigin[0] !== location.origin", app);
        int click = app.IndexOf("document.addEventListener(\"click\", function (event) {\n      var target = event.target instanceof Element ? event.target : null;\n      var block", StringComparison.Ordinal);
        Assert.True(click > 0 && app.IndexOf("import(runBase", StringComparison.Ordinal) > click, "the component is imported only in the click handler");
        Assert.Single(DynamicImport().Matches(app));

        foreach (string name in new[] { "froglet-runnable.js", "froglet-code.js", "froglet-code.css", "runtime-frame.js", "froglet-embed.js", "runtime.html" })
        {
            string script = Read(name);
            Assert.DoesNotContain("innerHTML", script);
            Assert.DoesNotContain("outerHTML", script);
            Assert.DoesNotContain("insertAdjacentHTML", script);
            Assert.DoesNotContain("document.write", script);
            Assert.DoesNotContain("document.cookie", script);
            Assert.DoesNotContain("localStorage", script);
            Assert.DoesNotContain("eval(", script);
            Assert.DoesNotContain("new Function", script);
            Assert.DoesNotContain("http://", script);
            Assert.DoesNotContain("https://", script);                          // no CDN
            Assert.DoesNotContain("monaco", script, StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain("<script>", Read("runtime.html"));
    }

    /// <summary>The editor's keywords are the compiler's: a keyword the language gains is coloured in the editor too.</summary>
    [Fact]
    public void TheEditorsKeywordsAreTheCompilers()
    {
        string code = File.ReadAllText(Path.Combine(RepositoryRoot(), "Web", "Froglet.Playground.Wasm", "wwwroot", "froglet-code.js"));
        int start = code.IndexOf("export const KEYWORDS = Object.freeze([", StringComparison.Ordinal);
        int end = code.IndexOf("]);", start, StringComparison.Ordinal);
        string[] editor = QuotedWord().Matches(code[start..end]).Select(match => match.Groups[1].Value).ToArray();
        string[] compiler = Enum.GetValues<Froglet.Syntax.SyntaxKind>()
            .Select(kind => kind.ToString())
            .Where(name => name.EndsWith("Keyword", StringComparison.Ordinal))
            .Select(name => name[..^"Keyword".Length].ToLowerInvariant())
            .Where(text => Froglet.Syntax.SyntaxFacts.GetKeywordKind(text).ToString().EndsWith("Keyword", StringComparison.Ordinal))
            .Distinct()
            .ToArray();
        Assert.Equal(compiler.Order(), editor.Order());
        Assert.All(editor, word => Assert.NotEqual(Froglet.Syntax.SyntaxKind.IdentifierToken, Froglet.Syntax.SyntaxFacts.GetKeywordKind(word)));
    }

    /// <summary>
    /// A block keeps its colours when it becomes its own editor: froglet-code.js's lexer gives every character the
    /// class the server's FrogletHighlighter gave it, on the repository's examples and on 800 seeded random sources.
    /// Needs node on the PATH (as the rest of the component's tests); without it, says so and checks nothing.
    /// </summary>
    [Fact]
    public void TheEditorColoursCodeAsTheServerDoes()
    {
        string root = RepositoryRoot();
        List<string> sources = Directory.EnumerateFiles(Path.Combine(root, "Examples"), "*.flet", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(File.ReadAllText)
            .Where(text => text.Length <= Web.FrogletHighlighter.MaxChars)
            .Take(400)
            .ToList();
        string[] pieces =
        [
            "var", "const", "fun", "return", "if", "else", "for", "in", "true", "null", "class", "this", "import",
            "foo", "Bar", "_x", "x1", "été", "名前", "Point", "print",
            "12", "3.5", "12px", "1.5rem", "7min", "3mx", "9_", "4s", "2.turn", "10vh", "1e5", "007",
            "\"a\"", "\"x${y}z\"", "\"${\"n\"}\"", "\"unterminated", "\"esc\\\"q\"", "\"${a /* c */ }\"", "\"${ {} }\"", "\"${",
            "\"\\", "\"\\$", "\"${a // c", "\"${\"in${x}\"}\"",
            "// c", "/* b */", "/* open", "/**/", "/", "*",
            "(", ")", "{", "}", "[", "]", ".", "..", "?.", "??", "??=", "&&", "||", "&", "|", "#", "$", "@", ";", ",",
            "=>", "==", "!=", "!", "+=", "<=", "<", ">", "%", "~", "`", "'", "\\",
            " ", " ", "  ", "\t", "\n", "\n", "\r\n", "\r", "\f", "\u00a0", "\ud83d\udc38",
        ];
        Random random = new(20261203);
        for (int index = 0; index < 800; index++)
        {
            int count = random.Next(0, 40);
            System.Text.StringBuilder text = new();
            for (int piece = 0; piece < count; piece++)
                text.Append(pieces[random.Next(pieces.Length)]);
            sources.Add(text.ToString());
        }

        string[]? editor = NodeClasses(root, sources);
        if (editor is null)
        {
            Console.WriteLine("node is not on the PATH: the editor's colours were not compared with the server's.");
            return;
        }
        Assert.Equal(sources.Count, editor.Length);
        for (int index = 0; index < sources.Count; index++)
        {
            string source = sources[index];
            string server = ServerClasses(Web.FrogletHighlighter.Highlight(source).ToString());
            Assert.Equal(source.Length, server.Length);
            for (int position = 0; position < source.Length; position++)
            {
                if (source[position] is '\r' or '\n')
                    continue;   // a newline is a token on both sides, and invisible
                if (server[position] != editor[index][position])
                {
                    int from = Math.Max(0, position - 20);
                    Assert.Fail($"source {index}, character {position}: server '{server[position]}', editor '{editor[index][position]}' in " +
                                System.Text.Json.JsonSerializer.Serialize(source[from..Math.Min(source.Length, position + 20)]));
                }
            }
        }
    }

    /// <summary>One letter per UTF-16 unit of the highlighted HTML's text: the class of the span it is in.</summary>
    private static string ServerClasses(string html)
    {
        System.Text.StringBuilder classes = new();
        char current = '.';
        int index = 0;
        while (index < html.Length)
        {
            if (html.AsSpan(index).StartsWith("<span class=\""))
            {
                int quote = html.IndexOf('"', index + 13);
                current = html[(index + 13)..quote] switch
                {
                    "tok-kw" => 'k', "tok-str" => 's', "tok-num" => 'n', "tok-com" => 'c', "tok-type" => 't', "tok-fn" => 'f',
                    "tok-punct" => 'p', _ => '?',
                };
                index = html.IndexOf('>', quote) + 1;
                continue;
            }
            if (html.AsSpan(index).StartsWith("</span>"))
            {
                current = '.';
                index += 7;
                continue;
            }
            int next = html.IndexOf('<', index);
            if (next < 0)
                next = html.Length;
            classes.Append(current, System.Net.WebUtility.HtmlDecode(html[index..next]).Length);
            index = next;
        }
        return classes.ToString();
    }

    private static string[]? NodeClasses(string root, List<string> sources)
    {
        System.Diagnostics.ProcessStartInfo start = new("node", Path.Combine(root, "Web", "Froglet.Playground.Wasm", "test", "highlight-classes.mjs"))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        System.Diagnostics.Process process;
        try
        {
            process = System.Diagnostics.Process.Start(start)!;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
        using (process)
        {
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(System.Text.Json.JsonSerializer.Serialize(sources));
            process.StandardInput.Close();
            Assert.True(process.WaitForExit(60_000), "node did not finish");
            Assert.True(process.ExitCode == 0, error.Result);
            return System.Text.Json.JsonSerializer.Deserialize<string[]>(output.Result);
        }
    }

    [Fact]
    public void TheBuildIdChangesWithThePlaygroundAndTheSizeCountsTheFirstRun()
    {
        string playground = Path.Combine(Path.GetTempPath(), "playground-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(playground, "_framework"));
        try
        {
            File.WriteAllBytes(Path.Combine(playground, "runtime-frame.js"), new byte[1000]);
            File.WriteAllBytes(Path.Combine(playground, "_framework", "dotnet.native.abc.wasm"), new byte[3 * 1024 * 1024]);
            File.WriteAllBytes(Path.Combine(playground, "_framework", "dotnet.native.abc.wasm.br"), new byte[1024 * 1024]);
            File.WriteAllBytes(Path.Combine(playground, "_framework", "dotnet.js.map"), new byte[5 * 1024 * 1024]);
            File.WriteAllBytes(Path.Combine(playground, "froglet-code.js"), new byte[2000]);                // the editor: counted
            File.WriteAllBytes(Path.Combine(playground, "froglet-code.js.br"), new byte[500]);
            File.WriteAllBytes(Path.Combine(playground, "index.html"), new byte[9 * 1024 * 1024]);          // the playground's own page: not
            RunHost first = RunHost.Of(playground)!;
            Assert.Equal(1000 + 500 + 1024 * 1024, first.Bytes);              // Brotli copies, no source map, no other page
            Assert.Equal("1.0 MB", first.Size);
            Assert.Matches("^[0-9a-f]{16}$", first.Build);
            Assert.Equal(first, RunHost.Of(playground));
            File.WriteAllText(Path.Combine(playground, "runtime-frame.js"), "changed");
            Assert.NotEqual(first.Build, RunHost.Of(playground)!.Build);
            Assert.Null(RunHost.Of(null));
            Assert.Null(RunHost.Of(Path.Combine(playground, "missing")));
        }
        finally
        {
            Directory.Delete(playground, recursive: true);
        }
    }

    internal static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    [GeneratedRegex("data-froglet-run ")]
    private static partial Regex RunnableBlock();

    [GeneratedRegex("data-values=\"off\"")]
    private static partial Regex ValuesOff();

    [GeneratedRegex("setAttribute\\(\"sandbox\"")]
    private static partial Regex SandboxAttribute();

    [GeneratedRegex("sandboxedFrame\\(\"")]
    private static partial Regex SandboxedFrameCall();

    [GeneratedRegex("import\\(")]
    private static partial Regex DynamicImport();

    [GeneratedRegex("\"([a-z]+)\"")]
    private static partial Regex QuotedWord();
}
