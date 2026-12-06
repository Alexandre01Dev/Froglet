using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Registry.Security;
using Froglet.Registry.Web;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>The pieces of the redesign: the Froglet highlighter, short hashes, "On this page", the theme and scripts.</summary>
public sealed partial class UiTests
{
    [Fact]
    public void TheHighlighterColoursWithTheCompilersLexer()
    {
        string html = FrogletHighlighter.Highlight("export fun area(side: Float): Float { return side * 2.5; } // area\nvar s = \"hi\"; /* note */").ToString();
        Assert.Contains("<span class=\"tok-kw\">export</span> <span class=\"tok-kw\">fun</span> <span class=\"tok-fn\">area</span>", html);
        Assert.Contains("<span class=\"tok-type\">Float</span>", html);
        Assert.Contains("<span class=\"tok-num\">2.5</span>", html);
        // Regression: a number with a unit (a UnitNumberToken) was coloured as punctuation; found by
        // RunnableTests.TheEditorColoursCodeAsTheServerDoes.
        Assert.Contains("<span class=\"tok-num\">1s</span>", FrogletHighlighter.Highlight("wait(1s, 12px)").ToString());
        Assert.Contains("<span class=\"tok-num\">12px</span>", FrogletHighlighter.Highlight("wait(1s, 12px)").ToString());
        Assert.Contains("<span class=\"tok-com\">// area</span>", html);
        Assert.Contains("<span class=\"tok-com\">/* note */</span>", html);
        Assert.Contains("<span class=\"tok-str\">&quot;hi&quot;</span>", html);
        Assert.Contains("<span class=\"tok-punct\">(</span>", html);
        // Nothing but whitespace is lost or added: the text of the output is the input.
        Assert.Equal("export fun area(side: Float): Float { return side * 2.5; } // area\nvar s = \"hi\"; /* note */",
            WebUtility.HtmlDecode(AnyTag().Replace(html, "")));
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("\"; </span><img src=x onerror=alert(1)>")]
    [InlineData("// </span><script>")]
    [InlineData("/* unterminated <b>")]
    [InlineData("\"unterminated <i>")]
    [InlineData("`template ${<x>}`")]
    [InlineData("\u0000\u0001 fun")]
    public void TheHighlighterNeverLetsMarkupThrough(string code)
    {
        string html = FrogletHighlighter.Highlight(code).ToString();
        string withoutSpans = HighlightSpan().Replace(html, "");
        Assert.DoesNotContain("<", withoutSpans);
        Assert.Equal(code, WebUtility.HtmlDecode(AnyTag().Replace(html, "")));
    }

    [Fact]
    public void TheHighlighterSurvivesRandomInput()
    {
        const int Seed = 404;
        Random random = new(Seed);
        const string Alphabet = "fun var if \"'`${}()[]<>&;:,.0123456789abcXYZ/*\n\t\\#@!~^%";
        for (int iteration = 0; iteration < 2000; iteration++)
        {
            string code = new(Enumerable.Range(0, random.Next(120)).Select(_ => Alphabet[random.Next(Alphabet.Length)]).ToArray());
            string html = FrogletHighlighter.Highlight(code).ToString();
            Assert.True(code == WebUtility.HtmlDecode(AnyTag().Replace(html, "")), $"seed {Seed}, iteration {iteration}: {code}");
            Assert.DoesNotContain("<", HighlightSpan().Replace(html, ""));
        }
    }

    [Theory]
    [InlineData("sha256:0aeb89bd104892e7df3299f5b473cad38eafca3c61aaaa0000bbbb1111cc3fa1e", "sha256:0aeb89bd…cc3fa1e", 8, 7)]
    [InlineData("ed25519:8e49bd104892e7df3299f5b473cad38eafca3c61", "ed25519:8e49bd10…fca3c61", 8, 7)]
    [InlineData("short", "short", 8, 6)]
    [InlineData("sha256:abcdef", "sha256:abcdef", 8, 6)]
    [InlineData("nocolonbutverylongvalue0123456789", "nocolonb…456789", 8, 6)]
    public void HashesAreShortenedInTheMiddle(string value, string expected, int head, int tail) =>
        Assert.Equal(expected, Truncate.Middle(value, head, tail));

    [Fact]
    public void AShortHashKeepsItsWholeValueToCopy()
    {
        string value = "sha256:" + new string('a', 64);
        string html = Truncate.Hash(value).ToString();
        Assert.Contains($"data-copy=\"{value}\"", html);
        Assert.Contains($"title=\"{value}\"", html);
        Assert.Contains("sha256:aaaaaaaa…aaaaaa", WebUtility.HtmlDecode(html));
        Assert.Contains("data-copy=\"&lt;x&gt;\"", Truncate.Hash("<x>").ToString()); // encoded like any hole
        Assert.Throws<ArgumentOutOfRangeException>(() => Truncate.Middle("x", -1));
    }

    [Fact]
    public void OnThisPageListsHeadingsAndTopSymbolsOnly()
    {
        Html body = Html.Raw("""
            <h2 id="install">Install</h2><p>x</p><h3 id="from-git">From <code>git</code></h3>
            <h2>No id</h2><h4 id="deep">Too deep</h4><h2 id="bad id">Bad id</h2>
            <article class="symbol" id="sym-json.quote" data-toc="quote"><article class="symbol" id="sym-json.quote.x">
            """);
        string toc = Pages.OnThisPage(body).ToString();
        Assert.Contains("<li class=\"depth-2\"><a href=\"#install\">Install</a></li>", toc);
        Assert.Contains("<li class=\"depth-3\"><a href=\"#from-git\">From git</a></li>", toc);
        Assert.Contains("<a href=\"#sym-json.quote\">quote</a>", toc);
        Assert.DoesNotContain("deep", toc);
        Assert.DoesNotContain("No id", toc);
        Assert.DoesNotContain("Bad id", toc);
        Assert.DoesNotContain("quote.x", toc);
        Assert.Equal("", Pages.OnThisPage(Html.Raw("<p>nothing</p>")).ToString());
    }

    [Fact]
    public void OnThisPageStripsHeadingMarkupInLinearTime()
    {
        // A heading of a package's documentation full of unclosed '<': quadratic for a backtracking "<[^>]+>".
        Regex tag = (Regex)typeof(Pages).GetField("MarkupTag", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(null)!;
        Assert.Equal(RegexOptions.NonBacktracking, tag.Options & RegexOptions.NonBacktracking);
        string toc = Pages.OnThisPage(Html.Raw("<h2 id=\"x\">a<b>c</b>" + new string('<', 5000) + "</h2>")).ToString();
        Assert.Contains("<a href=\"#x\">ac", toc);
    }

    [Fact]
    public async Task TheThemeAndScriptsAreServedFromTheBinaryAndCachedByVersion()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string page = await registry.Http.GetStringAsync("/");
        Match theme = ThemeLink().Match(page);
        Assert.True(theme.Success);
        HttpResponseMessage css = await registry.Http.GetAsync(theme.Groups[1].Value);
        Assert.Equal("text/css", css.Content.Headers.ContentType!.MediaType);
        Assert.Contains("immutable", css.Headers.CacheControl!.ToString());
        string text = await css.Content.ReadAsStringAsync();
        Assert.Contains("--accent:", text);
        Assert.Contains("prefers-color-scheme: dark", text);
        Assert.Contains("prefers-reduced-motion", text);
        foreach (Match script in ScriptSource().Matches(page))
        {
            HttpResponseMessage js = await registry.Http.GetAsync(script.Groups[1].Value);
            Assert.Equal("text/javascript", js.Content.Headers.ContentType!.MediaType);
            string code = await js.Content.ReadAsStringAsync();
            Assert.DoesNotContain("innerHTML", code);
            Assert.DoesNotContain("outerHTML", code);
            Assert.DoesNotContain("insertAdjacentHTML", code);
            Assert.DoesNotContain("eval(", code);
            Assert.DoesNotContain("document.write", code);
        }
        Assert.Equal(2, ScriptTag().Count(page));
        Assert.DoesNotMatch(" on[a-z]+=\"", page); // no inline handler anywhere in the frame
        Assert.DoesNotContain("style=\"", page);   // no inline style either (the CSP would refuse it)
        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("/static/other.js")).StatusCode);
    }

    [Fact]
    public async Task HomeShowsTheSameDownloadCountsAsThePackagePages()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet"));
        for (int index = 0; index < 3; index++)
            await registry.Http.GetByteArrayAsync("v1/packages/greet/1.0.0.zip");
        await registry.Registry.FlushDownloadsAsync();
        string home = await registry.Http.GetStringAsync("/");
        string page = await registry.Http.GetStringAsync("/packages/greet");
        Assert.Contains("<dt>Downloads</dt><dd>3</dd>", home);
        Assert.Contains("3 in all · 3 for 1.0.0", page);
    }

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex AnyTag();

    [GeneratedRegex("</?span( class=\"tok-[a-z]+\")?>")]
    private static partial Regex HighlightSpan();

    [GeneratedRegex("href=\"(/static/theme/theme\\.css\\?v=[0-9a-f]{12})\"")]
    private static partial Regex ThemeLink();

    [GeneratedRegex("src=\"(/static/[a-z-]+\\.js\\?v=[0-9a-f]{12})\"")]
    private static partial Regex ScriptSource();

    [GeneratedRegex("<script ")]
    private static partial Regex ScriptTag();
}
