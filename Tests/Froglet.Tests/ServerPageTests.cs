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
    public void LocationHashSetMovesTheFragmentOnce()
    {
        const string source = """
            include std.dom;
            export fun Here(x: String): Node {
                location.hash = "view=carte";
                location.hash = "#view=carte";
                return <p>{location.hash + " " + location.search + " " + str(history.length)}</p>;
            }
            """;
        FletServerPage page = FletServerPage.CompileSource(source, Path.Combine(Path.GetTempPath(), "server-page-test.fletx"));
        page.Address = new Uri("http://example.test/index.html?mode=a#view=noeuds");
        Assert.Equal("<p>#view=carte ?mode=a 2</p>", page.Render("Here", "").Html);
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

    /// <summary>
    /// On the virtual machine: an if among a component's children is shown again when the state it reads changes, as
    /// one among an element's children is. (The server's DOM dispatches no event: the page does what the button's
    /// listener does, then the flush its timer would run.)
    /// </summary>
    [Fact]
    public void AnIfAmongAComponentsChildrenFollowsItsState()
    {
        const string source = """
            include std.dom;
            include std.ui;
            store { open: Bool = false }
            fun Box(children: List<Node>): Node { return <div id="box">{children}</div>; }
            fun Direct(): Node { return <div id="direct">{if (open()) <p id="direct-on">on</p>}</div>; }
            fun Wrapped(): Node { return <Box><span id="static">static</span>{if (open()) <p id="wrapped-on">on</p>}{if (!open()) <p id="wrapped-off">off</p>}</Box>; }
            fun shown(root: Element): String {
                String seen = "";
                if (root.querySelector("#direct-on") != null) { seen = seen + "direct-on "; }
                if (root.querySelector("#wrapped-on") != null) { seen = seen + "wrapped-on "; }
                if (root.querySelector("#wrapped-off") != null) { seen = seen + "wrapped-off "; }
                if (root.querySelector("#static") != null) { seen = seen + "static "; }
                return seen;
            }
            export fun Toggled(): Node {
                const root = <div><button id="toggle" onClick={fun(e: Event) { setOpen(!open()); }}>toggle</button><Direct/><Wrapped/></div>;
                String log = shown(root);
                setOpen(!open());
                flush();
                log = log + "| " + shown(root);
                setOpen(!open());
                flush();
                log = log + "| " + shown(root);
                return <section><pre>{log}</pre>{root}</section>;
            }
            """;
        string html = Render(source, "Toggled");
        Assert.Contains("<pre>wrapped-off static | direct-on wrapped-on static | wrapped-off static </pre>", html);
        // The static child keeps its place before the holes, inside the component's element.
        string box = html[html.IndexOf("id=\"box\"", StringComparison.Ordinal)..];
        Assert.True(box.IndexOf("id=\"static\"", StringComparison.Ordinal) < box.IndexOf("id=\"wrapped-off\"", StringComparison.Ordinal), html);
    }

    /// <summary>
    /// On the virtual machine: a for among a component's children that lists a store's field is listed again when the
    /// field is set (then flushed, as the timer a write starts would).
    /// </summary>
    [Fact]
    public void AForAmongAComponentsChildrenFollowsItsState()
    {
        const string source = """
            include std.dom;
            include std.ui;
            store { items: List<String> = ["a"] }
            fun Box(children: List<Node>): Node { return <div id="box">{children}</div>; }
            fun Listed(): Node { return <Box><span id="static">static</span>{for (x in items()) <i class="item">{x}</i>}</Box>; }
            export fun Listing(): Node {
                const root = <div><Listed/></div>;
                String log = root.textContent;
                setItems(["a", "b"]);
                flush();
                log = log + "|" + root.textContent;
                setItems(["c"]);
                flush();
                log = log + "|" + root.textContent;
                return <section><pre>{log}</pre>{root}</section>;
            }
            """;
        string html = Render(source, "Listing");
        Assert.Contains("<pre>statica|staticab|staticc</pre>", html);
        Assert.Contains("<div id=\"box\"><span id=\"static\">static</span><i class=\"item\">c</i>", html);
    }
}
