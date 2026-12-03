using System.Net;
using System.Text;
using System.Text.Json;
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
public sealed class RunnableTests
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
        Assert.Contains("include std", File.ReadAllText(Path.Combine(root, "froglet.fletproj")));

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
                                  "```froglet run surface=preview\nprint(2);\n```\n";
            await registry.PublishAsync(token, registry.Archive("greet", files: new Dictionary<string, string> { ["README.md"] = Readme }));
            await registry.PublishAsync(token, registry.Archive("netty", source: "include http;\nexport fun f(): Int { return 1; }\n",
                manifestExtra: "capabilities net\ninclude http", files: new Dictionary<string, string> { ["README.md"] = Readme }));

            string page = await registry.Http.GetStringAsync("/packages/greet");
            Assert.Contains("data-froglet-run data-package=\"greet\" data-version=\"1.0.0\" data-surface=\"console\"", page);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(page, "data-froglet-run "));
            Assert.Contains("<div class=\"run-bar\" hidden>", page);                 // revealed by the script only
            Assert.Contains("data-run>Run</button>", page);
            Assert.Contains("data-edit>Edit</button>", page);
            Assert.Contains("<span class=\"tok-kw\">import</span>", page);            // still coloured
            Assert.Contains("<div class=\"label\">Expected output</div>", page);
            Assert.Contains("This example needs an output this site cannot show yet.", page);   // surface=preview
            // A page view costs no request more: the playground is named in a meta tag, nothing from /run/ is loaded.
            RunHost run = RunHost.Of(playground, null)!;
            Assert.Contains($"<meta name=\"froglet-run\" content=\"/run/b/{run.Build}/\" data-size=\"{run.Size}\">", page);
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
            Assert.Contains("frame-src 'self'", csp);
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
        string monaco = Path.Combine(Path.GetTempPath(), "monaco-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(playground, "_framework"));
        Directory.CreateDirectory(Path.Combine(monaco, "vs"));
        File.WriteAllText(Path.Combine(playground, "runtime.html"), "<!doctype html><title>frame</title>");
        File.WriteAllText(Path.Combine(playground, "_framework", "dotnet.js"), "export const dotnet = {};");
        File.WriteAllBytes(Path.Combine(playground, "_framework", "dotnet.js.br"), [1, 2, 3]);
        File.WriteAllText(Path.Combine(playground, "secret.txt"), "not served");
        File.WriteAllText(Path.Combine(monaco, "vs", "loader.js"), "/* monaco */");
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "outside.js"), "outside");
        try
        {
            await using RegistryFixture registry = await RegistryFixture.StartAsync(options =>
            {
                options.PlaygroundDirectory = playground;
                options.MonacoDirectory = monaco;
            });
            RunHost run = RunHost.Of(playground, monaco)!;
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
            Assert.Equal("/* monaco */", await registry.Http.GetStringAsync($"/run/b/{run.Build}/monaco/vs/loader.js"));

            using HttpRequestMessage brotli = new(HttpMethod.Get, "/run/_framework/dotnet.js");
            brotli.Headers.TryAddWithoutValidation("Accept-Encoding", "br");
            HttpResponseMessage compressed = await registry.Http.SendAsync(brotli);
            Assert.Equal("br", compressed.Content.Headers.ContentEncoding.Single());
            Assert.Equal("text/javascript", compressed.Content.Headers.ContentType!.MediaType);
            Assert.Equal("/* monaco */", await registry.Http.GetStringAsync("/run/monaco/vs/loader.js"));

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
            Directory.Delete(monaco, recursive: true);
            File.Delete(Path.Combine(Path.GetTempPath(), "outside.js"));
        }
    }

    /// <summary>The scripts of the component, read as text: what they may and may not do.</summary>
    [Fact]
    public void TheComponentsScriptsKeepTheFramesIsolated()
    {
        string wwwroot = Path.Combine(RepositoryRoot(), "Web", "Froglet.Playground.Wasm", "wwwroot");
        string Read(string name) => File.ReadAllText(Path.Combine(wwwroot, name));
        string host = Read("froglet-runnable.js");
        // Two frames (the runtime, the editor), both sandboxed without allow-same-origin.
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(host, "setAttribute\\(\"sandbox\", \"allow-scripts\"\\)").Count);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(host, "setAttribute\\(\"sandbox\"").Count);
        Assert.DoesNotContain("\"allow-scripts allow-same-origin", host);
        Assert.Contains("if (event.source !== this.frame.contentWindow) return;", host);   // only its own frames are listened to
        Assert.Contains("if (event.source !== frame.contentWindow) return;", host);
        Assert.Contains("parseRuntimeToHost(event.data)", host);                          // and only what parses
        Assert.Contains("parseEditorToHost(event.data)", host);
        Assert.Contains("Math.min(MAX_EDITOR_HEIGHT", host);                               // a clamped height
        Assert.Contains("span.textContent = text;", host);                                 // output is text

        string runtime = Read("runtime-frame.js");
        Assert.Contains("if (event.source !== window.parent) return;", runtime);
        Assert.Contains("parseHostToRuntime(event.data)", runtime);
        Assert.Contains("credentials: \"omit\"", runtime);
        Assert.Contains("/^\\/v1\\/packages\\/", runtime);                          // archives from the registry's v1 only
        Assert.Contains("timeoutMs: TIMEOUT_MS, maxOutputChars: MAX_OUTPUT_CHARS", runtime);
        string editor = Read("editor-frame.js");
        Assert.Contains("if (event.source !== window.parent) return;", editor);
        Assert.Contains("parseHostToEditor(event.data)", editor);

        // The page's own script imports the component on a click, and from the build's folder only.
        string app = File.ReadAllText(Path.Combine(RepositoryRoot(), "Froglet.Registry", "Web", "Assets", "app.js"));
        Assert.Contains("/^\\/run\\/b\\/[0-9a-f]{16}\\/$/.test(runBase)", app);
        int click = app.IndexOf("document.addEventListener(\"click\", function (event) {\n      var target = event.target instanceof Element ? event.target : null;\n      var block", StringComparison.Ordinal);
        Assert.True(click > 0 && app.IndexOf("import(runBase", StringComparison.Ordinal) > click, "the component is imported only in the click handler");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(app, "import\\("));

        foreach (string name in new[] { "froglet-runnable.js", "runtime-frame.js", "editor-frame.js", "froglet-embed.js", "runtime.html", "editor.html" })
        {
            string script = Read(name);
            Assert.DoesNotContain("innerHTML", script);
            Assert.DoesNotContain("insertAdjacentHTML", script);
            Assert.DoesNotContain("document.cookie", script);
            Assert.DoesNotContain("localStorage", script);
            Assert.DoesNotContain("eval(", script);
            Assert.DoesNotContain("http://", script);
            Assert.DoesNotContain("https://", script);                          // no CDN
        }
        Assert.DoesNotContain("<script>", Read("runtime.html"));
        Assert.DoesNotContain("<script>", Read("editor.html"));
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
            File.WriteAllBytes(Path.Combine(playground, "editor.css"), new byte[9 * 1024 * 1024]);    // only on Edit
            RunHost first = RunHost.Of(playground, null)!;
            Assert.Equal(1000 + 1024 * 1024, first.Bytes);                    // the Brotli copy, no source map, no editor
            Assert.Equal("1.0 MB", first.Size);
            Assert.Matches("^[0-9a-f]{16}$", first.Build);
            Assert.Equal(first, RunHost.Of(playground, null));
            File.WriteAllText(Path.Combine(playground, "runtime-frame.js"), "changed");
            Assert.NotEqual(first.Build, RunHost.Of(playground, null)!.Build);
            Assert.Null(RunHost.Of(null, null));
            Assert.Null(RunHost.Of(Path.Combine(playground, "missing"), null));
        }
        finally
        {
            Directory.Delete(playground, recursive: true);
        }
    }

    internal static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FrogEngine.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
