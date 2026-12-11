using Froglet.Extensions;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>The kinds of project <c>frog new</c> and <c>frog init</c> scaffold.</summary>
public enum FrogTemplateKind
{
    /// <summary>A program: an entry file, one reusable module and its test.</summary>
    App,

    /// <summary>A library to publish: <c>&lt;name&gt;.flet</c> exports the API, <c>main.flet</c> tries it out.</summary>
    Lib,

    /// <summary>A text game loop: the rules in their own module, a loop that updates and draws.</summary>
    Game,

    /// <summary>A web site served by the <c>http</c> module.</summary>
    Web,

    /// <summary>
    /// A pack (Docs/DESIGN-PACKS.md): no code, a manifest whose <c>packages { }</c> lists the packages it brings,
    /// filled by <c>frog add</c>. It has nothing to run or test; <c>frog publish</c> refuses it while it brings nothing.
    /// </summary>
    Pack
}

/// <summary>One file of a template: its path relative to the project, its text, and what it is for.</summary>
/// <param name="Path">Relative path with <c>/</c> separators.</param>
/// <param name="Content">The text, with LF line endings and a final newline.</param>
/// <param name="Description">A few words the CLI prints next to the file once the project is created.</param>
public sealed record FrogTemplateFile(string Path, string Content, string Description)
{
    private readonly string _content = WithLfEndings(Content);

    /// <summary>
    /// The text, with LF line endings and a final newline. The templates are raw string literals, which take the
    /// line endings of the source checkout: CRLF on Windows under <c>core.autocrlf</c>. They are turned back into
    /// LF here, so <c>frog new</c> writes the same bytes on every platform.
    /// </summary>
    public string Content
    {
        get => _content;
        init => _content = WithLfEndings(value);
    }

    private static string WithLfEndings(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}

/// <summary>
/// The project templates. Each one with code compiles without a diagnostic, runs with <c>frog run</c> and passes
/// <c>frog test</c> exactly as generated; the pack, which has no code, loads without a diagnostic (asserted by
/// <c>FrogTemplateTests</c>).
/// </summary>
public static class FrogTemplates
{
    /// <summary>Template names as typed after <c>--template</c>, in the order the help lists them.</summary>
    public static IReadOnlyList<string> Names { get; } = ["app", "lib", "game", "web", "pack"];

    public const string GitIgnoreText = "# Installed packages: frog install recreates them from frog.lock.\n.frog/\n";

    public static bool TryParse(string name, out FrogTemplateKind kind)
    {
        switch (name.Trim().ToLowerInvariant())
        {
            case "app" or "application":
                kind = FrogTemplateKind.App;
                return true;
            case "lib" or "library":
                kind = FrogTemplateKind.Lib;
                return true;
            case "game":
                kind = FrogTemplateKind.Game;
                return true;
            case "web" or "site":
                kind = FrogTemplateKind.Web;
                return true;
            case "pack":
                kind = FrogTemplateKind.Pack;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    public static string NameOf(FrogTemplateKind kind) => kind switch
    {
        FrogTemplateKind.Lib => "lib",
        FrogTemplateKind.Game => "game",
        FrogTemplateKind.Web => "web",
        FrogTemplateKind.Pack => "pack",
        _ => "app"
    };

    /// <summary>What each template makes, for the help.</summary>
    public static string Summary(FrogTemplateKind kind) => kind switch
    {
        FrogTemplateKind.Lib => "a library to publish, with a try-out and a test",
        FrogTemplateKind.Game => "a game loop in the terminal, rules kept apart and tested",
        FrogTemplateKind.Web => "a web site served by the http module",
        FrogTemplateKind.Pack => "a pack: no code, packages brought together under one name",
        _ => "a program, a reusable module and its test"
    };

    /// <summary>The files of <paramref name="kind"/> for a package called <paramref name="name"/>.</summary>
    /// <param name="kind">The template.</param>
    /// <param name="name">A valid package name (<see cref="FletPackageMetadata.IsValidName"/>).</param>
    public static IReadOnlyList<FrogTemplateFile> Files(FrogTemplateKind kind, string name)
    {
        if (!FletPackageMetadata.IsValidName(name))
            throw new ArgumentException($"'{name}' is not a valid package name.", nameof(name));

        return kind switch
        {
            FrogTemplateKind.Lib => Library(name),
            FrogTemplateKind.Game => Game(name),
            FrogTemplateKind.Web => Web(name),
            FrogTemplateKind.Pack => Pack(name),
            _ => Application(name)
        };
    }

    /// <summary>
    /// The manifest alone, for <c>frog init</c> in a folder that already holds Froglet code: without a
    /// <c>main.flet</c> to point at, it has no <c>startup</c> line.
    /// </summary>
    public static FrogTemplateFile Manifest(FrogTemplateKind kind, string name, bool startup)
    {
        if (!FletPackageMetadata.IsValidName(name))
            throw new ArgumentException($"'{name}' is not a valid package name.", nameof(name));
        if (kind == FrogTemplateKind.Pack)
            return PackManifest(name, Description(kind), "MIT");
        return Manifest(name, Description(kind), startup && kind != FrogTemplateKind.Lib);
    }

    private static string Description(FrogTemplateKind kind) => kind switch
    {
        FrogTemplateKind.Lib => "A Froglet library",
        FrogTemplateKind.Game => "A Froglet game",
        FrogTemplateKind.Web => "A web site in Froglet",
        FrogTemplateKind.Pack => "A Froglet pack",
        _ => "A Froglet program"
    };

    /// <summary>
    /// A pack's manifest (Docs/DESIGN-PACKS.md §1): the <c>pack</c> header, what describes it, and an empty
    /// <c>packages { }</c> that <c>frog add</c> fills. It has no <c>include</c> or <c>startup</c>: a pack has no code.
    /// </summary>
    /// <param name="name">A valid package name; publishing wants it in full, owner first (<c>frogengine.gamekit</c>).</param>
    /// <param name="description">One sentence.</param>
    /// <param name="license">An SPDX id, or null for no license line (a registry then refuses it).</param>
    public static FrogTemplateFile PackManifest(string name, string description, string? license) => new(
        FletProjectManifest.DefaultFileName,
        $$"""
        // {{FletProjectManifest.DefaultFileName}} — the manifest of the pack '{{name}}' (Docs/PACKAGES.md, "Packs").
        // A pack has no code: it brings packages, which a project that adds it imports by their own names.
        pack {{name}} {
            version     = "0.1.0"
            froglet     = "{{FletLanguageVersion.Current.ToString(2)}}"
            description = {{FletManifestMigration.Quote(description)}}
        {{(license is null ? "" : $"    license     = {FletManifestMigration.Quote(license)}\n")}}
            // What its packages may use, all together: a package that wants more is refused at publish and at
            // install. frog publish --dry-run says the line to write, for example: capabilities net fs

            // The packages it brings, each owner first, added by 'frog add <owner.name>':
            packages { }
        }

        """,
        "the manifest: name, version, the packages it brings");

    // ───────────────────────────── shared pieces ─────────────────────────────

    private static FrogTemplateFile Manifest(string name, string description, bool startup, string grants = "") => new(
        FletProjectManifest.DefaultFileName,
        $$"""
        // {{FletProjectManifest.DefaultFileName}} — the manifest of '{{name}}' (Docs/MANIFEST.md).
        project {{name}} {
            version     = "0.1.0"
            froglet     = "{{FletLanguageVersion.Current.ToString(2)}}"
            description = {{FletManifestMigration.Quote(description)}}
            license     = "MIT"

            // Native modules available in every file.
            include std
        {{(startup ? "\n    // What 'frog run' starts.\n    startup = \"main.flet\"\n" : "")}}{{grants}}
            // Dependencies, added by 'frog add <package>':
            dependencies { }
        }

        """,
        "the manifest: name, version, dependencies");

    private static FrogTemplateFile GitIgnore() => new(".gitignore", GitIgnoreText, "ignores .frog/ (installed packages)");

    /// <summary>
    /// The check every test file of a template ends with. The standard library has no <c>assert</c> yet, so a
    /// test fails the usual way: by throwing.
    /// </summary>
    private const string Expect =
        """
        // Fails when the two values differ: a test fails as soon as it throws.
        fun expect(actual: Any, expected: Any) {
            if (actual != expected) {
                throw "expected '${expected}', got '${actual}'";
            }
        }
        """;

    private static string TestHeader(string module) =>
        $"""
        // The tests of {module}. Run them with: frog test
        // frog test runs every *_test.flet file of the project and, in each one, every function whose
        // name starts with "test". A test passes when it returns without an error.
        """;

    private static FrogTemplateFile Readme(string name, string summary, IEnumerable<(string File, string Text)> files,
        IEnumerable<string> extra)
    {
        List<string> lines =
        [
            $"# {name}",
            "",
            summary,
            "",
            "## Commands",
            "",
            "| Command | What it does |",
            "|---|---|",
            "| `frog run` | compiles and runs the project |",
            "| `frog test` | runs the tests (the `*_test.flet` files) |",
            "| `frog check` | checks that everything compiles, without running anything |",
            "| `frog add <package>` | adds a dependency |",
            "",
            "## Files",
            "",
        ];
        lines.AddRange(files.Select(file => $"- `{file.File}` — {file.Text}"));
        lines.Add($"- `{FletProjectManifest.DefaultFileName}` — the manifest: name, version, modules and dependencies");
        lines.Add("- `.gitignore` — ignores `.frog/`, where `frog install` unpacks packages");
        foreach (string paragraph in extra)
        {
            lines.Add("");
            lines.Add(paragraph);
        }
        lines.Add("");
        return new FrogTemplateFile("README.md", string.Join("\n", lines), "how to use the project");
    }

    // ───────────────────────────── app ─────────────────────────────

    private static IReadOnlyList<FrogTemplateFile> Application(string name) =>
    [
        Manifest(name, Description(FrogTemplateKind.App), startup: true),
        new("main.flet",
            $$"""
            // The entry point of {{name}}. Run it with: frog run
            import greeting.{greet};

            print(greet("world"));

            """,
            "the entry point, started by frog run"),
        new("greeting.flet",
            """
            // A reusable function: main.flet calls it, greeting_test.flet checks it.
            // Whatever is exported can be imported by another file of the project.
            export fun greet(name: String): String {
                return "Hello, ${name}!";
            }

            """,
            "a reusable function"),
        new("greeting_test.flet",
            $$"""
            {{TestHeader("greeting.flet")}}
            import greeting.{greet};

            fun testGreet() {
                expect(greet("frog"), "Hello, frog!");
            }

            {{Expect}}

            """,
            "its test, run by frog test"),
        Readme(name, "A Froglet program created by `frog new`.",
        [
            ("main.flet", "the entry point: what `frog run` starts"),
            ("greeting.flet", "an exported function, used by `main.flet`"),
            ("greeting_test.flet", "its test: `frog test` calls every `test…` function"),
        ], []),
        GitIgnore(),
    ];

    // ───────────────────────────── lib ─────────────────────────────

    private static IReadOnlyList<FrogTemplateFile> Library(string name) => Library(name, FletPackageNaming.ShortName(name));

    // A package's files sit under its short name whatever its owner: ada.weather ships weather.flet (Docs/PACKAGES.md).
    private static IReadOnlyList<FrogTemplateFile> Library(string name, string file) =>
    [
        Manifest(name, Description(FrogTemplateKind.Lib), startup: false),
        new(file + ".flet",
            $$"""
            // The public module of {{name}}: whatever is exported can be used with
            //   import {{name}}.{greet};
            // Sub-modules go in the {{file}}/ folder: {{file}}/tools.flet → import {{name}}.tools.{…}

            export fun greet(name: String): String {
                return "Hello, ${name}!";
            }

            """,
            $"the public module: import {name}.{{greet}}"),
        new("main.flet",
            $$"""
            // A local try-out of the library (frog run). Publishing does not need it.
            import {{name}}.{greet};

            print(greet("frog"));

            """,
            "a local try-out of the library"),
        new(file + "_test.flet",
            $$"""
            {{TestHeader(file + ".flet")}}
            import {{name}}.{greet};

            fun testGreet() {
                expect(greet("frog"), "Hello, frog!");
            }

            {{Expect}}

            """,
            "its tests, run by frog test"),
        Readme(name, "A Froglet library created by `frog new --template lib`.",
        [
            ($"{file}.flet", $"the public module: `import {name}.{{greet}};`"),
            ("main.flet", "a local try-out, started by `frog run`"),
            ($"{file}_test.flet", "the tests: `frog test` calls every `test…` function"),
        ],
        [
            "## Publishing",
            "",
            "`frog publish --dry-run` shows the archive without sending anything; `frog publish` publishes it to the " +
            "configured registry. A published version never changes: raise `version` in the manifest to publish " +
            $"again. Other projects use it with `frog add {name}`.",
        ]),
        GitIgnore(),
    ];

    // ───────────────────────────── pack ─────────────────────────────

    private static IReadOnlyList<FrogTemplateFile> Pack(string name) =>
    [
        PackManifest(name, Description(FrogTemplateKind.Pack), "MIT"),
        new("README.md",
            $$"""
            # {{name}}

            A Froglet pack created by `frog new --kind pack`: no code, a list of packages brought together under one
            name. A project that adds `{{name}}` gets every package it brings, and imports each by its own name
            (`import frogengine.gpu.{Window};`); `import {{name}}` itself is an error (`FLET1748`).

            ## Commands

            | Command | What it does |
            |---|---|
            | `frog add <owner.name>` | brings a package: writes it in `packages { }` |
            | `frog remove <owner.name>` | stops bringing it |
            | `frog update` | moves the packages within their ranges, and says which have moved past them |
            | `frog publish --dry-run` | checks the packages against the registry and shows what publishing would send |

            ## Files

            - `{{FletProjectManifest.DefaultFileName}}` — the manifest: name, version, `capabilities`, `packages { }`
            - `.gitignore` — ignores `.frog/`, where `frog install` unpacks packages

            ## Publishing

            A pack is published once it brings at least one package, each written in full, owner first, published
            and not yanked. Its `capabilities` line bounds what its packages may use together: `frog publish` and the
            registry refuse a package that wants more, and so does `frog install` when a new version of one does.

            """,
            "how to fill the pack and publish it"),
        GitIgnore(),
    ];

    // ───────────────────────────── game ─────────────────────────────

    private static IReadOnlyList<FrogTemplateFile> Game(string name) =>
    [
        Manifest(name, Description(FrogTemplateKind.Game), startup: true),
        new("main.flet",
            $$"""
            // The game loop of {{name}}: update the state, then draw it, one frame after the other.
            // Run it with: frog run
            import game.{Frog, step, eat, draw};

            const Int width = 16;
            var frog = Frog(position: 0, direction: 1);
            List<Int> flies = [3, 8, 13];
            var score = 0;

            for (frame in 0..16) {
                frog = step(frog, width);
                score += eat(flies, frog.position);
                print("${draw(frog, flies, width)}   score ${score}");
            }

            if (flies.length == 0) {
                print("Well done: the frog ate every fly!");
            } else {
                print("${flies.length} flies left.");
            }

            """,
            "the game loop, started by frog run"),
        new("game.flet",
            """
            // The rules of the game, with no drawing and no clock: each function is checked on its own (game_test.flet).

            // The frog moves one cell per frame and turns back at the edges of the pond.
            export record Frog { position: Int, direction: Int }

            export fun step(frog: Frog, width: Int): Frog {
                Int direction = frog.direction;
                Int next = frog.position + direction;
                if (next < 0 || next >= width) {
                    direction = -direction;
                    next = frog.position + direction;
                }
                return Frog(position: next, direction: direction);
            }

            // A fly under the frog is eaten: it leaves the list and scores one point.
            export fun eat(flies: List<Int>, position: Int): Int {
                Int index = flies.indexOf(position);
                if (index < 0) {
                    return 0;
                }
                flies.removeAt(index);
                return 1;
            }

            // One frame of the game on one line: "@" is the frog, "*" a fly, "~" the water.
            export fun draw(frog: Frog, flies: List<Int>, width: Int): String {
                String line = "";
                for (x in 0..width) {
                    if (x == frog.position) {
                        line += "@";
                    } else if (flies.contains(x)) {
                        line += "*";
                    } else {
                        line += "~";
                    }
                }
                return line;
            }

            """,
            "the rules: moving, flies, drawing"),
        new("game_test.flet",
            $$"""
            {{TestHeader("game.flet")}}
            import game.{Frog, step, eat, draw};

            fun testStepsForward() {
                expect(step(Frog(position: 0, direction: 1), 4).position, 1);
            }

            fun testTurnsBackAtTheEdge() {
                Frog frog = step(Frog(position: 3, direction: 1), 4);
                expect(frog.position, 2);
                expect(frog.direction, -1);
            }

            fun testEatsAFly() {
                List<Int> flies = [2, 5];
                expect(eat(flies, 5), 1);
                expect(flies.length, 1);
                expect(eat(flies, 4), 0);
            }

            fun testDraws() {
                expect(draw(Frog(position: 1, direction: 1), [3], 5), "~@~*~");
            }

            {{Expect}}

            """,
            "the tests of the rules, run by frog test"),
        Readme(name, "A Froglet game created by `frog new --template game`: a frog crosses the pond and eats " +
                     "the flies, one line of text per frame.",
        [
            ("main.flet", "the game loop: update, then draw, frame after frame"),
            ("game.flet", "the rules, with no drawing: easy to test"),
            ("game_test.flet", "the tests of the rules: `frog test` calls every `test…` function"),
        ],
        [
            "Keeping the rules in `game.flet`, away from the drawing, lets you test them without playing, and " +
            "change the rendering later (text today, FrogEngine tomorrow) without touching them.",
        ]),
        GitIgnore(),
    ];

    // ───────────────────────────── web ─────────────────────────────

    private static IReadOnlyList<FrogTemplateFile> Web(string name) =>
    [
        Manifest(name, Description(FrogTemplateKind.Web), startup: true,
            grants: "\n    // What the program may reach when it runs; frog refuses the rest (FLET3006).\n    capability net \"localhost:8080\"\n"),
        new("main.flet",
            $$"""
            // The web server of {{name}}. Run it with: frog run   then open http://127.0.0.1:8080
            // Ctrl+C stops it; frog run --port 9000 picks another port.
            include http;
            import pages.{home, hello};

            // A route is a function that receives the request and fills in the response.
            fun homePage(request: HttpRequest, response: HttpResponse) {
                response.html(home());
            }

            fun helloPage(request: HttpRequest, response: HttpResponse) {
                response.html(hello(str(request.params.get("name", ""))));
            }

            fun health(request: HttpRequest, response: HttpResponse) {
                response.json({ status: "ok" });
            }

            HttpServer server = HttpServer();
            server.get("/", homePage);
            server.get("/hello/{name}", helloPage);
            server.get("/api/health", health);
            server.listen(8080);
            print("The site is up: ${server.url}");

            """,
            "the server and its routes, started by frog run"),
        new("pages.flet",
            """
            // The pages of the site, with no network: each function returns HTML, easy to check (pages_test.flet).
            include http;

            export fun home(): String {
                String body = "<h1>Hello from Froglet</h1>";
                body += "<p>Try <a href=\"/hello/frog\">/hello/frog</a>";
                body += " or the API: <a href=\"/api/health\">/api/health</a>.</p>";
                return page("Home", body);
            }

            // The name comes from the address: escapeHtml keeps it from injecting HTML into the page.
            export fun hello(name: String): String {
                return page("Hello", "<h1>Hello, ${escapeHtml(name)}!</h1><p><a href=\"/\">Back</a></p>");
            }

            export fun page(title: String, body: String): String {
                String html = "<!doctype html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n";
                html += "<title>${title}</title>\n</head>\n<body>\n";
                html += body;
                html += "\n</body>\n</html>\n";
                return html;
            }

            """,
            "the pages, with no network"),
        new("pages_test.flet",
            $$"""
            {{TestHeader("pages.flet")}}
            import pages.{home, hello};

            fun testHome() {
                expect(home().contains("Hello from Froglet"), true);
            }

            fun testHelloEscapesTheName() {
                expect(hello("<b>Ada</b>").contains("Hello, &lt;b&gt;Ada&lt;/b&gt;!"), true);
            }

            {{Expect}}

            """,
            "the tests of the pages, run by frog test"),
        Readme(name, "A Froglet web site created by `frog new --template web`, served by the `http` module.",
        [
            ("main.flet", "the server: one function per route, then `listen(8080)`"),
            ("pages.flet", "the HTML of the pages, with no network: easy to test"),
            ("pages_test.flet", "the tests of the pages: `frog test` calls every `test…` function"),
        ],
        [
            "## Trying it",
            "",
            "`frog run` serves the site on http://127.0.0.1:8080 until Ctrl+C (`frog run --port 9000` for another " +
            "port), then:",
            "",
            "```bash\ncurl http://127.0.0.1:8080/hello/frog\ncurl http://127.0.0.1:8080/api/health\n```",
        ]),
        GitIgnore(),
    ];
}
