using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Js.Web;
using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;
using Xunit;

namespace Froglet.Js.Tests;

/// <summary>
/// <c>.fletx</c> components (LILYFRAME_FLETX_MOSS_PLAN.md §2.1, §2.2): markup read by the lexer, checked, compiled to
/// std.dom through std.ui, with its fixed parts in templates; run here as the web build on dom-run.mjs's small DOM.
/// </summary>
public sealed class FletxTests
{
    private static readonly string WEB = Path.Combine(AppContext.BaseDirectory, "Web");

    // ───────────────────────────── what markup becomes ─────────────────────────────

    /// <summary>
    /// A generated page links the web app manifest beside its application (manifest.json, else
    /// manifest.webmanifest), so that a host shows it as an installed app; none beside it, no link.
    /// </summary>
    [Fact]
    public void AGeneratedPage_LinksTheManifestBesideItsApplication()
    {
        string folder = Directory.CreateTempSubdirectory("froglet-fletx-manifest-").FullName;
        try
        {
            string entry = Path.Combine(folder, "app.fletx");
            Assert.Null(FletPage.ManifestBeside(entry));
            Assert.DoesNotContain("rel=\"manifest\"", FletPage.Generate("app", "app.fletx", [], new Dictionary<string, string>()));
            File.WriteAllText(Path.Combine(folder, "manifest.webmanifest"), "{}");
            Assert.Equal("manifest.webmanifest", FletPage.ManifestBeside(entry));
            File.WriteAllText(Path.Combine(folder, "manifest.json"), "{}");
            Assert.Equal("manifest.json", FletPage.ManifestBeside(entry));
            string page = FletPage.Generate("app", "app.fletx", ["app.css"], new Dictionary<string, string>(), FletPage.ManifestBeside(entry));
            Assert.Contains("<link rel=\"manifest\" href=\"manifest.json\">\n<link rel=\"stylesheet\"", page);
            Assert.Contains("<link rel=\"manifest\" href=\"a&quot;b.json\">", FletPage.Generate("app", "app.fletx", [], new Dictionary<string, string>(), "a\"b.json"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Markup_BecomesATemplateAndCallsThatFillIt()
    {
        SourceText text = SourceText.From("""
            include std.dom;
            export fun Row(name: String, n: Int): Node {
                return <li class="row" title={name}><b>{name}</b> has <i>{n}</i> items</li>;
            }
            """, "row.fletx");

        IReadOnlyDictionary<string, string> templates = FletMarkupInfo.TemplatesOf(text);
        string html = Assert.Single(templates).Value;
        // The element with a hole is marked once; a hole that is its parent's only child fills the parent.
        Assert.Equal("<li data-fx class=\"row\"><b data-fx></b> has <i data-fx></i> items</li>", html);
        Assert.StartsWith("fx-", templates.Keys.Single());

        SyntaxTree tree = SyntaxTree.Parse(text);
        Assert.Empty(tree.Diagnostics);
        // The file includes std.ui under the alias the calls use.
        Assert.Contains(tree.Root.Statements.OfType<IncludeDeclarationSyntax>(),
            include => include.ModuleQualifiedName == "std.ui" && include.Alias?.Text == "__ui");
    }

    [Fact]
    public void Markup_IsOnlyReadInFletxFiles()
    {
        // In a .flet file '<' stays an operator: the same text does not parse as markup.
        SyntaxTree plain = SyntaxTree.Parse("fun f(): Int { return <b>1</b>; }", "f.flet");
        Assert.NotEmpty(plain.Diagnostics);
        Assert.Empty(FletMarkupInfo.TemplatesOf(SourceText.From("const x = <b>1</b>;", "f.flet")));
    }

    [Fact]
    public void Comparisons_AndTypeArguments_AreNotMarkup()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            fun smaller(a: Int, b: Int): Bool { return a <b; }
            fun first(items: List<Int>): Int { return items[0]; }
            fun both(a: Int, b: Int, c: Int): Bool { return (a) <b && b <c; }
            """, "ops.fletx");
        Assert.Empty(tree.Diagnostics);
        Assert.Empty(FletMarkupInfo.TemplatesOf(tree.Text));
    }

    [Fact]
    public void Text_IsTrimmedAsJsxTrimsIt_AndEscapedInTheTemplate()
    {
        SourceText text = SourceText.From("""
            include std.dom;
            fun A(): Node {
                return <p>
                    one  two
                    three &amp; four &lt;b&gt; &#65;&nbsp;
                    <b>x</b> y
                </p>;
            }
            """, "a.fletx");
        string html = Assert.Single(FletMarkupInfo.TemplatesOf(text)).Value;
        Assert.Equal("<p>one  two three &amp; four &lt;b&gt; A <b>x</b> y</p>", html);
        Assert.Empty(SyntaxTree.Parse(text).Diagnostics);
    }

    [Fact]
    public void TheSameMarkup_HasTheSameTemplate()
    {
        SourceText text = SourceText.From("""
            include std.dom;
            fun A(): Node { return <b class="x">hi</b>; }
            fun B(): Node { return <b class="x">hi</b>; }
            fun C(): Node { return <b class="y">hi</b>; }
            """, "a.fletx");
        Assert.Equal(2, FletMarkupInfo.TemplatesOf(text).Count);
    }

    // ───────────────────────────── what is refused when compiled ─────────────────────────────

    [Theory]
    [InlineData("<script>alert(1)</script>", "FLET1912")]
    [InlineData("<div><style>p{}</style></div>", "FLET1912")]
    [InlineData("<iframe src=\"x\"/>", "FLET1912")]
    [InlineData("<div><object/></div>", "FLET1912")]
    [InlineData("<svg><script/></svg>", "FLET1912")]
    [InlineData("<blink>x</blink>", "FLET1913")]
    [InlineData("<DIV>x</DIV>", "FLET1913")]
    [InlineData("<div>x</span>", "FLET1914")]
    [InlineData("<div>x", "FLET1914")]
    [InlineData("<div", "FLET1914")]
    [InlineData("<br>", "FLET1914")]
    [InlineData("<div title=\"x>y</div>", "FLET1914")]
    [InlineData("<div>a } b</div>", "FLET1915")]
    [InlineData("<div>a < b</div>", "FLET1915")]
    [InlineData("<div>&bogus;</div>", "FLET1915")]
    [InlineData("<div>{if x}</div>", "FLET1916")]
    [InlineData("<div>{for (x of xs) <b/>}</div>", "FLET1916")]
    [InlineData("<div title={}>x</div>", "FLET1916")]
    [InlineData("<div title=x>y</div>", "FLET1917")]
    [InlineData("<div id=\"a\" id=\"b\">y</div>", "FLET1917")]
    [InlineData("<div onEvent(name, f)>y</div>", "FLET1918")]
    [InlineData("<div onClick=\"go()\">y</div>", "FLET1919")]
    [InlineData("<div onclick=\"go()\">y</div>", "FLET1919")]
    [InlineData("<div onclick={f}>y</div>", "FLET1919")]
    [InlineData("<svg><path Onclick=\"x\"/></svg>", "FLET1920")]
    [InlineData("<div onClick>y</div>", "FLET1919")]
    [InlineData("<div className=\"a\">y</div>", "FLET1920")]
    [InlineData("<div href=\"a\">y</div>", "FLET1920")]
    [InlineData("<div bogus=\"a\">y</div>", "FLET1920")]
    [InlineData("<a href=\"javascript:alert(1)\">y</a>", "FLET1921")]
    [InlineData("<a href=\" Java\tScript:alert(1)\">y</a>", "FLET1921")]
    [InlineData("<img src=\"data:text/html,<b>\"/>", "FLET1921")]
    [InlineData("<form action=\"vbscript:x\">y</form>", "FLET1921")]
    [InlineData("<>x</>", "FLET1910")]
    public void Markup_ThatIsWrong_IsACompileError(string markup, string code)
    {
        SyntaxTree tree = SyntaxTree.Parse(
            "include std.dom;\nfun f(e: Event) {}\nfun A(): Node {\n    return " + markup + ";\n}\n", "a.fletx");
        Assert.Contains(tree.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Theory]
    [InlineData("<div>{true}</div>", "FLET1922")]
    [InlineData("<div title={[1, 2]}>x</div>", "FLET1922")]
    [InlineData("<div>{document}</div>", "FLET1922")]
    public void AValueMarkupCannotShow_IsACompileError(string markup, string code)
    {
        FletWebCompilationResult result = FletWebCompiler.CompileSource(
            "include std.dom;\nexport fun A(): Node {\n    return " + markup + ";\n}\n", "a.fletx");
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Fact]
    public void AnUnknownComponent_IsReportedOnItsTag()
    {
        string source = "include std.dom;\nexport fun A(): Node {\n    return <div><Missing a=\"1\"/></div>;\n}\n";
        FletWebCompilationResult result = FletWebCompiler.CompileSource(source, "a.fletx");
        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Message.Contains("Missing", StringComparison.Ordinal));
        Assert.Equal(source.IndexOf("Missing", StringComparison.Ordinal), diagnostic.Span.Start);
    }

    [Fact]
    public void AComponentCalledWithAWrongArgument_IsACompileError()
    {
        FletWebCompilationResult result = FletWebCompiler.CompileSource("""
            include std.dom;
            fun Item(name: String): Node { return <li>{name}</li>; }
            export fun A(): Node { return <ul><Item name={3}/></ul>; }
            """, "a.fletx");
        Assert.False(result.IsSuccess);
        FletWebCompilationResult unknown = FletWebCompiler.CompileSource("""
            include std.dom;
            fun Item(name: String): Node { return <li>{name}</li>; }
            export fun A(): Node { return <ul><Item nam="x"/></ul>; }
            """, "a.fletx");
        Assert.False(unknown.IsSuccess);
    }

    /// <summary>Seeded random markup: the scanner ends, with diagnostics or without, and never throws.</summary>
    [Fact]
    public void RandomMarkup_NeverHangsOrThrows()
    {
        string[] pieces =
        [
            "<div", "<b", "<Item", "<svg", "<path", "<br", ">", "/>", "</div>", "</b>", "</Item>", "</svg>", "</", "<", "{", "}", "{if (",
            "{for (x in xs)", " key(", ")", "(", "else", " class=", " title=", " onClick=", " onEvent(", "\"", "'", "a", "x.y", " ", "\n",
            "&amp;", "&", ";", "=", "fun(e: Event) {", "return", "<>", "</>", "/*", "*/", "//", "${", "\\", "\0", "é", "1.5", ",", "[", "]"
        ];
        Random random = new(20261203);
        for (int round = 0; round < 3000; round++)
        {
            StringBuilder source = new("fun A(): Node { return ");
            int count = random.Next(1, 40);
            for (int index = 0; index < count; index++)
                source.Append(pieces[random.Next(pieces.Length)]);
            source.Append("; }");
            SourceText text = SourceText.From(source.ToString(), "fuzz.fletx");
            Lexer lexer = new(text);
            IReadOnlyList<SyntaxToken> tokens = lexer.LexAll();
            Assert.Equal(SyntaxKind.EndOfFileToken, tokens[^1].Kind);
            // Every token and diagnostic stays inside the file.
            Assert.All(tokens, token => Assert.InRange(token.Position, 0, text.Length));
            Assert.All(lexer.Diagnostics, diagnostic => Assert.InRange(diagnostic.Span.End, 0, text.Length));
            SyntaxTree.Parse(text);
        }
    }

    [Fact]
    public void DeepMarkup_IsRefusedNotOverflowed()
    {
        string source = "fun A(): Node { return " + string.Concat(Enumerable.Repeat("<div>", 5000)) + "; }";
        SyntaxTree tree = SyntaxTree.Parse(source, "deep.fletx");
        Assert.Contains(tree.Diagnostics, diagnostic => diagnostic.Code == "FLET1911");
    }

    [Theory]
    [InlineData("<a>{")]
    [InlineData("<A>{")]
    [InlineData("<a>{if (x) ")]
    [InlineData("<a title={")]
    public void DeepHoles_AreRefusedNotOverflowed(string piece)
    {
        string source = "fun A(): Node { return " + string.Concat(Enumerable.Repeat(piece, 3000)) + "; }";
        SyntaxTree tree = SyntaxTree.Parse(source, "deep.fletx");
        Assert.Contains(tree.Diagnostics, diagnostic => diagnostic.Code == "FLET1911");
    }

    [Fact]
    public void DeepComponentFunctions_AreReadWithoutOverflow()
    {
        string source = string.Concat(Enumerable.Repeat("fun A(): Node {\n", 3000));
        SyntaxTree tree = SyntaxTree.Parse(source, "deep.fletx");
        Assert.NotEmpty(tree.Diagnostics);
    }

    [Fact]
    public async Task AnElementWithManyHoles_IsFilledByStatements_AndShowsThemAll()
    {
        string cells = string.Concat(Enumerable.Range(0, 80).Select(k => $"<i data-k={{n + {k}}}>{{n * {k}}}</i>"));
        string output = await RunApplication(new()
        {
            ["app.fletx"] = "include std.dom;\nexport fun App(): Node {\n    const n = 3;\n    return <p id=\"p\">" + cells + "</p>;\n}\n"
        }, """[{"dump": true}]""");
        Assert.Equal(80, Lines(output).Count(line => line.Contains("<i ", StringComparison.Ordinal)));
        Assert.Contains("data-k=\"82\"", output);
        Assert.Contains("\"237\"", output);
    }

    // ───────────────────────────── on a page ─────────────────────────────

    [Fact]
    public async Task AnApplication_NeedsNoHtmlFile_AndShowsItsRootComponent()
    {
        string output = await RunApplication(new()
        {
            ["app.fletx"] = """
                include std.dom;

                record Tree { pid: String, name: String, processes: Int, cpu: Float, selected: Bool }

                fun pct(v: Float): String { return v.toFixed(1) + " %"; }

                fun TreeItem(it: Tree, cpu: Bool, onOpen: fun(String): Void): Node {
                    return <div class="item" data-pid={it.pid} aria-selected={it.selected} hidden={it.processes == 0}>
                        <span class="name">{it.name}</span>
                        <span class="procs"><b>{it.processes}</b> processes</span>
                        {if (cpu) <span class="cpu">{pct(it.cpu)}</span>}
                        <button class="go" type="button" onClick={fun(e: Event) { onOpen(it.pid); }}>Open</button>
                    </div>;
                }

                fun Card(title: String, children: List<Node>): Node {
                    return <section class="card"><h2>{title}</h2><div class="body">{children}</div></section>;
                }

                export fun App(): Node {
                    const trees = [
                        Tree(pid: "10", name: "<b>one</b>", processes: 3, cpu: 12.5, selected: true),
                        Tree(pid: "20", name: "two", processes: 0, cpu: 0.0, selected: false)
                    ];
                    const open = fun(pid: String): Void { console.log("open " + pid); };
                    return <main id="app">
                        <Card title="Trees">
                            before
                            {for (it in trees) key(it.pid) <TreeItem it={it} cpu={it.selected} onOpen={open}/>}
                            <p class="count">{len(trees)} trees, {if (len(trees) > 5) "many" else "few"}</p>
                        </Card>
                    </main>;
                }
                """
        }, """[{"dump": true}, {"event": "click", "target": "[data-pid=\"20\"] .go"}, {"event": "click", "target": "[data-pid=\"10\"] .go"}]""");

        // The root component is in the body, from templates; a string is text, never markup.
        Assert.Contains("<main id=\"app\">", output);
        Assert.Contains("\"<b>one</b>\"", output);
        Assert.DoesNotContain("<b>one", output.Replace("\"<b>one</b>\"", ""));
        Assert.Contains("data-pid=\"10\"", output);
        Assert.Contains("aria-selected=\"true\"", output);
        Assert.Contains("\"12.5 %\"", output);
        Assert.Contains("\"few\"", output);
        Assert.Contains("\"before\"", output);
        // The second item has no cpu and is hidden; only it carries hidden.
        Assert.Single(Lines(output), line => line.Contains(" hidden=\"\"", StringComparison.Ordinal) && line.Contains("data-pid", StringComparison.Ordinal));
        Assert.Single(Lines(output), line => line.Contains("class=\"cpu\"", StringComparison.Ordinal));
        // Each button calls its own item's listener.
        Assert.EndsWith("log: open 20\nlog: open 10\n", output);
        // No placeholder is left in the page's tree (the templates themselves aside).
        string body = output[output.IndexOf("<main", StringComparison.Ordinal)..];
        Assert.DoesNotContain("<template", body[..body.IndexOf("log: open", StringComparison.Ordinal)]);
    }

    [Fact]
    public void ANativeEntry_WithoutApp_HasThePageOfTheApplicationItStandsFor()
    {
        string folder = Directory.CreateTempSubdirectory("froglet-fletx-native-").FullName;
        try
        {
            string app = Path.Combine(folder, "app.fletx");
            string native = Path.Combine(folder, "app.native.fletx");
            string lone = Path.Combine(folder, "lone.native.fletx");
            File.WriteAllText(app, "include std.dom;\nexport fun App(): Node { return <p>x</p>; }\n");
            File.WriteAllText(native, "include std.dom;\nexport fun start() { document.body.append(<p>x</p>); }\n");
            File.WriteAllText(lone, "include std.dom;\nexport fun start() { }\n");
            Assert.Equal(app, FletPage.ApplicationFile(app));
            Assert.Equal(app, FletPage.ApplicationFile(native));
            Assert.Null(FletPage.ApplicationFile(lone));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task AListHole_ThatFollowsAState_ShowsTheNewList()
    {
        // {dots(n)} reads the state n through a function: the hole is filled again, with one <i> per n.
        string output = await RunApplication(new()
        {
            ["app.fletx"] = """
                include std.dom;

                fun dots(k: Int): List<Node> {
                    var out: List<Node> = [];
                    var i = 0;
                    while (i < k) {
                        out.add(<i>x</i>);
                        i += 1;
                    }
                    return out;
                }

                export fun App(): Node {
                    state n = 1;
                    return <div id="d" onClick={fun(e: Event) { n += 1; }}>{dots(n)}</div>;
                }
                """
        }, """[{"dump": true}, {"event": "click", "target": "#d"}, {"advance": 0}, {"dump": true}]""");
        string[] dumps = output.Split("dump:\n");
        Assert.Equal(1, Lines(dumps[1]).Count(line => line.TrimStart().StartsWith("<i", StringComparison.Ordinal)));
        Assert.Equal(2, Lines(dumps[2]).Count(line => line.TrimStart().StartsWith("<i", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AnImportedModulesTypedVariable_KeepsItsType_AfterAnotherModulesCall()
    {
        // first.flet's variable is set by a call; bag.flet's list, set after it in the module order, is still a
        // List<String> on the web: its members compile (no FLETJS007).
        string output = await RunApplication(new()
        {
            ["first.flet"] = """
                fun seed(): Int { return 2; }
                var seeded = seed();
                export fun seedOf(): Int { return seeded; }
                """,
            ["bag.flet"] = """
                include first as first;
                var items: List<String> = [];
                export fun add(item: String) { items.add(item); }
                export fun count(): Int { return items.length + first.seedOf(); }
                """,
            ["app.fletx"] = """
                include std.dom;
                include bag as bag;
                export fun App(): Node {
                    bag.add("a");
                    bag.add("b");
                    return <p id="p">{bag.count()}</p>;
                }
                """
        }, """[{"dump": true}]""");
        Assert.Contains("\"4\"", output);
    }

    [Fact]
    public async Task Components_InAnotherFile_AndStateInAModule_Work()
    {
        string output = await RunApplication(new()
        {
            ["app.fletx"] = """
                include std.dom;
                import parts.{Badge, countBadges};

                export fun App(): Node {
                    return <p><Badge label="a"/><Badge label="b"/> made {countBadges()}</p>;
                }
                """,
            ["parts.fletx"] = """
                include std.dom;

                var made: Int = 0;

                export fun countBadges(): Int { return made; }

                export fun Badge(label: String): Node {
                    made += 1;
                    return <span class="badge" data-n={made}>{label}</span>;
                }
                """
        }, """[{"dump": true}]""");

        Assert.Contains("data-n=\"1\"", output);
        Assert.Contains("data-n=\"2\"", output);
        Assert.Contains("\"2\"", output);
    }

    [Fact]
    public async Task Events_Styles_Values_AndSvg_ReachThePage()
    {
        string output = await RunApplication(new()
        {
            ["app.fletx"] = """
                include std.dom;

                export fun App(): Node {
                    const width = 40;
                    const maybe: String? = null;
                    const hint: String? = "typed";
                    return <form>
                        <input type="text" value={"x" + str(width)} placeholder={hint} title={maybe}/>
                        <div class="bar" style={{"width": str(width) + "%"}} onEvent("my-event", fun(e: Event) { console.log("mine"); })>
                            <svg viewBox="0 0 16 16" class="icon"><path d="M1 1h14" stroke-width={width / 20}/></svg>
                        </div>
                        {maybe}
                    </form>;
                }
                """
        }, """[{"dump": true}, {"event": "my-event", "target": ".bar"}]""");

        Assert.Contains("placeholder=\"typed\"", output);
        Assert.DoesNotContain("title=", output);
        Assert.Contains("style=\"width: 40%;\"", output);
        // (The test DOM reads the template's attribute names in lower case; a browser's parser keeps SVG's viewBox.)
        Assert.Contains("<svg viewbox=\"0 0 16 16\" class=\"icon\">", output.Replace(" data-fx=\"\"", ""),
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("stroke-width=\"2\"", output);
        Assert.EndsWith("log: mine\n", output);
    }

    [Fact]
    public async Task AComponent_ReturnsSvgElements_ThatAnSvgElsewhereShows()
    {
        string output = await RunApplication(new()
        {
            ["app.fletx"] = """
                include std.dom;

                record Box { id: String, x: Int, label: String }

                fun BoxNode(b: Box): Node {
                    return <g class="node" transform={"translate(" + str(b.x) + ",0)"} data-id={b.id}><rect width="90" height="34" rx="7"/><text x="10" y="21">{b.label}</text></g>;
                }

                fun Edge(d: String): Node { return <path class="edge" d={d} marker-end="url(#arrow)"/>; }

                export fun App(): Node {
                    const boxes = [Box(id: "a", x: 0, label: "first"), Box(id: "b", x: 120, label: "second")];
                    return <main><svg id="canvas"><defs><marker id="arrow" viewBox="0 0 10 10" refX="10" refY="5"><path d="M0,0 L10,5 L0,10 z"/></marker></defs><g id="world">{Edge("M0,17 L120,17")}{for (b in boxes) key(b.id) <BoxNode b={b}/>}</g></svg></main>;
                }
                """
        }, """[{"dump": true}]""");

        string page = output.Replace(" data-fx=\"\"", "");
        // (The template's own attributes come first, then those its holes set.)
        Assert.Contains("<path class=\"edge\" marker-end=\"url(#arrow)\" d=\"M0,17 L120,17\"", page);
        // The dump writes an element a line: the first box, its rectangle, its text, then the second box.
        List<string> lines = [.. Lines(page).Select(line => line.Trim())];
        int box = lines.FindIndex(line => line.StartsWith("<g class=\"node\" transform=\"translate(0,0)\" data-id=\"a\"", StringComparison.Ordinal));
        Assert.True(box >= 0, page);
        Assert.StartsWith("<rect width=\"90\" height=\"34\" rx=\"7\"", lines[box + 1]);
        Assert.StartsWith("<text x=\"10\" y=\"21\"", lines[box + 2]);
        Assert.Contains("\"first\"", lines[box + 3]);
        Assert.Contains(lines, line => line.StartsWith("<g class=\"node\" transform=\"translate(120,0)\" data-id=\"b\"", StringComparison.Ordinal));
        // The <svg> each SVG root's template is written in for the parser stays in the template.
        Assert.DoesNotContain("data-fx-svg", page);
    }

    [Theory]
    [InlineData("<g><script/></g>", "FLET1912")]
    [InlineData("<g><foreignObject/></g>", "FLET1912")]
    [InlineData("<path onclick=\"x\"/>", "FLET1919")]
    [InlineData("<g><div/></g>", "FLET1913")]
    public void AnSvgRoot_IsCheckedAsSvgInsideAnSvgElement(string markup, string code)
    {
        SyntaxTree tree = SyntaxTree.Parse(
            "include std.dom;\nfun A(): Node {\n    return " + markup + ";\n}\n", "a.fletx");
        Assert.Contains(tree.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Fact]
    public async Task APageWithItsOwnHtml_GetsTheTemplatesItsComponentsClone()
    {
        string folder = Directory.CreateTempSubdirectory("froglet-fletx-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "logic.fletx"), """
                include std.dom;
                fun Hello(name: String): Node { return <b class="hello">Hello {name}</b>; }
                export fun start() { document.getElementById("slot").append(<Hello name="page"/>); }
                """);
            FletWebCompilationResult result = FletWebCompiler.CompileFile(Path.Combine(folder, "logic.fletx"));
            Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
            Assert.False(result.IsApplication);
            string page = FletPage.WithTemplates(
                "<!doctype html><body><div id=\"slot\"></div><script type=\"application/froglet\" src=\"logic.fletx\"></script></body>",
                result.Templates);
            // Written twice, the page holds the templates once.
            Assert.Equal(page, FletPage.WithTemplates(page, result.Templates));
            Assert.Contains("<template id=\"fx-", page);
            Assert.True(page.IndexOf("<template", StringComparison.Ordinal) < page.IndexOf("<script", StringComparison.Ordinal));

            string output = await RunPage(folder, page, result.JavaScript!, "[{\"dump\": true}]");
            Assert.Contains("\"Hello\"", output.Replace("\"Hello page\"", "\"Hello\""));
            Assert.Contains("<b class=\"hello\"", output);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task WithoutItsTemplate_AComponentFailsWithAClearError()
    {
        string folder = Directory.CreateTempSubdirectory("froglet-fletx-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "logic.fletx"), """
                include std.dom;
                export fun start() { document.body.append(<b>x</b>); }
                """);
            FletWebCompilationResult result = FletWebCompiler.CompileFile(Path.Combine(folder, "logic.fletx"));
            Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
            string output = await RunPage(folder, "<!doctype html><body></body>", result.JavaScript!, "[]");
            Assert.StartsWith("error: FLET3307:", output);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void ASiteWithNoPage_IsBuiltWithOne()
    {
        string site = Directory.CreateTempSubdirectory("froglet-fletx-site-").FullName;
        string output = site + "-web";
        try
        {
            File.WriteAllText(Path.Combine(site, "app.fletx"), """
                include std.dom;
                export fun App(): Node { return <main><h1>Hi</h1></main>; }
                """);
            File.WriteAllText(Path.Combine(site, "app.css"), "main { color: teal; }");
            FletWebSiteResult built = FletWebSite.Build(site, output);
            Assert.True(built.Success, string.Join("\n", built.Diagnostics));
            Assert.Contains("app.html", built.Files);
            Assert.Contains("app.js", built.Files);
            Assert.Contains("app.css", built.Files);
            Assert.DoesNotContain("app.fletx", built.Files);
            string page = File.ReadAllText(Path.Combine(output, "app.html"));
            Assert.StartsWith(FletPage.GeneratedMark, page);
            Assert.Contains("<link rel=\"stylesheet\" href=\"app.css\">", page);
            Assert.Contains("<template id=\"fx-", page);
            Assert.Contains("data-froglet=\"app.js\"", page);
            Assert.True(page.IndexOf("<template", StringComparison.Ordinal) < page.IndexOf("<script", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(site, recursive: true);
            if (Directory.Exists(output))
                Directory.Delete(output, recursive: true);
        }
    }

    // ───────────────────────────── state, derived, effect, store (§2.3) ─────────────────────────────

    [Fact]
    public async Task AState_RewritesOnlyWhatReadsIt_OncePerFlush()
    {
        string output = await RunApplication(new()
        {
            ["app.fletx"] = """
                include std.dom;

                var rendered: Int = 0;

                export fun App(): Node {
                    state count = 0;
                    derived double = count * 2;
                    effect { console.log("count is " + str(count)); }
                    rendered += 1;
                    return <button id="b" data-rendered={rendered} onClick={fun(e: Event) { count += 1; }}>
                        Clicks: {count} (double: {double}, "${count}")
                    </button>;
                }
                """
        }, """[{"dump": true}, {"event": "click", "target": "#b"}, {"event": "click", "target": "#b"}, {"dump": true}, {"advance": 0}, {"dump": true}]""");

        string[] dumps = output.Split("dump:\n");
        Assert.Equal(4, dumps.Length);
        // The effect ran when it was made, and once for the two writes of one turn.
        Assert.Equal("log: count is 0\n", dumps[0]);
        Assert.Contains("\"0\"", dumps[1]);
        // Before the flush the page still shows the old value; after it, the new one.
        Assert.Contains("\"0\"", dumps[2]);
        Assert.DoesNotContain("\"2\"", dumps[2]);
        Assert.Contains("log: count is 2", dumps[2]);
        Assert.DoesNotContain("count is 1", output);
        Assert.Contains("\"2\"", dumps[3]);
        Assert.Contains("\"4\"", dumps[3]);
        // "${count}" in text is text around a hole: the quotes and the $ stay, the hole shows the value.
        Assert.Contains("\\\"$\"\"2\"\"\\\")\"", string.Concat(dumps[3].Split('\n').Select(line => line.Trim())));
        // The component ran once: the button is the same element.
        Assert.Contains("data-rendered=\"1\"", dumps[3]);
        Assert.DoesNotContain("data-rendered=\"2\"", output);
    }

    [Fact]
    public async Task AStore_IsSharedAcrossFiles_AndAKeyedFor_KeepsTheNodesOfUnchangedItems()
    {
        string output = await RunApplication(new()
        {
            ["board.fletx"] = """
                include std.dom;

                export record Row { id: String, label: String }

                store {
                    rows: List<Row> = []
                    selected: String = ""
                }
                """,
            ["app.fletx"] = """
                include std.dom;
                include board as board;

                var made: Int = 0;

                fun parse(text: String): List<board.Row> {
                    var rows: List<board.Row> = [];
                    var rest = text;
                    while (rest.length > 0) {
                        const comma = rest.indexOf(",");
                        var id = rest;
                        if (comma >= 0) {
                            id = rest.substring(0, comma);
                            rest = rest.substring(comma + 1, rest.length - comma - 1);
                        } else {
                            rest = "";
                        }
                        rows.add(board.Row(id: id, label: id.toUpper()));
                    }
                    return rows;
                }

                fun RowView(row: board.Row): Node {
                    made += 1;
                    return <li data-made={made} class={if (board.selected() == row.id) "on" else "off"}>{row.label}</li>;
                }

                export fun App(): Node {
                    return <div>
                        <ul id="list">{for (row in board.rows()) key(row.id) <RowView row={row}/>}</ul>
                        <p id="sel">Selected: {board.selected()}</p>
                    </div>;
                }

                export fun start() {
                    document.body.append(App());
                    onMessage(fun(channel: String, payload: String) {
                        if (channel == "rows") { board.setRows(parse(payload)); }
                        if (channel == "select") { board.setSelected(payload); }
                    });
                }
                """
        }, """[{"message": ["rows", "a,b,c"]}, {"advance": 0}, {"dump": true}, {"message": ["rows", "c,a,d"]}, {"advance": 0}, {"dump": true}, {"message": ["select", "a"]}, {"advance": 0}, {"dump": true}]""");

        string[] dumps = output.Split("dump:\n");
        Assert.Equal(4, dumps.Length);
        Assert.Equal(["1", "2", "3"], MadeOrder(dumps[1]));
        // c and a keep their nodes and change places, b is gone, d is new.
        Assert.Equal(["3", "1", "4"], MadeOrder(dumps[2]));
        Assert.DoesNotContain("\"B\"", dumps[2]);
        // Selecting rewrites two attributes and one text: no item is rendered again.
        Assert.Equal(["3", "1", "4"], MadeOrder(dumps[3]));
        Assert.Single(Lines(dumps[3]), line => line.Contains("class=\"on\"", StringComparison.Ordinal));
        Assert.Contains("data-made=\"1\" class=\"on\"", dumps[3].Replace(" data-key=\"a\"", "").Replace(" data-fx=\"\"", ""));
        Assert.Contains("\"a\"", dumps[3]);
    }

    private static string[] MadeOrder(string dump) =>
        Lines(dump).Where(line => line.Contains("data-made=\"", StringComparison.Ordinal))
            .Select(line => line[(line.IndexOf("data-made=\"", StringComparison.Ordinal) + 11)..])
            .Select(rest => rest[..rest.IndexOf('"')]).ToArray();

    [Fact]
    public async Task WhatAnIfShows_ComesAndGoesWithItsState_AndItsOwnEffectsEndWithIt()
    {
        string output = await RunApplication(new()
        {
            ["app.fletx"] = """
                include std.dom;

                fun Child(tick: fun(): Int): Node {
                    state n = 0;
                    effect { console.log("child sees " + str(n) + " at " + str(tick())); }
                    return <b id="c" onClick={fun(e: Event) { n += 1; }}>{n}</b>;
                }

                export fun App(): Node {
                    state shown = true;
                    state ticks = 0;
                    const tick = fun(): Int { return ticks; };
                    return <div>
                        <button id="t" onClick={fun(e: Event) { shown = !shown; }}>toggle</button>
                        <button id="k" onClick={fun(e: Event) { ticks += 1; }}>tick</button>
                        {if (shown) <Child tick={tick}/>}
                    </div>;
                }
                """
        }, """[{"event": "click", "target": "#c"}, {"advance": 0}, {"event": "click", "target": "#k"}, {"advance": 0}, {"event": "click", "target": "#t"}, {"advance": 0}, {"dump": true}, {"event": "click", "target": "#k"}, {"advance": 0}, {"event": "click", "target": "#t"}, {"advance": 0}, {"dump": true}]""");

        string[] dumps = output.Split("dump:\n");
        Assert.Equal(3, dumps.Length);
        // The child's effect follows its own state and, through the function it was given, its parent's.
        Assert.Equal("log: child sees 0 at 0\nlog: child sees 1 at 0\nlog: child sees 1 at 1\n", dumps[0]);
        Assert.DoesNotContain("<b ", dumps[1]);
        // Hidden, the child is gone with its effect: the parent's state changes and nothing of it runs. Shown again,
        // it is a new child, with its own state.
        Assert.StartsWith("<html", dumps[1].TrimStart());
        Assert.Equal(1, Lines(dumps[1]).Count(line => line.StartsWith("log: child sees", StringComparison.Ordinal)));
        Assert.Contains("log: child sees 0 at 2", dumps[1]);
        Assert.Contains("<b ", dumps[2]);
        Assert.Contains("\"0\"", dumps[2]);
    }

    /// <summary>The page of <see cref="AnIfAmongAComponentsChildren_FollowsItsState"/> and its VM and native twins.</summary>
    internal const string IfAmongChildrenSource = """
        include std.dom;
        include std.ui;
        store { open: Bool = false }
        fun Box(children: List<Node>): Node { return <div id="box">{children}</div>; }
        fun Direct(): Node { return <div id="direct">{if (open()) <p id="direct-on">on</p>}</div>; }
        fun Wrapped(): Node { return <Box><span id="static">static</span>{if (open()) <p id="wrapped-on">on</p>}{if (!open()) <p id="wrapped-off">off</p>}</Box>; }
        export fun App(): Node { return <div><button id="toggle" onClick={fun(e: Event) { setOpen(!open()); }}>toggle</button><Direct/><Wrapped/></div>; }
        """;

    /// <summary>
    /// An if among a component's children is shown again when the state it reads changes, as one among an element's
    /// children is: the list the component receives holds a place for it.
    /// </summary>
    [Fact]
    public async Task AnIfAmongAComponentsChildren_FollowsItsState()
    {
        string output = await RunApplication(new() { ["app.fletx"] = IfAmongChildrenSource },
            """[{"dump": true}, {"event": "click", "target": "#toggle"}, {"advance": 0}, {"dump": true}, {"event": "click", "target": "#toggle"}, {"advance": 0}, {"dump": true}]""");

        string[] dumps = output.Split("dump:\n");
        Assert.Equal(4, dumps.Length);
        (bool Direct, bool On, bool Off, bool Static) Shown(string dump) => (
            dump.Contains("id=\"direct-on\"", StringComparison.Ordinal),
            dump.Contains("id=\"wrapped-on\"", StringComparison.Ordinal),
            dump.Contains("id=\"wrapped-off\"", StringComparison.Ordinal),
            dump.Contains("id=\"static\"", StringComparison.Ordinal));
        Assert.Equal((false, false, true, true), Shown(dumps[1]));
        Assert.Equal((true, true, false, true), Shown(dumps[2]));
        Assert.Equal((false, false, true, true), Shown(dumps[3]));
        // The static child keeps its place before the holes, inside the component's element.
        string box = dumps[3][dumps[3].IndexOf("id=\"box\"", StringComparison.Ordinal)..];
        Assert.True(box.IndexOf("id=\"static\"", StringComparison.Ordinal) < box.IndexOf("id=\"wrapped-off\"", StringComparison.Ordinal));
    }

    /// <summary>
    /// A for among a component's children that lists a store's field is listed again when the field changes: its
    /// items are a hole that follows its state, as an if there is.
    /// </summary>
    [Fact]
    public async Task AForAmongAComponentsChildren_FollowsItsState()
    {
        string output = await RunApplication(new()
        {
            ["app.fletx"] = """
                include std.dom;
                include std.ui;
                store { items: List<String> = ["a"] }
                fun Box(children: List<Node>): Node { return <div id="box">{children}</div>; }
                fun more() {
                    if (items().length == 1) { setItems(["a", "b"]); } else { setItems(["c"]); }
                }
                fun Listed(): Node { return <Box><span id="static">static</span>{for (x in items()) <i id={"item-" + x}>{x}</i>}</Box>; }
                export fun App(): Node { return <div><button id="more" onClick={fun(e: Event) { more(); }}>more</button><Listed/></div>; }
                """
        }, """[{"dump": true}, {"event": "click", "target": "#more"}, {"advance": 0}, {"dump": true}, {"event": "click", "target": "#more"}, {"advance": 0}, {"dump": true}]""");

        string[] dumps = output.Split("dump:\n");
        Assert.Equal(4, dumps.Length);
        string Items(string dump) => string.Concat(new[] { "a", "b", "c" }
            .Where(x => dump.Contains("id=\"item-" + x + "\"", StringComparison.Ordinal)));
        Assert.Equal("a", Items(dumps[1]));
        Assert.Equal("ab", Items(dumps[2]));
        Assert.Equal("c", Items(dumps[3]));
        // The static child keeps its place before the items, inside the component's element.
        string box = dumps[3][dumps[3].IndexOf("id=\"box\"", StringComparison.Ordinal)..];
        Assert.True(box.IndexOf("id=\"static\"", StringComparison.Ordinal) < box.IndexOf("id=\"item-c\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AStoreField_SetToTheValueItHolds_RunsNothing()
    {
        string output = await RunApplication(new()
        {
            ["counter.fletx"] = """
                store {
                    count: Int = 0
                    names: List<String> = []
                }
                """,
            ["app.fletx"] = """
                include std.dom;
                include std.ui;
                include counter as counter;

                export fun App(): Node {
                    effect { console.log("count " + str(counter.count()) + ", " + str(len(counter.names())) + " names"); }
                    return <p>{counter.count()}</p>;
                }

                export fun start() {
                    document.body.append(App());
                    counter.setCount(0);
                    flush();
                    counter.setCount(3);
                    counter.setCount(3);
                    flush();
                    counter.names().add("a");
                    flush();
                    counter.touchNames();
                    flush();
                }
                """
        }, "[]");

        Assert.Equal("log: count 0, 0 names\nlog: count 3, 0 names\nlog: count 3, 1 names\n", output);
    }

    [Fact]
    public async Task AHoleAmongTextAndElements_KeepsItsPlace()
    {
        string output = await RunApplication(new()
        {
            ["app.fletx"] = """
                include std.dom;

                fun Mark(): Node { return <i>M</i>; }

                export fun App(): Node {
                    const x = "X";
                    const none: String? = null;
                    return <p id="p" title='say "hi" & <go>'>a{x}b<b>c</b>{none}<Mark/>{if (x == "X") "d"}e{for (n in [1, 2]) <u>{n}</u>}f</p>;
                }
                """
        }, """[{"dump": true}]""");

        string paragraph = string.Concat(Lines(output).SkipWhile(line => !line.Contains("<p id=\"p\"", StringComparison.Ordinal))
            .Skip(1).Select(line => line.Trim().Replace(" data-fx=\"\"", "", StringComparison.Ordinal)));
        Assert.Equal("\"a\"\"X\"\"b\"<b>\"c\"<i>\"M\"\"d\"\"e\"<u>\"1\"<u>\"2\"\"f\"", paragraph);
        // (The test DOM writes an attribute's value with " and & escaped only: < needs no escape there.)
        Assert.Contains("title=\"say &quot;hi&quot; &amp; <go>\"", output);
    }

    [Theory]
    [InlineData("state n = 0;\n    const n = 1;", "FLET1931")]
    [InlineData("state n = 0;\n    const f = fun(n: Int): Int { return n; };", "FLET1931")]
    [InlineData("state n = 0;\n    derived d = n + 1;\n    d = 3;", "FLET1932")]
    [InlineData("state n = 0;\n    const f = fun(e: Event) => n = 1;", "FLET1933")]
    [InlineData("state n: Int;", "FLET1934")]
    public void AStateMisused_IsACompileError(string body, string code)
    {
        SyntaxTree tree = SyntaxTree.Parse(
            "include std.dom;\nexport fun App(): Node {\n    " + body + "\n    return <b>x</b>;\n}\n", "a.fletx");
        Assert.Contains(tree.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Fact]
    public void AnEffectLeftOpen_AtTheEndOfTheFile_IsACompileError()
    {
        // (An effect left open inside a function takes the function's closing brace as its own, as any block does:
        // the function is then the one reported open.)
        SyntaxTree tree = SyntaxTree.Parse("include std.dom;\nexport fun App(): Node {\n    effect { console.log(\"x\");\n", "a.fletx");
        Assert.Contains(tree.Diagnostics, diagnostic => diagnostic.Code == "FLET1934");
    }

    [Fact]
    public void StateWords_AreOrdinaryNames_OutsideAFletxFile_AndWhereTheyAreNotAStatement()
    {
        SyntaxTree plain = SyntaxTree.Parse("var state = 1;\nvar effect = state + 1;\nvar store = effect;", "a.flet");
        Assert.Empty(plain.Diagnostics);
        SyntaxTree markup = SyntaxTree.Parse(
            "fun f(state: Int, derived: Int, store: Int, effect: Int): Int {\n    var x = state + derived;\n    x = store;\n    return x + effect;\n}\n",
            "a.fletx");
        Assert.Empty(markup.Diagnostics);
    }

    // ───────────────────────────── variants by the device's form (§2.4) ─────────────────────────────

    private static readonly Dictionary<string, string> BadgeFiles = new()
    {
        ["app.fletx"] = """
            include std.dom;
            import Badge.{Badge, label};

            export fun App(): Node { return <p><Badge text="a" count={2}/> {label()}</p>; }
            """,
        ["Badge.fletx"] = """
            include std.dom;

            export fun label(): String { return "plain"; }

            export fun Badge(text: String, count: Int = 1): Node {
                return <span class="badge wide">{text} ({count})</span>;
            }
            """,
        ["Badge.mobile.fletx"] = """
            include std.dom;

            export fun Badge(text: String, count: Int = 1): Node {
                return <b class="badge small">{text}</b>;
            }
            """
    };

    [Theory]
    [InlineData("", "badge wide")]
    [InlineData("desktop", "badge wide")]
    [InlineData("tablet", "badge wide")]
    [InlineData("mobile", "badge small")]
    public async Task AComponentsVariant_ReplacesIt_OnTheFormThePageSays(string form, string shown)
    {
        string folder = Directory.CreateTempSubdirectory("froglet-fletx-").FullName;
        try
        {
            foreach ((string name, string text) in BadgeFiles)
                File.WriteAllText(Path.Combine(folder, name), text);
            FletWebCompilationResult result = FletWebCompiler.CompileFile(Path.Combine(folder, "app.fletx"));
            Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
            // One build holds both: the page's root says which runs.
            Assert.Equal(3, result.Templates.Count);
            string page = FletPage.Generate("app", "app.fletx", [], result.Templates);
            if (form.Length > 0)
                page = page.Replace("<html>", "<html data-form-factor=\"" + form + "\">", StringComparison.Ordinal);
            string output = await RunPage(folder, page, result.JavaScript!, "[{\"dump\": true}]");
            Assert.Contains("class=\"" + shown + "\"", output);
            Assert.Contains("\"plain\"", output);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("export fun Badge(text: String): Node { return <b>{text}</b>; }")]
    [InlineData("export fun Badge(text: String, count: Float = 1.0): Node { return <b>{text}</b>; }")]
    [InlineData("export fun Badge(label: String, count: Int = 1): Node { return <b>{label}</b>; }")]
    [InlineData("export fun Badge(text: String, count: Int = 1): Element { return <b>{text}</b>; }")]
    [InlineData("export fun Other(text: String): Node { return <b>{text}</b>; }")]
    public void AVariantThatBreaksTheContract_IsACompileError(string declaration)
    {
        string folder = Directory.CreateTempSubdirectory("froglet-fletx-").FullName;
        try
        {
            foreach ((string name, string text) in BadgeFiles)
                File.WriteAllText(Path.Combine(folder, name), text);
            File.WriteAllText(Path.Combine(folder, "Badge.mobile.fletx"), "include std.dom;\n" + declaration + "\n");
            FletWebCompilationResult result = FletWebCompiler.CompileFile(Path.Combine(folder, "app.fletx"));
            Assert.False(result.IsSuccess);
            Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1935");
            Assert.EndsWith("Badge.mobile.fletx", diagnostic.FilePath);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("<svg><set attributeName=\"href\" to=\"x\"/></svg>", "FLET1912")]
    [InlineData("<svg><animate attributeName=\"href\"/></svg>", "FLET1912")]
    [InlineData("<svg><foreignObject><p>x</p></foreignObject></svg>", "FLET1912")]
    [InlineData("<div style=\"background: url(x.png)\">x</div>", "FLET1921")]
    [InlineData("<div style=\"width: expression(alert(1))\">x</div>", "FLET1921")]
    [InlineData("<div style=\"color: r\\65 d\">x</div>", "FLET1921")]
    public void WhatTheHostRefusesToMake_MarkupRefusesToWrite(string markup, string code)
    {
        SyntaxTree tree = SyntaxTree.Parse("include std.dom;\nfun A(): Node {\n    return " + markup + ";\n}\n", "a.fletx");
        Assert.Contains(tree.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Fact]
    public void SvgAndAStyleWithoutAddress_AreTaken()
    {
        SyntaxTree tree = SyntaxTree.Parse(
            "include std.dom;\nfun A(): Node {\n    return <div style=\"width: 10px; color: red\"><svg viewBox=\"0 0 1 1\"><title>t</title><path d=\"M0 0\"/></svg></div>;\n}\n",
            "a.fletx");
        Assert.Empty(tree.Diagnostics);
    }

    // ───────────────────────────── harness ─────────────────────────────

    private static IEnumerable<string> Lines(string output) => output.ReplaceLineEndings("\n").Split('\n');

    /// <summary>Builds the application whose entry is app.fletx, writes its page, runs the steps; what it printed.</summary>
    private static async Task<string> RunApplication(Dictionary<string, string> files, string steps)
    {
        string folder = Directory.CreateTempSubdirectory("froglet-fletx-").FullName;
        try
        {
            foreach ((string name, string text) in files)
                File.WriteAllText(Path.Combine(folder, name), text);
            FletWebCompilationResult result = FletWebCompiler.CompileFile(Path.Combine(folder, "app.fletx"));
            Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
            Assert.True(result.IsApplication);
            Assert.True(result.UsesDom);
            string page = FletPage.Generate("app", "app.fletx", [], result.Templates);
            return WithoutTemplates(await RunPage(folder, page, result.JavaScript!, steps));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>A run's output without the page's templates (<c>&lt;template id="fx-…"&gt;</c> and what they hold): what is shown.</summary>
    private static string WithoutTemplates(string output)
    {
        List<string> kept = [];
        int skipping = -1;
        foreach (string line in output.Split('\n'))
        {
            int indent = line.Length - line.TrimStart().Length;
            if (skipping >= 0)
            {
                if (indent > skipping)
                    continue;
                skipping = -1;
            }
            if (line.TrimStart().StartsWith("<template id=\"fx-", StringComparison.Ordinal))
            {
                skipping = indent;
                continue;
            }
            kept.Add(line);
        }
        return string.Join('\n', kept);
    }

    internal static async Task<string> RunPage(string folder, string page, string javaScript, string steps)
    {
        string pagePath = Path.Combine(folder, "page.html");
        string logicPath = Path.Combine(folder, "logic.mjs");
        string stepsPath = Path.Combine(folder, "steps.json");
        File.WriteAllText(pagePath, page);
        File.WriteAllText(logicPath, javaScript);
        File.WriteAllText(stepsPath, steps);
        (string output, string error, int code) = await RunNode(
            ["--no-warnings", Path.Combine(WEB, "dom", "dom-run.mjs"), pagePath, logicPath, stepsPath]);
        Assert.True(code == 0, output + error);
        return output.ReplaceLineEndings("\n");
    }

    private static async Task<(string Output, string Error, int ExitCode)> RunNode(IEnumerable<string> arguments)
    {
        ProcessStartInfo start = new("node")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        start.Environment.Remove("NODE_OPTIONS");
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Node.js.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException("The .fletx tests require Node.js (node on PATH).", exception);
        }
        using (process)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
            Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            return (await stdout, await stderr, process.ExitCode);
        }
    }
}
