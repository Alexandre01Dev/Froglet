using System.Net;
using System.Text.Json;
using Froglet.Packages;
using Froglet.Registry.Docs;
using Froglet.Registry.Security;
using Froglet.Registry.Store;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>The pages, the docs of each version and the AI mode.</summary>
public sealed class SiteTests
{
    [Fact]
    public async Task HomeSearchPackageAndPublisherPagesShowWhatWasPublished()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet", "1.0.0", files: new Dictionary<string, string> { ["README.md"] = "# Greet\n\nSays **hello**." }));
        await registry.PublishAsync(token, registry.Archive("greet", "1.1.0", manifestExtra: "capabilities net\ninclude http",
            source: "include http;\nexport fun hello(): String { return \"hi\"; }\n"));
        await registry.PublishAsync(token, registry.Archive("party", manifestExtra: "dependency greet ^1.0.0",
            source: "import greet.{hello};\nexport fun all(): String { return hello(); }\n"));

        string home = await registry.Http.GetStringAsync("/");
        Assert.Contains("greet", home);
        Assert.Contains("party", home);
        Assert.Contains("greet", await registry.Http.GetStringAsync("/search?q=gre"));

        string latest = await registry.Http.GetStringAsync("/packages/greet");
        Assert.Contains("1.1.0", latest);
        Assert.Contains("asks for <code>net</code>", latest);          // the capability gained since 1.0.0
        Assert.Contains("new: 24 h cooldown", latest);                 // just published
        Assert.Contains("unsigned", latest);
        Assert.Contains("sha256:", latest);
        Assert.Contains("party", latest);                              // a dependent
        Assert.Contains("frog add greet", latest);

        string first = await registry.Http.GetStringAsync("/packages/greet/1.0.0");
        Assert.Contains("<strong>hello</strong>", first);             // the README, rendered
        Assert.Contains("First version", first);

        string party = await registry.Http.GetStringAsync("/packages/party");
        Assert.Contains("/packages/greet", party);
        Assert.Contains("^1.0.0", party);

        string publisher = await registry.Http.GetStringAsync("/users/alice");
        Assert.Contains("greet", publisher);
        Assert.Contains("unsigned", publisher);
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/users/nobody")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/packages/none")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/packages/greet/9.9.9")).StatusCode);
    }

    [Fact]
    public async Task VerifiedPublishersAndYankedVersionsAreShown()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        User alice = await registry.UserAsync("alice");
        string token = await registry.TokenAsync(alice);
        await registry.PublishAsync(token, registry.Archive("greet"));
        await registry.Store.SetVerifiedAsync("alice", "admin");
        await registry.Registry.YankAsync(new Caller(alice, null), "greet", "1.0.0", true, null);
        string page = await registry.Http.GetStringAsync("/packages/greet/1.0.0");
        Assert.Contains(">yanked<", page);
        Assert.Contains(">verified<", page);
        Assert.Contains("verified publisher", await registry.Http.GetStringAsync("/users/alice"));
    }

    [Fact]
    public async Task EachVersionGetsItsDocsWithMarkdownJsonAndLlmsTxt()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublicUrl = new Uri("https://frogpkg.example/"));
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet", files: new Dictionary<string, string>
        {
            ["greet/extra.flet"] = "/// Extra helpers.\n\n/// A point.\nexport record Point { x: Int, y: Int }\n",
        }));
        Assert.Contains("being built", await (await registry.Http.GetAsync("/docs/greet/1.0.0/")).Content.ReadAsStringAsync());
        Assert.Equal(2, await registry.RunJobsAsync()); // docs and mirror

        string page = await registry.Http.GetStringAsync("/docs/greet/1.0.0/");
        Assert.Contains("Module <code>greet</code>", page);
        Assert.Contains("fun hello(who: String): String", page);
        Assert.Contains("Says hello.", page);
        Assert.Contains("Module <code>greet.extra</code>", page);

        string markdown = await registry.Http.GetStringAsync("/docs/greet/1.0.0/index.md");
        Assert.StartsWith("# greet 1.0.0", markdown);
        Assert.Contains("```froglet\nfun hello(who: String): String\n```", markdown);

        using JsonDocument model = JsonDocument.Parse(await registry.Http.GetStringAsync("/docs/greet/1.0.0/api.json"));
        Assert.Equal("frog-docs-model/1", model.RootElement.GetProperty("$schema").GetString());

        string llms = await registry.Http.GetStringAsync("/docs/greet/1.0.0/llms.txt");
        Assert.Contains("https://frogpkg.example/docs/greet/1.0.0/index.md", llms);
        Assert.Contains("# greet", await registry.Http.GetStringAsync("/docs/greet/llms.txt"));
        string all = await registry.Http.GetStringAsync("/llms.txt");
        Assert.Contains("# frogpkg", all);
        Assert.Contains("[greet](https://frogpkg.example/docs/greet/llms.txt)", all);

        Assert.Equal("{\"package\":\"greet\",\"latest\":\"1.0.0\",\"versions\":[\"1.0.0\"]}", await registry.Http.GetStringAsync("/docs/greet/versions.json"));
        Assert.StartsWith("window.__FD_VERSIONS__={", await registry.Http.GetStringAsync("/docs/greet/versions.js"));
        Assert.Contains("/docs/greet/1.0.0/", await registry.Http.GetStringAsync("/docs/greet/versions.html"));
        HttpResponseMessage latest = await registry.Http.GetAsync("/docs/greet/latest/");
        Assert.Equal(HttpStatusCode.Redirect, latest.StatusCode);
        Assert.Equal("/docs/greet/1.0.0/", latest.Headers.Location!.OriginalString);
        Assert.Contains("read</a>", await registry.Http.GetStringAsync("/packages/greet"));
    }

    [Fact]
    public async Task FrogDocsIsRunWithoutAShellOnTheModelAndItsOutputIsServed()
    {
        if (OperatingSystem.IsWindows())
            return; // the stand-in for frog-docs is a shell script
        string script = Path.Combine(Path.GetTempPath(), "fake-frog-docs-" + Guid.NewGuid().ToString("N") + ".sh");
        // Stands for `frog-docs build --untrusted --root {root} --model {model} --out {out} --version-name {version}`.
        await File.WriteAllTextAsync(script, """
            #!/bin/sh
            out="$4/$6"; mkdir -p "$out/sub"
            grep -q '"frog-docs-model/1"' "$2" || exit 3
            test -f "$8/froglet.fletproj" || exit 4
            printf '<!doctype html><title>frog-docs</title><p>rendered %s</p>' "$6" > "$out/index.html"
            printf 'body{}' > "$out/sub/theme.css"
            printf 'x' > "$out/evil.svg"
            ln -s /etc/passwd "$out/leak.txt"
            env > "$out/env.txt"
            """);
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Environment.SetEnvironmentVariable("FROGPKG_TEST_SECRET", "must-not-leak");
        try
        {
            await using RegistryFixture registry = await RegistryFixture.StartAsync(options =>
                options.DocsCommand = $"{script} --model {{model}} --out {{out}} --version-name {{version}} --root {{root}}");
            string token = await registry.TokenAsync(await registry.UserAsync("alice"));
            await registry.PublishAsync(token, registry.Archive("greet"));
            await registry.RunJobsAsync();
            Assert.Equal("frog-docs", (await registry.Store.VersionAsync("greet", "1.0.0"))!.DocStatus);

            HttpResponseMessage index = await registry.Http.GetAsync("/docs/greet/1.0.0/");
            Assert.Contains("rendered 1.0.0", await index.Content.ReadAsStringAsync());
            Assert.Contains("script-src 'self'", index.Headers.GetValues("Content-Security-Policy").Single());
            Assert.Equal("text/css", (await registry.Http.GetAsync("/docs/greet/1.0.0/sub/theme.css")).Content.Headers.ContentType!.MediaType);
            Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/docs/greet/1.0.0/evil.svg")).StatusCode); // not a served type
            Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/docs/greet/1.0.0/leak.txt")).StatusCode); // link not followed
            string environment = await registry.Http.GetStringAsync("/docs/greet/1.0.0/env.txt");
            Assert.DoesNotContain("must-not-leak", environment); // frog-docs gets PATH and HOME only
            Assert.Contains("PATH=", environment);
            Assert.Contains("rendered", await registry.Http.GetStringAsync("/docs/greet/1.0.0/index.html"));
            Assert.Contains("# greet 1.0.0", await registry.Http.GetStringAsync("/docs/greet/1.0.0/index.md")); // the AI mode stays
        }
        finally
        {
            Environment.SetEnvironmentVariable("FROGPKG_TEST_SECRET", null);
            File.Delete(script);
        }
    }

    [Fact]
    public async Task TheRealFrogDocsRendersAPublishedVersionWhenItIsInstalled()
    {
        // FROG_DOCS_BIN=…/frog-docs (cargo build --release in ~/src/frog-docs); skipped without it.
        if (Environment.GetEnvironmentVariable("FROG_DOCS_BIN") is not { Length: > 0 } binary || !File.Exists(binary))
            return;
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.DocsCommand =
            $"{binary} build --untrusted --root {{root}} --model {{model}} --out {{out}} --version-name {{version}}");
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet", files: new Dictionary<string, string>
        {
            ["README.md"] = "# Greet\n\n<script>alert(1)</script> [x](javascript:alert(1))",
            ["greet/extra.flet"] = "/// A point.\nexport record Point { x: Int, y: Int }\n",
        }));
        await registry.RunJobsAsync();
        Assert.Equal("frog-docs", (await registry.Store.VersionAsync("greet", "1.0.0"))!.DocStatus);
        string index = await registry.Http.GetStringAsync("/docs/greet/1.0.0/");
        Assert.Contains("_static/", index);
        Assert.DoesNotContain("<script>alert(1)</script>", index);
        Assert.Equal(HttpStatusCode.OK, (await registry.Http.GetAsync("/docs/greet/1.0.0/_static/app.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await registry.Http.GetAsync("/docs/greet/1.0.0/llms-full.txt")).StatusCode);
        // The text may stay (as text); what must not exist is a link or a script made of it.
        string html = await registry.Http.GetStringAsync("/docs/greet/1.0.0/");
        Assert.DoesNotMatch("(href|src)\\s*=\\s*[\"']?\\s*javascript:", html);
        Assert.DoesNotContain("<script>alert", html);
    }

    [Fact]
    public async Task AFailingFrogDocsIsRetriedThenMarkedFailed()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.DocsCommand = "/nonexistent/frog-docs {model}");
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet"));
        await registry.RunJobsAsync();
        Job? retry = await registry.Store.ClaimJobAsync("test", TimeSpan.FromMinutes(5));
        Assert.Null(retry); // the failed job waits before its next attempt
        Assert.Equal("pending", (await registry.Store.VersionAsync("greet", "1.0.0"))!.DocStatus);
    }

    [Fact]
    public void TheDocModelFollowsFrogDocsSchemaShape()
    {
        string folder = Path.Combine(Path.GetTempPath(), "frogdoc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "lib"));
        try
        {
            File.WriteAllText(Path.Combine(folder, "froglet.fletproj"), "name lib\nversion 2.0.0\nlicense MIT\ndescription Shapes\n");
            File.WriteAllText(Path.Combine(folder, "README.md"), "# Lib");
            File.WriteAllText(Path.Combine(folder, "lib.flet"), """
                /// The lib module.

                /// Area of a square.
                ///
                /// Negative sides are refused.
                export fun area(side: Float): Float { return side * side; }
                export fun area(width: Float, height: Float): Float { return width * height; }
                fun hidden(): Int { return 1; }
                /// A shape.
                export class Shape {
                    /// Its name.
                    var name: String = "";
                    /// Scales it.
                    fun scale(by: Float): Shape { return this; }
                }
                export enum Color { Red, Green }
                """);
            File.WriteAllText(Path.Combine(folder, "lib", "more.flet"), "export record Pair { a: Int, b: Int }\n");
            File.WriteAllText(Path.Combine(folder, "lib_test.flet"), "fun testNothing() {}\n");
            FrogDocModel model = FrogDocModel.FromDirectory(folder);
            using JsonDocument json = JsonDocument.Parse(model.ToJson());
            JsonElement root = json.RootElement;
            Assert.Equal(1, root.GetProperty("format_version").GetInt32());
            Assert.Equal(["$schema", "format_version", "package", "modules", "items"], root.EnumerateObject().Select(p => p.Name));
            Assert.Equal(["lib", "lib.more"], root.GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("name").GetString()));
            Assert.Equal("The lib module.", root.GetProperty("modules")[0].GetProperty("doc").GetString());
            JsonElement[] items = root.GetProperty("items").EnumerateArray().ToArray();
            string[] ids = items.Select(item => item.GetProperty("id").GetString()!).ToArray();
            Assert.Equal(ids.Length, ids.Distinct().Count());
            Assert.Contains("froglet:lib.area", ids);
            Assert.Contains("froglet:lib.area~2", ids);
            Assert.DoesNotContain("froglet:lib.hidden", ids);
            JsonElement area = items.First(item => item.GetProperty("id").GetString() == "froglet:lib.area");
            Assert.Equal("Area of a square.", area.GetProperty("summary").GetString());
            Assert.Equal("Negative sides are refused.", area.GetProperty("doc").GetString());
            Assert.Equal("Float", area.GetProperty("returns").GetProperty("type").GetString());
            Assert.Equal("side", area.GetProperty("params")[0].GetProperty("name").GetString());
            JsonElement shape = items.First(item => item.GetProperty("id").GetString() == "froglet:lib.Shape");
            Assert.Equal(["froglet:lib.Shape.name", "froglet:lib.Shape.scale"], shape.GetProperty("children").EnumerateArray().Select(c => c.GetString()));
            Assert.Equal("struct", items.First(item => item.GetProperty("name").GetString() == "Pair").GetProperty("kind").GetString());
            Assert.Equal("variant", items.First(item => item.GetProperty("name").GetString() == "Red").GetProperty("kind").GetString());
            HashSet<string> kinds = ["function", "method", "constructor", "macro", "struct", "union", "enum", "variant", "field", "typedef",
                "constant", "static", "trait", "impl", "class", "interface", "property", "event", "delegate", "module"];
            Assert.All(items, item => Assert.Contains(item.GetProperty("kind").GetString()!, kinds));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void LlmsTxtForTheRegistryStaysBoundedAtAnyScale()
    {
        List<PackageSummary> many = Enumerable.Range(0, 5000)
            .Select(index => new PackageSummary($"p{index}", "froglet-library", "1.0.0", "d", null, 5000 - index, 0, 0)).ToList();
        string text = LlmsTxt.ForRegistry(many, 2_000_000, null);
        Assert.Equal(LlmsTxt.MaxPackagesListed, text.Split('\n').Count(line => line.StartsWith("- [p", StringComparison.Ordinal)));
        Assert.Contains("of 2000000", text);
    }
}
