using Froglet.ProjectSystem;
using System.Net;
using System.Text;
using System.Text.Json;
using Froglet.Packages;
using Froglet.Registry.Docs;
using Froglet.Registry.Security;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// The documentation package (docs/ in the archive): built by frog, validated at publish time with a clear refusal,
/// shown by the registry (pages, API reference, symbol links, search, examples, images), the AI mode taken from it,
/// and the same hostile-input rules as everything else a publisher sends (class A).
/// </summary>
public sealed class DocPackageTests
{
    private static string Manifest(string pages = "[{\"path\":\"index.md\",\"title\":\"Greet\"}]", string extra = "", string name = "greet",
        string version = "1.0.0") =>
        $"{{\"format\":\"frogdoc/0\",\"package\":{{\"name\":\"{name}\",\"version\":\"{version}\"}},\"pages\":{pages}{extra}}}";

    private static readonly string Api = Encoding.UTF8.GetString(FrogDocModel.FromFiles(new Dictionary<string, string>
    {
        [$"{FletProjectManifest.DefaultFileName}"] = "name greet\nversion 1.0.0\nlicense MIT\n",
        ["greet.flet"] = "/// Says hello.\nexport fun hello(who: String): String { return who; }\n/// A point.\nexport record Point { x: Int, y: Int }\n",
    }).ToJson());

    [Fact]
    public async Task TheVersionsRoutesListEveryVersionNewestFirst()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, registry.Archive("greet", "1.0.0"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, registry.Archive("greet", "1.1.0"))).StatusCode);

        string json = await registry.Http.GetStringAsync("/docs/greet/versions.json");
        Assert.Equal("{\"package\":\"greet\",\"latest\":\"1.1.0\",\"versions\":[\"1.1.0\",\"1.0.0\"]}", json);
        Assert.Equal("window.__FD_VERSIONS__=" + json + ";", await registry.Http.GetStringAsync("/docs/greet/versions.js"));
        string page = await registry.Http.GetStringAsync("/docs/greet/versions.html");
        Assert.Contains("<h1>greet: every version</h1>", page);
        Assert.Contains("href=\"/docs/greet/1.0.0/\"", page);
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/docs/nothing/versions.json")).StatusCode);
    }

    [Fact]
    public async Task FrogPublishShipsTheDocPackageAndTheRegistryShowsIt()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        byte[] archive = registry.Archive("greet", files: new Dictionary<string, string>
        {
            ["README.md"] = "# Greet\n\nUse [`greet.hello`] or [hello](sym:froglet:greet.hello). Read the [guide](docs/guide/usage.md).\n\n![logo](logo.png)",
            ["docs/guide/usage.md"] = "# Usage\n\nBack to [the start](../index.md). A [missing](sym:greet.nothing) symbol.\n\n![diagram](../img/flow.png)",
            ["docs/examples/basic.flet"] = "import greet.{hello};\nprint(hello(\"you\"));\n",
            ["greet/extra.flet"] = "/// Extra helpers.\n\n/// A point.\nexport record Point { x: Int, y: Int }\n",
        });
        // Images are binary: added to the archive as frog would pack them.
        archive = AddEntries(archive, ("docs/img/flow.png", Png), ("docs/evil.svg", "<svg onload=alert(1)>"u8.ToArray()));
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, archive)).StatusCode);
        await registry.RunJobsAsync();
        Assert.Equal("built", (await registry.Store.VersionAsync("greet", "1.0.0"))!.DocStatus);

        string index = await registry.Http.GetStringAsync("/docs/greet/1.0.0/");
        Assert.Contains(">Greet</h1>", index);
        Assert.Contains("href=\"/docs/greet/1.0.0/api/greet#sym-greet.hello\"", index);       // [`greet.hello`]
        Assert.Equal(2, CountOf(index, "/docs/greet/1.0.0/api/greet#sym-greet.hello"));        // and sym:froglet:greet.hello
        Assert.Contains("<aside><nav aria-label=\"Documentation\">", Markup.Bare(index));
        Assert.Contains("aria-current=\"page\"", index);                                     // the page read, marked
        Assert.DoesNotContain("<img", index);                                                  // logo.png is not in the package
        Assert.Contains("href=\"/docs/greet/1.0.0/guide/usage\"", index);                    // the README's docs/guide/usage.md

        string guide = await registry.Http.GetStringAsync("/docs/greet/1.0.0/guide/usage");
        Assert.Contains("href=\"/docs/greet/1.0.0/index\"", guide);                            // ../index.md, resolved
        // sym:greet.nothing: a link to nowhere, drawn apart from the others.
        System.Text.RegularExpressions.Match broken = System.Text.RegularExpressions.Regex.Match(guide, "<a class=\"([^\"]+)\" href=\"#\">missing</a>");
        System.Text.RegularExpressions.Match start = System.Text.RegularExpressions.Regex.Match(guide, "<a class=\"([^\"]+)\" href=\"/docs/greet/1.0.0/index\"[^>]*>the start</a>");
        Assert.True(broken.Success && start.Success, Markup.Around(guide, "missing"));
        Assert.NotEqual(start.Groups[1].Value, broken.Groups[1].Value);
        Assert.Contains("<img src=\"/docs/greet/1.0.0/img/flow.png\"", Markup.Bare(guide));                 // an image the package ships
        Assert.Equal("image/png", (await registry.Http.GetAsync("/docs/greet/1.0.0/img/flow.png")).Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/docs/greet/1.0.0/evil.svg")).StatusCode);

        string api = await registry.Http.GetStringAsync("/docs/greet/1.0.0/api/");
        Assert.Contains("<code>greet.extra</code>", Markup.Bare(api));
        string module = await registry.Http.GetStringAsync("/docs/greet/1.0.0/api/greet.extra");
        Assert.Contains("id=\"sym-greet.extra.Point\"", module);
        Assert.Contains("id=\"sym-greet.extra.Point.x\"", module);
        string examples = Markup.Readable(await registry.Http.GetStringAsync("/docs/greet/1.0.0/examples"));
        Assert.Contains("<span class=\"tok-kw\">import</span>", examples);                    // coloured
        Assert.Contains("<span class=\"tok-str\">\"you\"</span>", examples);

        string search = await registry.Http.GetStringAsync("/docs/greet/1.0.0/search?q=point");
        Assert.Contains("greet.extra.Point", search);
        Assert.Contains("Usage", await registry.Http.GetStringAsync("/docs/greet/1.0.0/search?q=usage"));

        // The AI mode, from the package as is.
        Assert.StartsWith("# Usage", await registry.Http.GetStringAsync("/docs/greet/1.0.0/guide/usage.md"));
        Assert.Equal("text/markdown", (await registry.Http.GetAsync("/docs/greet/1.0.0/index.md")).Content.Headers.ContentType!.MediaType);
        using (JsonDocument model = JsonDocument.Parse(await registry.Http.GetStringAsync("/docs/greet/1.0.0/api.json")))
            Assert.Equal(FrogDocModel.Schema, model.RootElement.GetProperty("$schema").GetString());
        Assert.Contains("```froglet\nfun hello(who: String): String\n```", await registry.Http.GetStringAsync("/docs/greet/1.0.0/api.md"));
        string llms = await registry.Http.GetStringAsync("/docs/greet/1.0.0/llms.txt");
        Assert.Contains("[Usage](/docs/greet/1.0.0/guide/usage.md)", llms);
        Assert.Contains("/docs/greet/1.0.0/examples/basic.flet", llms);
        Assert.Contains("/docs/greet/1.0.0/llms.txt", await registry.Http.GetStringAsync("/docs/greet/llms.txt"));
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/docs/greet/1.0.0/_search.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/docs/greet/1.0.0/_nav.html")).StatusCode);
    }

    public static TheoryData<string, string, string> Invalid => new()
    {
        { "no manifest", "", "FD001" },
        { "not json", "{", "FD002" },
        { "unknown format", Manifest().Replace("frogdoc/0", "frogdoc/9"), "FD003" },
        { "escaping page", Manifest("[{\"path\":\"../../etc/passwd.md\",\"title\":\"x\"}]"), "FD004" },
        { "absolute page", Manifest("[{\"path\":\"/etc/x.md\",\"title\":\"x\"}]"), "FD004" },
        { "backslash page", Manifest("[{\"path\":\"a\\\\b.md\",\"title\":\"x\"}]"), "FD004" },
        { "not markdown", Manifest("[{\"path\":\"page.html\",\"title\":\"x\"}]"), "FD004" },
        { "missing page", Manifest("[{\"path\":\"gone.md\",\"title\":\"x\"}]"), "FD006" },
        { "duplicate page", Manifest("[{\"path\":\"index.md\",\"title\":\"a\"},{\"path\":\"index.md\",\"title\":\"b\"}]"), "FD007" },
        { "control in title", Manifest("[{\"path\":\"index.md\",\"title\":\"a\\u0007\"}]"), "FD002" },
        { "missing api", Manifest(extra: ",\"api\":\"api.json\"").Replace("index.md", "index.md"), "FD006" },
        { "escaping api", Manifest(extra: ",\"api\":\"../api.json\""), "FD004" },
        { "escaping example", Manifest(extra: ",\"examples\":[{\"path\":\"../../x.flet\"}]"), "FD004" },
        { "wrong package", Manifest(name: "other"), "FD009" },
        { "wrong version", Manifest(version: "9.9.9"), "FD009" },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task AnInvalidDocPackageIsRefusedWithItsCode(string what, string manifest, string code)
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        Dictionary<string, string> docs = new() { ["index.md"] = "# Greet" };
        if (manifest.Length > 0)
            docs["frogdoc.json"] = manifest;
        else
            docs["guide.md"] = "no manifest at all";
        HttpResponseMessage response = await registry.PublishAsync(token, RegistryFixture.ArchiveWithDocs("greet", docs));
        string body = await response.Content.ReadAsStringAsync();
        if (code == "FD001")
        {
            // No frogdoc.json: an archive without a documentation package, documented from its sources.
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return;
        }
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{what}: {response.StatusCode} {body}");
        Assert.Contains($"documentation package is invalid ({code})", FrogJson.ReadError(Encoding.UTF8.GetBytes(body)));
        Assert.Null(await registry.Store.PackageAsync("greet"));
    }

    [Fact]
    public void ApiJsonIsCheckedAndBounded()
    {
        Dictionary<string, byte[]> files = new()
        {
            ["frogdoc.json"] = Encoding.UTF8.GetBytes(Manifest(extra: ",\"api\":\"api.json\"")),
            ["index.md"] = "# x"u8.ToArray(),
        };
        foreach ((string api, string code) in new[]
                 {
                     ("{", "FD008"),
                     ("{\"$schema\":\"other\"}", "FD008"),
                     (Api.Replace("[\n        \"froglet:greet.hello\"", "[\n        \"froglet:greet.nope\""), "FD008"), // a module lists an unknown symbol
                     (Api.Replace("\"name\": \"greet\",\n      \"language\"", "\"name\": \"other\",\n      \"language\""), "FD008"), // another package's module
                 })
        {
            files["api.json"] = Encoding.UTF8.GetBytes(api);
            Assert.Equal(code, Assert.Throws<FrogDocPackageException>(() => FrogDocPackage.Parse(files)).Code);
        }
        files["api.json"] = Encoding.UTF8.GetBytes(Api);
        FrogDocPackage package = FrogDocPackage.Parse(files);
        Assert.Equal(["greet"], package.Modules.Select(module => module.Name));
        Assert.Equal("greet", package.Symbols["froglet:greet.Point.x"].Module);

        StringBuilder many = new("{\"$schema\":\"frog-docs-model/1\",\"items\":[");
        for (int index = 0; index <= FrogDocPackage.MaxSymbols; index++)
            many.Append(index == 0 ? "" : ",").Append($"{{\"id\":\"s{index}\",\"name\":\"s\",\"kind\":\"function\"}}");
        files["api.json"] = Encoding.UTF8.GetBytes(many.Append("]}").ToString());
        Assert.Equal("FD005", Assert.Throws<FrogDocPackageException>(() => FrogDocPackage.Parse(files)).Code);
    }

    [Fact]
    public void PagesAndTheWholePackageAreBounded()
    {
        Dictionary<string, byte[]> files = new()
        {
            ["frogdoc.json"] = Encoding.UTF8.GetBytes(Manifest()),
            ["index.md"] = new byte[FrogDocPackage.MaxPageBytes + 1],
        };
        Assert.Equal("FD005", Assert.Throws<FrogDocPackageException>(() => FrogDocPackage.Parse(files)).Code);
        string pages = "[" + string.Join(",", Enumerable.Range(0, FrogDocPackage.MaxPages + 1).Select(i => $"{{\"path\":\"p{i}.md\",\"title\":\"t\"}}")) + "]";
        files = new() { ["frogdoc.json"] = Encoding.UTF8.GetBytes(Manifest(pages)) };
        Assert.Equal("FD005", Assert.Throws<FrogDocPackageException>(() => FrogDocPackage.Parse(files)).Code);
        files = new() { ["frogdoc.json"] = Encoding.UTF8.GetBytes(Manifest()), ["index.md"] = [0xff, 0xfe, 0x00] };
        Assert.Equal("FD002", Assert.Throws<FrogDocPackageException>(() => FrogDocPackage.Parse(files)).Code); // not UTF-8
    }

    [Fact]
    public async Task EverythingAPublisherWritesInTheDocPackageIsInert()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("mallory"));
        string payloads = string.Join("\n\n", WebSecurityTests.XssPayloads);
        string api = Api.Replace("Says hello.", JsonSerializer.Serialize(payloads)[1..^1])
            .Replace("\"signature\": \"fun hello(who: String): String\"", "\"signature\": \"<script>alert(1)</script>\"");
        byte[] archive = RegistryFixture.ArchiveWithDocs("greet", new Dictionary<string, string>
        {
            ["frogdoc.json"] = Manifest("[{\"path\":\"index.md\",\"title\":\"<script>alert(1)</script>\"}]",
                ",\"api\":\"api.json\",\"examples\":[{\"path\":\"examples/x.flet\",\"title\":\"<img src=x onerror=alert(1)>\"}]"),
            ["index.md"] = payloads + "\n\n[x](sym:<script>) [y](../../../etc/passwd) ![z](../../../../registry.db)",
            ["api.json"] = api,
            ["examples/x.flet"] = "</code></pre><script>alert(1)</script>",
        });
        HttpResponseMessage published = await registry.PublishAsync(token, archive);
        Assert.True(published.StatusCode == HttpStatusCode.Created, await published.Content.ReadAsStringAsync());
        await registry.RunJobsAsync();
        foreach (string path in new[] { "/docs/greet/1.0.0/", "/docs/greet/1.0.0/api/greet", "/docs/greet/1.0.0/examples",
                     "/docs/greet/1.0.0/search?q=script", "/docs/greet/1.0.0/search?q=%3Cscript%3E", "/docs/greet/1.0.0/api/" })
        {
            HttpResponseMessage response = await registry.Http.GetAsync(path);
            string html = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            WebSecurityTests.AssertPageInert(html);
            Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("etc/passwd\"", html);
            Assert.DoesNotContain("registry.db\"", html);
            WebSecurityTests.AssertStrictPolicy(response.Headers.GetValues("Content-Security-Policy").Single());
        }
    }

    [Theory]
    [InlineData("", "../x.md", null)]
    [InlineData("guide/", "../../x.md", null)]
    [InlineData("guide/", "../index.md", "index.md")]
    [InlineData("", "guide/usage.md#install", "guide/usage.md#install")]
    [InlineData("", "https://evil.example/x.md", null)]
    [InlineData("", "/etc/x.md", null)]
    [InlineData("", "a\\b.md", null)]
    [InlineData("", "javascript:alert(1)", null)]
    [InlineData("", "x.md?y", null)]
    public void RelativeLinksResolveOnlyInsideThePackage(string folder, string url, string? expected) =>
        Assert.Equal(expected, DocSite.Resolve(folder, url));

    [Fact]
    public void ImagesAreOnlyTheRegistrysOwnPaths()
    {
        MarkdownLinks links = new(null, null, url => url == "a.png" ? "/docs/p/1.0.0/a.png" : null, "/docs/p/1.0.0/");
        string shown = Markup.Markdown("![a](a.png)", links);
        Assert.Contains("<img src=\"/docs/p/1.0.0/a.png\"", shown);
        Assert.True(Markup.IsInert(shown, "/docs/p/1.0.0/"), shown);
        Assert.DoesNotContain("<img", Markup.Markdown("![a](https://tracker.example/a.png)", links));
        // The model checks the resolver's answer once more: an image outside the version's docs stays a link.
        MarkdownLinks wrong = new(null, null, _ => "https://evil.example/x.png", "/docs/p/1.0.0/");
        Assert.DoesNotContain("<img", Markup.Markdown("![a](a.png)", wrong));
        MarkdownLinks noPrefix = new(null, null, url => url == "a.png" ? "/docs/p/1.0.0/a.png" : null, null);
        Assert.DoesNotContain("<img", Markup.Markdown("![a](a.png)", noPrefix));
        // And the test's own check refuses what a defect could write.
        Assert.False(Markup.IsInert("<img src=\"https://evil.example/x.png\" alt=\"\" />", "/docs/p/1.0.0/"));
        Assert.False(Markup.IsInert("<img src=\"/docs/p/1.0.0/a.png\" onerror=\"x\" />", "/docs/p/1.0.0/"));
        Assert.False(Markup.IsInert("<img src=\"/docs/p/1.0.0/a.png\" />"));
    }

    [Fact]
    public void FrogPublishPacksTheDocPackageAndChecksIt()
    {
        string folder = Path.Combine(Path.GetTempPath(), "frogdoc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "docs"));
        try
        {
            File.WriteAllText(Path.Combine(folder, $"{FletProjectManifest.DefaultFileName}"), "name greet\nversion 1.2.0\nlicense MIT\ndescription d\nfroglet 0.1\n");
            File.WriteAllText(Path.Combine(folder, "greet.flet"), "/// Hi.\nexport fun hi(): Int { return 1; }\n");
            File.WriteAllText(Path.Combine(folder, "README.md"), "# Greet\n");
            File.WriteAllText(Path.Combine(folder, "docs", "usage.md"), "# How to use it\n");
            FrogPublisher.FrogPackPreview preview = FrogPublisher.Pack(FrogProject.Load(folder));
            Assert.Contains("docs/frogdoc.json", preview.Files);
            Assert.Contains("docs/api.json", preview.Files);
            Assert.Contains("docs/index.md", preview.Files);
            FrogDocPackage package = FrogDocPackage.FromArchive(preview.Archive)!;
            Assert.Equal(["Greet", "How to use it"], package.Pages.Select(page => page.Title));
            Assert.Equal(FrogPublisher.Pack(FrogProject.Load(folder)).Integrity, preview.Integrity); // still deterministic

            // A hand-written frogdoc.json that lies about the version is refused before anything is sent.
            File.WriteAllText(Path.Combine(folder, "docs", "frogdoc.json"), Manifest("[]", version: "0.0.1"));
            Assert.Equal("FD009", Assert.Throws<FrogDocPackageException>(() => FrogPublisher.Pack(FrogProject.Load(folder))).Code);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void DocPackageReadingOnlyEverRefusesWithACode()
    {
        const int Seed = 1203;
        Random random = new(Seed);
        string manifest = Manifest("[{\"path\":\"index.md\",\"title\":\"Greet\"},{\"path\":\"guide/a.md\",\"title\":\"A\"}]",
            ",\"api\":\"api.json\",\"examples\":[{\"path\":\"examples/e.flet\",\"title\":\"E\"}]");
        int iterations = int.TryParse(Environment.GetEnvironmentVariable("FROGPKG_FUZZ_ITERATIONS"), out int n) ? n * 3 : 900;
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            Dictionary<string, byte[]> files = new()
            {
                ["frogdoc.json"] = Mutate(manifest, random),
                ["index.md"] = "# Greet"u8.ToArray(),
                ["guide/a.md"] = "# A"u8.ToArray(),
                ["api.json"] = Mutate(Api, random),
                ["examples/e.flet"] = "print(1);"u8.ToArray(),
            };
            try
            {
                FrogDocPackage package = FrogDocPackage.Parse(files);
                // Whatever passed renders without throwing.
                DocSite site = new(package, "/docs/greet/1.0.0/");
                _ = Markup.Docs(site.ApiIndex(), site.Navigation()) + site.SearchIndex().Length + site.ApiMarkdown() + Markup.Docs(site.Examples());
                foreach (FrogDocApiModule module in package.Modules)
                    _ = Markup.Docs(site.Module(module), site.Navigation());
            }
            catch (FrogDocPackageException)
            {
                // a refusal with its code
            }
            catch (Exception exception)
            {
                Assert.Fail($"seed {Seed}, iteration {iteration}: {exception.GetType().Name}: {exception.Message}");
            }
        }
    }

    private static byte[] Mutate(string text, Random random)
    {
        string[] inserts = ["{", "}", "[", "]", ",", ":", "\"", "null", "1e999", "\"../\"", "\"/x\"", "\"a.md\"", "\"froglet:greet.hello\"",
            new string('[', 100), "\"\\u0000\"", "true", "-1"];
        for (int edit = 0; edit < 1 + random.Next(3); edit++)
        {
            int at = random.Next(text.Length + 1);
            text = random.Next(3) switch
            {
                0 => text.Insert(at, inserts[random.Next(inserts.Length)]),
                1 => at < text.Length ? text.Remove(at, Math.Min(text.Length - at, 1 + random.Next(10))) : text,
                _ => at < text.Length ? text[..at] + (char)random.Next(32, 127) + text[(at + 1)..] : text,
            };
        }
        return Encoding.UTF8.GetBytes(text);
    }

    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static int CountOf(string text, string part) => (text.Length - text.Replace(part, "", StringComparison.Ordinal).Length) / part.Length;

    private static byte[] AddEntries(byte[] archive, params (string Name, byte[] Content)[] extra)
    {
        using MemoryStream stream = new();
        stream.Write(archive);
        using (System.IO.Compression.ZipArchive zip = new(stream, System.IO.Compression.ZipArchiveMode.Update, leaveOpen: true))
        {
            foreach ((string name, byte[] content) in extra)
            {
                using Stream output = zip.CreateEntry(name).Open();
                output.Write(content);
            }
        }
        return stream.ToArray();
    }
}
