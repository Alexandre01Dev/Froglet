using Froglet.StandardLibrary.Dom.Server;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>.fletx</c> rendered on a server (<see cref="FletServerPage"/>): the same markup the browser build clones from
/// templates, built in memory and written as HTML.
/// </summary>
public sealed class ServerPageTests
{
    private static string Render(string source, string function, params string[] arguments) =>
        FletServerPage.CompileSource(source, Path.Combine(Path.GetTempPath(), "server-page-test.fletx")).Render(function, arguments).Html;

    [Fact]
    public void LocationReadsTheRequestsAddressAndHistoryMovesIt()
    {
        const string source = """
            include std.dom;
            export fun Here(x: String): Node {
                String before = location.pathname + location.search;
                history.pushState("billing", "facturation#plan");
                String? s = history.state;
                String text = before + " " + location.pathname + location.hash + " " + (if (s == null) "null" else s) + " " + str(history.length);
                return <p>{text}</p>;
            }
            """;
        FletServerPage page = FletServerPage.CompileSource(source, Path.Combine(Path.GetTempPath(), "server-page-test.fletx"));
        page.Address = new Uri("http://example.test/parametres/compte?x=1");
        Assert.Equal("<p>/parametres/compte?x=1 /parametres/facturation#plan billing 2</p>", page.Render("Here", "").Html);
    }

    [Fact]
    public void TextAndAttributeHolesAreFilled()
    {
        const string source = """
            include std.dom;
            export fun Hello(name: String): Node {
                return <p class="hello" title={name}>Hello {name}, <b>{str(name.length)}</b> letters</p>;
            }
            """;
        Assert.Equal("<p class=\"hello\" title=\"a&quot;&lt;b\">Hello a\"&lt;b, <b>4</b> letters</p>",
            Render(source, "Hello", "a\"<b"));
    }

    [Fact]
    public void ComponentsConditionsListsAndChildrenCompose()
    {
        const string source = """
            include std.dom;
            fun Item(label: String, strong: Bool): Node {
                return <li>{if (strong) <strong>{label}</strong> else <span>{label}</span>}</li>;
            }
            fun Box(title: String, children: List<Node>): Node {
                return <section><h2>{title}</h2>{children}</section>;
            }
            export fun Page(csv: String): Node {
                var items: List<String> = ["a", "b", "c"];
                return <Box title="List">
                    <ul>{for (item in items) <Item label={item} strong={item == "b"}/>}</ul>
                    <p>{items.length} items</p>
                </Box>;
            }
            """;
        Assert.Equal(
            "<section><h2>List</h2><ul><li><span>a</span></li><li><strong>b</strong></li><li><span>c</span></li></ul><p>3 items</p></section>",
            Render(source, "Page", "a,b,c"));
    }

    [Fact]
    public void SvgVoidElementsBooleansAndEntitiesAreWrittenAsHtml()
    {
        const string source = """
            include std.dom;
            export fun Form(flag: String): Node {
                return <form class="f"><svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><circle cx="11" cy="11" r="7"/><path d="m20 20-3.5-3.5"/></svg>
                    <input name="q" checked={flag == "yes"} maxlength="200"/>&nbsp;&amp;<br/><pre>{"\nline"}</pre></form>;
            }
            """;
        Assert.Equal(
            "<form class=\"f\"><svg class=\"icon\" viewBox=\"0 0 24 24\" aria-hidden=\"true\"><circle cx=\"11\" cy=\"11\" r=\"7\"></circle><path d=\"m20 20-3.5-3.5\"></path></svg><input name=\"q\" maxlength=\"200\" checked=\"\">&nbsp;&amp;<br><pre>\n\nline</pre></form>",
            Render(source, "Form", "yes"));
        Assert.DoesNotContain("checked", Render(source, "Form", "no"));
    }

    [Fact]
    public void StateRendersItsFirstValue()
    {
        const string source = """
            include std.dom;
            export fun Counter(start: String): Node {
                state count = start.length;
                derived double = count * 2;
                return <button onClick={fun(e: Event) { count += 1; }}>{count} / {double}</button>;
            }
            """;
        Assert.Equal("<button>3 / 6</button>", Render(source, "Counter", "abc"));
    }

    [Fact]
    public void ADocumentHasItsHeadEscapedAndRefusesInlineScript()
    {
        string html = FletServerPage.Document(new FletServerHead("en",
        [
            FletServerHeadElement.Title("a < b"),
            FletServerHeadElement.Of("link", ("rel", "stylesheet"), ("href", "/s.css?v=1&x=\"")),
            FletServerHeadElement.Of("script", ("src", "/app.js"), ("defer", "")),
        ]), "<p>x</p>");
        Assert.Contains("<title>a &lt; b</title>", html);
        Assert.Contains("<link rel=\"stylesheet\" href=\"/s.css?v=1&amp;x=&quot;\">", html);
        Assert.Contains("<script src=\"/app.js\" defer></script>", html);
        Assert.Throws<ArgumentException>(() => FletServerPage.Document(new FletServerHead("en",
            [FletServerHeadElement.Of("script", ("type", "module"))]), ""));
        Assert.Throws<ArgumentException>(() => FletServerPage.Document(new FletServerHead("en",
            [FletServerHeadElement.Of("meta", ("onload", "x"))]), ""));
    }

    [Fact]
    public void AnAttributeThatWouldRunScriptIsRefusedAtRenderTime()
    {
        const string source = """
            include std.dom;
            export fun Link(href: String): Node { return <a href={href}>go</a>; }
            """;
        Assert.Equal("<a href=\"/x\">go</a>", Render(source, "Link", "/x"));
        FletServerPageException refused = Assert.Throws<FletServerPageException>(() => Render(source, "Link", " JavaScript:alert(1)"));
        Assert.Contains("FLET3305", refused.Message);
    }
}
