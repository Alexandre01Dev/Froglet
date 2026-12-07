using System.Text.RegularExpressions;
using Froglet.Registry.Security;
using Froglet.Registry.Web;
using Xunit;
using static Froglet.Registry.Web.SiteModels;

namespace Froglet.Registry.Tests;

/// <summary>
/// Frogdoc Markdown (Docs/FROGDOC-MARKDOWN.md): admonitions, tabs, badges, titled code blocks, and the images a
/// package ships, served by the registry from its archive (checked by name and by their first bytes) and never from
/// elsewhere.
/// </summary>
public sealed partial class FrogdocMarkdownTests
{
    private static readonly byte[] Png =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 1, 0, 0, 0, 1, 8, 6, 0, 0, 0,
        0x1F, 0x15, 0xC4, 0x89, 0, 0, 0, 13, 0x49, 0x44, 0x41, 0x54, 0x78, 0x9C, 0x63, 0xF8, 0xCF, 0xC0, 0xF0, 0x1F, 0, 5, 0,
        1, 0xFF, 0x89, 0x99, 0x3D, 0x1D, 0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
    ];

    private static IEnumerable<Md> All(Md? node) =>
        node is null ? [] : new[] { node }.Concat((node.Children ?? []).SelectMany(All));

    private static int CountOf(string text, string needle) => Regex.Matches(text, Regex.Escape(needle)).Count;

    [Theory]
    [InlineData("NOTE", "note", "Note")]
    [InlineData("TIP", "tip", "Tip")]
    [InlineData("IMPORTANT", "important", "Important")]
    [InlineData("WARNING", "warning", "Warning")]
    [InlineData("CAUTION", "caution", "Caution")]
    public void AnAlertIsAnAdmonitionWithItsTitle(string marker, string kind, string title)
    {
        string markdown = $"> [!{marker}]\n> Mind the **gap**.";
        Md admonition = Assert.Single(All(SafeMarkdown.Model(markdown, null)), node => node.K == "admonition");
        Assert.Equal(kind, admonition.Title);
        string html = Markup.Markdown(markdown);
        Assert.Contains($"<p>{title}</p><p>Mind the <strong>gap</strong>.</p></div>", html);
        Assert.DoesNotContain("<blockquote", html);
        Assert.True(Markup.IsInert(html), html);
    }

    [Fact]
    public void APlainQuoteStaysAQuote()
    {
        string html = Markup.Markdown("> Just a quote.");
        Assert.Contains("<blockquote><p>Just a quote.</p></blockquote>", html);
        Assert.DoesNotContain(All(SafeMarkdown.Model("> Just a quote.", null)), node => node.K == "admonition");

        // Another [!KIND] is a quote that says it.
        string other = Markup.Markdown("> [!DANGER]\n> Hot.");
        Assert.Contains("<blockquote><p>[!DANGER]</p><p>Hot.</p></blockquote>", other);
        Assert.DoesNotContain(All(SafeMarkdown.Model("> [!DANGER]\n> Hot.", null)), node => node.K == "admonition");
    }

    private const string Tabs =
        ":::: tabs\n::: tab Windows\nRun `winget install frog`.\n:::\n::: tab macOS\nRun `brew install frog`.\n:::\n::::\n";

    [Fact]
    public void TabsAreAGroupOfLabelledPanelsWithAHiddenTabList()
    {
        Md group = Assert.Single(All(SafeMarkdown.Model(Tabs, null)), node => node.K == "tabs");
        Assert.Equal(["Windows", "macOS"], group.Children!.Select(tab => tab.Title));
        Assert.All(group.Children!, tab => Assert.Equal("tab", tab.K));

        string html = Markup.Markdown(Tabs);
        Assert.Contains("data-tabs=\"\"", html);
        Assert.Contains("role=\"tablist\"", html);
        Assert.Matches("<div[^>]*role=\"tablist\"[^>]*hidden", html);
        Assert.Equal(2, CountOf(html, "role=\"tab\""));
        Assert.Equal(2, CountOf(html, "data-tab=\"\""));
        // Without script, each panel says its label and shows its content.
        Assert.Contains(">Windows</p><p>Run <code>winget install frog</code>.</p></div>", html);
        Assert.Contains(">macOS</p><p>Run <code>brew install frog</code>.</p></div>", html);
        Assert.DoesNotContain(":::", html);
        Assert.True(Markup.IsInert(html), html);
    }

    [Fact]
    public void ATabWithoutALabelIsNumberedAndALongLabelIsCut()
    {
        string markdown = ":::: tabs\n::: tab\nOne.\n:::\n::: tab " + new string('x', 80) + "\nTwo.\n:::\n::::\n";
        Md group = Assert.Single(All(SafeMarkdown.Model(markdown, null)), node => node.K == "tabs");
        Assert.Equal("Tab 1", group.Children![0].Title);
        Assert.Equal(SafeMarkdown.MaxTabLabel, group.Children[1].Title!.Length);
        Assert.EndsWith("…", group.Children[1].Title);
    }

    [Fact]
    public void AGroupThatIsNotOnlyTabsOrHasTooManyIsShownAsItsContent()
    {
        string loose = ":::: tabs\nA paragraph.\n::: tab One\nOne.\n:::\n::::\n";
        Assert.DoesNotContain(All(SafeMarkdown.Model(loose, null)), node => node.K == "tabs");
        string html = Markup.Markdown(loose);
        Assert.Contains("<p>A paragraph.</p>", html);
        Assert.Contains("<p>One.</p>", html);

        string many = ":::: tabs\n" + string.Concat(Enumerable.Range(1, SafeMarkdown.MaxTabs + 1).Select(i => $"::: tab T{i}\nBody {i}.\n:::\n")) + "::::\n";
        Assert.DoesNotContain(All(SafeMarkdown.Model(many, null)), node => node.K == "tabs");
        Assert.Contains($"<p>Body {SafeMarkdown.MaxTabs + 1}.</p>", Markup.Markdown(many));

        string exact = ":::: tabs\n" + string.Concat(Enumerable.Range(1, SafeMarkdown.MaxTabs).Select(i => $"::: tab T{i}\nBody {i}.\n:::\n")) + "::::\n";
        Assert.Equal(SafeMarkdown.MaxTabs, Assert.Single(All(SafeMarkdown.Model(exact, null)), node => node.K == "tabs").Children!.Count);
    }

    [Fact]
    public void ABadgeIsDrawnFromItsTextAndFetchesNothing()
    {
        string html = Markup.Markdown("![build: passing](badge:ok) ![experimental](badge:warn) ![odd: tone](badge:purple)");
        Assert.Contains("<span><span>build</span><span>passing</span></span>", html);
        Assert.Contains("<span><span>experimental</span></span>", html);
        Assert.Contains("<span><span>odd</span><span>tone</span></span>", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("badge:", html);
        Md[] badges = All(SafeMarkdown.Model("![build: passing](badge:ok) ![odd: tone](badge:purple)", null)).Where(node => node.K == "badge").ToArray();
        Assert.Equal(["ok", "plain"], badges.Select(badge => badge.Lang));

        string hostile = Markup.Markdown("![<script>alert(1)</script>: <b>x</b>](badge:ok)");
        Assert.DoesNotContain("<script", hostile);
        Assert.DoesNotContain("<b>", hostile);
        Assert.True(Markup.IsInert(hostile), hostile);

        string longText = Markup.Markdown($"![{new string('y', 200)}](badge:info)");
        Assert.Contains(new string('y', SafeMarkdown.MaxBadgeText - 1) + "…", longText);
        Assert.DoesNotContain(new string('y', SafeMarkdown.MaxBadgeText + 1), longText);
    }

    [Fact]
    public void ABadgeWithoutTextShowsAFactThePageKnowsOrNothing()
    {
        MarkdownLinks links = new(null, null, null, null)
        {
            Facts = new Dictionary<string, string> { ["version"] = "2.1.0", ["license"] = "MIT", ["downloads"] = "1,234" },
        };
        string html = Markup.Markdown("![](badge:version) ![](badge:license) ![](badge:downloads) ![](badge:secret)", links);
        Assert.Contains("<span><span>version</span><span>2.1.0</span></span>", html);
        Assert.Contains("<span><span>licence</span><span>MIT</span></span>", html);
        Assert.Contains("<span><span>downloads</span><span>1,234</span></span>", html);
        Assert.DoesNotContain("secret", html);
        // Without facts (a docs page), nothing.
        Assert.DoesNotContain("2.1.0", Markup.Markdown("![](badge:version)"));
        Assert.DoesNotContain(All(SafeMarkdown.Model("![](badge:version)", null)), node => node.K == "badge");
    }

    [Fact]
    public void ACodeBlockWithATitleShowsItAbove()
    {
        string markdown = "```json title=\"frog.json\"\n{ \"a\": 1 }\n```\n\n```toml title=Cargo.toml\nx = 1\n```\n\n```json\n{}\n```";
        Md[] codes = All(SafeMarkdown.Model(markdown, null)).Where(node => node.K == "code").ToArray();
        Assert.Equal(["frog.json", "Cargo.toml", null], codes.Select(code => code.Title));
        string html = Markup.Markdown(markdown);
        Assert.Contains("<div><div>frog.json</div><pre>", html);
        Assert.Contains("<div><div>Cargo.toml</div><pre>", html);
        Assert.Equal(2, CountOf(html, "<div><div>"));
        Assert.Equal("a b", SafeMarkdown.CodeTitle("title=\"a\tb\""));
        Assert.Null(SafeMarkdown.CodeTitle("subtitle=x"));
        Assert.Equal(SafeMarkdown.MaxCodeTitle, SafeMarkdown.CodeTitle("title=" + new string('z', 500))!.Length);
    }

    [Fact]
    public void ADocumentShowsAtMostItsShareOfImagesAndLinksTheRest()
    {
        MarkdownLinks links = new(null, null, url => "/assets/" + url, "/assets/");
        string markdown = string.Join("\n\n", Enumerable.Range(0, SafeMarkdown.MaxImages + 3).Select(i => $"![pic {i}](p{i}.png)"));
        string html = Markup.Markdown(markdown, links);
        Assert.Equal(SafeMarkdown.MaxImages, CountOf(html, "<img"));
        Assert.Matches($"<a href=\"p{SafeMarkdown.MaxImages}.png\"[^>]*>pic {SafeMarkdown.MaxImages}</a>", html);
        Assert.True(Markup.IsInert(html, "/assets/"), html);
    }

    [Theory]
    [InlineData("logo.png", "logo.png")]
    [InlineData("./docs/images/logo.webp", "docs/images/logo.webp")]
    [InlineData("a b.jpg", "a b.jpg")]
    [InlineData("../logo.png", null)]
    [InlineData("docs/../logo.png", null)]
    [InlineData("docs/./logo.png", null)]
    [InlineData("docs//logo.png", null)]
    [InlineData("/logo.png", null)]
    [InlineData("docs\\logo.png", null)]
    [InlineData("https://tracker.example/p.png", null)]
    [InlineData("logo.png?x=1", null)]
    [InlineData("logo.png#top", null)]
    [InlineData("logo%2e.png", null)]
    [InlineData("logo.svg", null)]
    [InlineData("logo.PNG", null)]
    [InlineData("logo", null)]
    [InlineData("", null)]
    public void AnAssetPathIsARelativeImageOfTheArchive(string url, string? path) => Assert.Equal(path, Pages.AssetPath(url));

    [Fact]
    public void AnImageIsKnownByItsFirstBytes()
    {
        Assert.Equal("image/png", Pages.SniffImage(Png));
        Assert.Equal("image/jpeg", Pages.SniffImage([0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10]));
        Assert.Equal("image/gif", Pages.SniffImage("GIF89a\x01\x00"u8));
        Assert.Equal("image/gif", Pages.SniffImage("GIF87a\x01\x00"u8));
        Assert.Equal("image/webp", Pages.SniffImage("RIFF\x10\x00\x00\x00WEBPVP8 "u8));
        Assert.Null(Pages.SniffImage("RIFF\x10\x00\x00\x00WAVEfmt "u8));
        Assert.Null(Pages.SniffImage("RIFF"u8));
        Assert.Null(Pages.SniffImage("<svg onload=alert(1)>"u8));
        Assert.Null(Pages.SniffImage("<html><script>"u8));
        Assert.Null(Pages.SniffImage(Png.AsSpan(1)));
        Assert.Null(Pages.SniffImage([]));
    }

    private static async Task<RegistryFixture> WithPicturesAsync()
    {
        RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        string readme = "# Pictures\n\n![the logo](docs/logo.png)\n\n![tracked](https://tracker.example/pixel.png)\n\n" +
                        "![fake](fake.png)\n\n![vector](logo.svg)\n\n![big](big.png)\n\n![missing](nope.png)\n\n![](badge:version)\n";
        byte[] archive = registry.Archive("alice.pics",
            files: new Dictionary<string, string> { ["README.md"] = readme, ["logo.svg"] = "<svg onload=\"alert(1)\"/>" },
            binaries: new Dictionary<string, byte[]>
            {
                ["docs/logo.png"] = Png,
                ["fake.png"] = "<html><script>alert(1)</script>"u8.ToArray(),
                ["big.png"] = [.. Png, .. new byte[Pages.MaxReadmeImageBytes]],
            });
        HttpResponseMessage response = await registry.PublishAsync(token, archive);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return registry;
    }

    [Fact]
    public async Task TheReadmeShowsThePackagesOwnImagesAndLinksEveryOther()
    {
        await using RegistryFixture registry = await WithPicturesAsync();
        string page = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.pics"));
        Assert.Matches("<img[^>]*src=\"/packages/alice.pics/1.0.0/assets/docs/logo.png\"", page);
        Assert.Matches("<img[^>]*alt=\"the logo\"", page);
        // fake.png is an image by its name: shown, and refused by the asset route below (its bytes are not one).
        Assert.Matches("<img[^>]*src=\"/packages/alice.pics/1.0.0/assets/fake.png\"", page);
        Assert.Equal(2, CountOf(page, "<img"));
        Assert.DoesNotContain("src=\"https://", page);
        Assert.Matches("<a href=\"https://tracker.example/pixel.png\" rel=\"nofollow noopener noreferrer ugc\">tracked</a>", page);
        Assert.Contains(">vector</a>", page);
        Assert.Contains(">big</a>", page);
        Assert.Contains(">missing</a>", page);
        Assert.Contains("<span><span>version</span><span>1.0.0</span></span>", page);
    }

    [Fact]
    public async Task AnAssetIsServedInertAndForGoodOnlyWhenItsBytesAreAnImage()
    {
        await using RegistryFixture registry = await WithPicturesAsync();
        HttpResponseMessage logo = await registry.Http.GetAsync("/packages/alice.pics/1.0.0/assets/docs/logo.png");
        Assert.Equal(System.Net.HttpStatusCode.OK, logo.StatusCode);
        Assert.Equal("image/png", logo.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await logo.Content.ReadAsByteArrayAsync());
        Assert.Equal("nosniff", string.Join(",", logo.Headers.GetValues("X-Content-Type-Options")));
        string policy = string.Join(",", logo.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("default-src 'none'", policy);
        Assert.Contains("sandbox", policy);
        Assert.Contains("immutable", logo.Headers.CacheControl?.ToString() ?? "");

        foreach (string refused in new[]
                 {
                     "/packages/alice.pics/1.0.0/assets/fake.png",      // an image by name, HTML by its bytes
                     "/packages/alice.pics/1.0.0/assets/logo.svg",      // never SVG
                     "/packages/alice.pics/1.0.0/assets/big.png",       // over the limit
                     "/packages/alice.pics/1.0.0/assets/nope.png",      // not in the archive
                     "/packages/alice.pics/1.0.0/assets/README.md",     // not an image
                     "/packages/alice.pics/1.0.0/assets/pics.flet",
                     "/packages/alice.pics/1.0.0/assets/docs/..%2Fdocs/logo.png",
                     "/packages/alice.pics/1.0.0/assets/.%2Fdocs/logo.png",
                     "/packages/alice.pics/9.9.9/assets/docs/logo.png", // no such version
                     "/packages/alice.pics/latest/assets/docs/logo.png",
                     "/packages/alice.nobody/1.0.0/assets/docs/logo.png",
                 })
        {
            HttpResponseMessage response = await registry.Http.GetAsync(refused);
            Assert.True(response.StatusCode == System.Net.HttpStatusCode.NotFound, $"{refused}: {response.StatusCode}");
        }
    }
}
