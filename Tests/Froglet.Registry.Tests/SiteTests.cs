using Froglet.ProjectSystem;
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
        Assert.Contains("party", await registry.Http.GetStringAsync("/packages/greet?tab=dependents")); // a dependent
        Assert.Contains("frog add greet", latest);

        string first = await registry.Http.GetStringAsync("/packages/greet/1.0.0");
        Assert.Contains("<strong>hello</strong>", first);             // the README, rendered
        Assert.Contains("First version", first);

        string party = await registry.Http.GetStringAsync("/packages/party?tab=dependencies");
        Assert.Contains("/packages/greet", party);
        Assert.Contains("^1.0.0", party);

        string publisher = await registry.Http.GetStringAsync("/users/alice");
        Assert.Contains("greet", publisher);
        Assert.Contains("unsigned", publisher);
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/users/nobody")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/packages/none")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/packages/greet/9.9.9")).StatusCode);
    }

    /// <summary>The Code tab: a version's files from its archive, one shown coloured, with line numbers; nothing else.</summary>
    [Fact]
    public async Task TheCodeTabShowsTheVersionsFilesFromItsArchive()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet", files: new Dictionary<string, string>
        {
            ["README.md"] = "# Greet\n\n<script>alert(1)</script>\n",
            ["greet/format.flet"] = "/// Formats.\nexport fun shout(text: String): String {\n    return text + \"!\";\n}\n",
        }));

        string code = await registry.Http.GetStringAsync("/packages/greet?tab=code");
        Assert.Contains("aria-current=\"page\">", code);
        Assert.Contains(">Code <span class=\"count\">", code);
        // Every file of the archive, the package's own module shown first, coloured by the compiler's lexer.
        foreach (string file in new[] { $"{FletProjectManifest.DefaultFileName}", "greet.flet", "README.md", "greet/format.flet" })
            Assert.Contains($"?tab=code&amp;file={Uri.EscapeDataString(file)}", code);
        Assert.Contains("<div class=\"code-head\"><span class=\"mono\">greet.flet</span>", code);
        Assert.Contains("<span class=\"tok-kw\">export</span>", code);
        Assert.Contains("<pre class=\"code-gutter\" aria-hidden=\"true\">1\n2\n3", code);

        // A file by its exact name; its text encoded, never markup.
        string readme = await registry.Http.GetStringAsync("/packages/greet/1.0.0?tab=code&file=README.md");
        Assert.Contains("<div class=\"code-head\"><span class=\"mono\">README.md</span>", readme);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", readme);
        Assert.DoesNotContain("<script>alert(1)</script>", readme);
        string nested = await registry.Http.GetStringAsync("/packages/greet?tab=code&file=greet%2Fformat.flet");
        Assert.Contains("<span class=\"tok-fn\">shout</span>", nested);

        // Anything that is not one of the archive's entries shows the default file, not something else.
        foreach (string asked in new[] { "../greet.flet", "/etc/passwd", "greet/../greet.flet", "GREET.FLET", "" })
        {
            string page = await registry.Http.GetStringAsync("/packages/greet?tab=code&file=" + Uri.EscapeDataString(asked));
            Assert.Contains("<div class=\"code-head\"><span class=\"mono\">greet.flet</span>", page);
        }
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
        // The page still offers the install command: it says what yanked means for it.
        Assert.Contains("1.0.0 is yanked: <code>frog add</code> and version ranges no longer pick it", page);
        Assert.Contains("verified publisher", await registry.Http.GetStringAsync("/users/alice"));
    }

    [Fact]
    public async Task AVersionWithoutADocPackageGetsDocsBuiltFromItsSources()
    {
        // A package from a frog that predates documentation packages: the registry builds one from its sources.
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet", docs: false,
            files: new Dictionary<string, string> { ["README.md"] = "# Greet\n\nSee [`greet.hello`]." }));
        Assert.Contains("being built", await (await registry.Http.GetAsync("/docs/greet/1.0.0/")).Content.ReadAsStringAsync());
        Assert.Equal(2, await registry.RunJobsAsync()); // docs and mirror
        string index = await registry.Http.GetStringAsync("/docs/greet/1.0.0/");
        Assert.Contains("href=\"/docs/greet/1.0.0/api/greet#sym-greet.hello\"", index);
        string module = await registry.Http.GetStringAsync("/docs/greet/1.0.0/api/greet");
        Assert.Contains("<span class=\"tok-kw\">fun</span> <span class=\"tok-fn\">hello</span>", module); // coloured by the lexer
        Assert.Contains("id=\"sym-greet.hello\"", module);
    }

    [Fact]
    public void TheDocModelFollowsFrogDocsSchemaShape()
    {
        string folder = Path.Combine(Path.GetTempPath(), "frogdoc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "lib"));
        try
        {
            File.WriteAllText(Path.Combine(folder, $"{FletProjectManifest.DefaultFileName}"), "name lib\nversion 2.0.0\nlicense MIT\ndescription Shapes\n");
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
