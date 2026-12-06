using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Registry.Security;
using Froglet.Registry.Web;
using static Froglet.Registry.Web.SiteModels;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>The pieces of the site: the Froglet highlighter, short hashes, "On this page", the style sheet and scripts.</summary>
public sealed partial class UiTests
{
    private static Token T(string kind, string text) => new(kind, text);

    [Fact]
    public void TheHighlighterColoursWithTheCompilersLexer()
    {
        const string Code = "export fun area(side: Float): Float { return side * 2.5; } // area\nvar s = \"hi\"; /* note */";
        IReadOnlyList<Token> tokens = FrogletHighlighter.Tokens(Code);
        Assert.Equal([T("keyword", "export"), T("", " "), T("keyword", "fun"), T("", " "), T("function", "area"), T("punct", "(")], tokens.Take(6));
        Assert.Contains(T("type", "Float"), tokens);
        Assert.Contains(T("number", "2.5"), tokens);
        // Regression: a number with a unit (a UnitNumberToken) was coloured as punctuation; found by
        // RunnableTests.TheEditorColoursCodeAsTheServerDoes.
        Assert.Contains(T("number", "1s"), FrogletHighlighter.Tokens("wait(1s, 12px)"));
        Assert.Contains(T("number", "12px"), FrogletHighlighter.Tokens("wait(1s, 12px)"));
        Assert.Contains(T("comment", "// area"), tokens);
        Assert.Contains(T("comment", "/* note */"), tokens);
        Assert.Contains(T("string", "\"hi\""), tokens);
        // Nothing is lost or added: the pieces put back together are the input, and no two plain pieces touch.
        Assert.Equal(Code, string.Concat(tokens.Select(token => token.T)));
        Assert.DoesNotContain(tokens.Zip(tokens.Skip(1)), pair => pair.First.K == "" && pair.Second.K == "");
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
        Assert.Equal(code, string.Concat(FrogletHighlighter.Tokens(code).Select(token => token.T)));
        // As the page draws it: the pieces are text, in spans, whatever they hold.
        string page = Markup.Markdown("```froglet\n" + code + "\n```");
        Assert.True(Markup.IsInert(page), page);
        Assert.DoesNotContain("<script", page);
        Assert.DoesNotContain("<img", page);
        Assert.DoesNotContain("<b>", page);
    }

    [Fact]
    public void TheHighlighterSurvivesRandomInput()
    {
        const int Seed = 404;
        Random random = new(Seed);
        const string Alphabet = "fun var if \"'`${}()[]<>&;:,.0123456789abcXYZ/*\n\t\\#@!~^%";
        string[] kinds = ["", "keyword", "string", "number", "comment", "type", "function", "punct"];
        for (int iteration = 0; iteration < 2000; iteration++)
        {
            string code = new(Enumerable.Range(0, random.Next(120)).Select(_ => Alphabet[random.Next(Alphabet.Length)]).ToArray());
            IReadOnlyList<Token> tokens = FrogletHighlighter.Tokens(code);
            Assert.True(code == string.Concat(tokens.Select(token => token.T)), $"seed {Seed}, iteration {iteration}: {code}");
            Assert.All(tokens, token => Assert.Contains(token.K, kinds));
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
    public async Task AShortHashKeepsItsWholeValueToCopy()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Truncate.Middle("x", -1));
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet"));
        string page = await registry.Http.GetStringAsync("/packages/greet");
        Match integrity = Regex.Match(Markup.Bare(page), "<code title=\"(sha256:[0-9a-f]{64})\">(sha256:[0-9a-f]{8}…[0-9a-f]{6})</code><button[^>]* data-copy=\"(sha256:[0-9a-f]{64})\"");
        Assert.True(integrity.Success, Markup.Bare(page));
        Assert.Equal(integrity.Groups[1].Value, integrity.Groups[3].Value);
        Assert.Equal(Truncate.Middle(integrity.Groups[1].Value), integrity.Groups[2].Value);
    }

    private static Md Heading(int level, string? id, params Md[] children) => new("heading") { Level = level, Id = id, Children = [.. children] };

    private static Md Text(string text) => new("text") { Text = text };

    private static DocSymbol Symbol(string anchor, string name, int level, params DocSymbol[] children) =>
        new(anchor, "function", name, name, level, false, [], null, [], false, [], "", children);

    [Fact]
    public void OnThisPageListsHeadingsAndTopSymbolsOnly()
    {
        DocBody body = new("module", "/docs/p/1.0.0/api/json.html")
        {
            Doc = new Md("doc")
            {
                Children =
                [
                    Heading(2, "install", Text("Install")), new Md("para") { Children = [Text("x")] },
                    Heading(3, "from-git", Text("From "), new Md("code-inline") { Text = "git" }),
                    Heading(2, null, Text("No id")), Heading(4, "deep", Text("Too deep")), Heading(2, "bad id", Text("Bad id")),
                ],
            },
            Symbols = [Symbol("sym-json.quote", "quote", 2, Symbol("sym-json.quote.x", "x", 3)), Symbol("bad anchor", "bad", 2)],
        };
        List<TocEntry> toc = Pages.OnThisPage(body);
        Assert.Equal([new TocEntry(2, "install", "Install"), new TocEntry(3, "from-git", "From git"), new TocEntry(2, "sym-json.quote", "quote")], toc);
        Assert.Empty(Pages.OnThisPage(new DocBody("page", "") { Doc = new Md("doc") { Children = [new Md("para") { Children = [Text("nothing")] }] } }));
    }

    [Fact]
    public void OnThisPageIsBounded()
    {
        List<Md> headings = Enumerable.Range(0, 500).Select(index => Heading(2, "h" + index, Text("H" + index))).ToList();
        Assert.Equal(80, Pages.OnThisPage(new DocBody("page", "") { Doc = new Md("doc") { Children = headings } }).Count);
    }

    [Fact]
    public async Task TheStyleSheetAndScriptsAreCachedByVersion()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string page = await registry.Http.GetStringAsync("/");
        Match theme = ThemeLink().Match(page);
        Assert.True(theme.Success);
        HttpResponseMessage css = await registry.Http.GetAsync(theme.Groups[1].Value);
        Assert.Equal("text/css", css.Content.Headers.ContentType!.MediaType);
        Assert.Contains("immutable", css.Headers.CacheControl!.ToString());
        string text = await css.Content.ReadAsStringAsync();
        Assert.Contains("prefers-color-scheme:dark", text);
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
        Assert.Contains("<dt>Downloads</dt><dd>3</dd>", Markup.Bare(home));
        Assert.Contains("3 in all · 3 for 1.0.0", page);
    }

    [GeneratedRegex("href=\"(/static/site\\.css\\?v=[0-9a-f]{12})\"")]
    private static partial Regex ThemeLink();

    [GeneratedRegex("src=\"(/static/[a-z-]+\\.js\\?v=[0-9a-f]{12})\"")]
    private static partial Regex ScriptSource();

    [GeneratedRegex("<script ")]
    private static partial Regex ScriptTag();
}
