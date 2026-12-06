using System.Text;
using Froglet.Diagnostics;
using Froglet.ProjectSystem;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The manifest's reader and converter pinned case by case (Docs/MANIFEST.md): for each text, the tree the parser
/// builds and every diagnostic it reports (code, position, span, message), the entries the block lowers to, what a
/// host provider receives, the line format's conversion and what both texts say. The expected rendering is
/// <c>ManifestGolden.expected.txt</c> beside this file; set <c>FROGLET_UPDATE_GOLDEN=1</c> to write it again, then
/// read the difference before committing it.
/// </summary>
public sealed class ManifestGoldenTests
{
    private const string LegacyName = "froglet.fletproj";

    /// <summary>Texts given to <see cref="FletManifestSyntax.IsBlock"/> only.</summary>
    private static readonly string[] BlockDetection =
    [
        "", "project", "project ", "project\t", "project{", "project\r", "project\n", "project//", "projects", "project-x",
        "projectx {", " project x {", "﻿project x {", "\fproject x {", "# c\nproject x {", "// c\nproject x {",
        "/* c */project x {", "/* never closed project x {", "/", "/x\nproject x {", "#", "# only a comment",
        "// only", "/*", "/**/", "include std", "name project", "\r\n\r\nproject {", "Project x {",
    ];

    /// <summary>Project blocks: parsed, lowered, and read as a manifest.</summary>
    private static readonly (string Name, string Text)[] Blocks =
    [
        ("minimal", "project app {\n}\n"),
        ("project in comments", "// project file\n/* the projector */ project ecs {\n}\n"),
        ("anonymous", "project {\n    include std\n}\n"),
        ("every key", """
            // the decided example
            project ecs {
                version     = "0.1.0"
                froglet     = "0.1"
                description = "An entity-component-system in pure Froglet"
                license     = "MIT"
                repository  = "https://example.org/ecs"
                registry    = "https://registry.example.org"
                edition     = strict
                authors     = ["Ada Lovelace", "Grace Hopper"]
                keywords    = ["ecs", "game"]
                extensions  = ["ext/units"]
                include std, core
                capabilities net, fs
                platforms desktop, mobile
                features { core.ecs = [runtime, native], core.flags = [] }
                dependencies {
                    json = "^1.2.0"
                    gitlib = "git+https://example.org/lib.git@v1.0.0"
                }
                upstream { url = "https://example.org/up", version = "3.46.0" }
                blackbox { enabled = true, hitch = 50 }
                native m, kernel32
                native lib {
                    osx-arm64 = "native/libx.dylib"
                    win-x64 { url = "https://example.org/x.dll", sha256 = "abababababababababababababababababababababababababababababababab" }
                    linux-x64 { url = "https://example.org/x.so", sha256 = "sha256:cdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcd" }
                }
                native src { source = "csrc", files = ["a.c", "b.cpp"], defines = ["X=1", "Y"] }
                native rs { cargo = "rust" }
                app { id = "dev.x.y", orientation = [portrait, landscape] }
                ios { min-os = "26.0", devices = [phone, tablet] }
                capability camera "Why the app uses it."
            }
            """),
        ("startup file", "project app {\n    startup = \"main.flet\"\n}\n"),
        ("startup function", "project app {\n    startup { file = \"s.flet\", function = main }\n}\n"),
        ("startup event", "project app {\n    startup { file = \"s.flet\", event = app.ready }\n}\n"),
        ("blackbox off", "project app {\n    blackbox { enabled = false }\n}\n"),
        ("blackbox empty", "project app {\n    blackbox { }\n}\n"),
        ("blackbox hitch only", "project app {\n    blackbox { hitch = 12.5 }\n}\n"),
        ("separators", "project app { version = \"1.0.0\"; include std, core; license = \"MIT\" }\n"),
        ("crlf and comments", "// head\r\nproject app { // after the brace\r\n    /* inner */ include std\r\n}\r\n// tail\r\n"),
        ("quoted key", "project app {\n    \"version\" = \"1.0.0\"\n}\n"),
        ("quoted name", "project \"app\" {\n}\n"),
        ("no brace", "project app\ninclude std\n"),
        ("no brace after keyword", "project\n"),
        ("not a project", "package app {\n}\n"),
        ("only comments", "// nothing here\n"),
        ("every kind of comment", "﻿// a new block\n/* not written\n   yet */\n# old style\n\n"),
        ("unclosed comment", "/* never closed\ninclude std\n"),
        ("unclosed", "project app {\n    include std\n"),
        ("unclosed inner", "project app {\n    dependencies {\n        json = \"^1.0.0\"\n"),
        ("text after close", "project app {\n}\ninclude std\n"),
        ("hash comment", "project app {\n    # old comment\n    include std\n}\n"),
        ("two entries on a line", "project app {\n    include std include core\n}\n"),
        ("key not a word", "project app {\n    = \"x\"\n    [ ]\n}\n"),
        ("words then equals", "project app {\n    include std = core\n}\n"),
        ("value missing", "project app {\n    version =\n    license = }\n"),
        ("value at end of file", "project app {\n    version ="),
        ("block after equals", "project app {\n    dependencies = { json = \"1\" }\n}\n"),
        ("interpolation", "project app {\n    version = \"${x}\"\n    include \"${y}\"\n}\n"),
        ("bad value", "project app {\n    version = +\n    include std *\n}\n"),
        ("numbers", "project app {\n    froglet = 0.1\n    blackbox { hitch = -5 }\n    keywords = [1, -2, 3ms]\n}\n"),
        ("minus alone", "project app {\n    blackbox { hitch = - 5 }\n    include std -\n}\n"),
        ("dotted version", "project app {\n    version = 1.2.0\n    dependencies { json = 1.2.0-beta+7 }\n}\n"),
        ("negative dotted", "project app {\n    version = -1.2.3\n}\n"),
        ("names", "project app {\n    platforms osx-arm64, core.ecs, _ipp._tcp, a-1, b.2\n    include a- b. c-.d\n}\n"),
        ("name ends at space", "project app {\n    include a - b, c . d\n}\n"),
        ("keywords as names", "project app {\n    include if, while, true\n    edition = class\n}\n"),
        ("lists", "project app {\n    keywords = [\n        \"a\",\n        \"b\"\n    ]\n    authors = []\n    extensions = [\"x\",]\n}\n"),
        ("list errors", "project app {\n    keywords = [\"a\" \"b\"]\n    authors = [\"a\"\n}\n"),
        ("list unclosed at end", "project app {\n    keywords = [\"a\","),
        ("nested lists", "project app {\n    keywords = [[\"a\"]]\n    authors = [\"a\", [\"b\"]]\n}\n"),
        ("booleans", "project app {\n    blackbox { enabled = true, hitch = 5 }\n    version = false\n}\n"),
        ("recovery", "project app {\n    include std ) core\n    keywords = [\"a\" ] ]\n    version = \"1\" { x }\n    license = \"MIT\"\n}\n"),
        ("recovery brackets", "project app {\n    include ( [ a, b ] ; c ) d\n    license = \"MIT\"\n}\n"),
        ("top-level string key", "project app {\n    \"include\" std\n}\n"),
        ("line keywords", "project app {\n    name app\n    author = \"A\"\n    dependency json 1.0.0\n    feature core.ecs runtime\n    package ext/units\n}\n"),
        ("line keywords, quoted", "project app {\n    dependency json \"1.0.0\"\n    package \"ext/units\"\n}\n"),
        ("wrong shapes", """
            project app {
                version "1.0.0"
                version { x = 1 }
                version = 1
                version = [x]
                edition = "strict"
                edition = [strict]
                edition
                authors = "A"
                authors = [A, "B"]
                keywords = "k"
                extensions = [x]
                include = std
                include { std }
                include
                capabilities = [net]
                platforms { desktop }
                capability = camera
            }
            """),
        ("wrong blocks", """
            project app {
                features = [x]
                features core { }
                features { core.ecs runtime }
                features { core.ecs = runtime }
                features { core.ecs = ["runtime"] }
                dependencies = "x"
                dependencies { json "1" }
                dependencies { json = 1 }
                dependencies { json = [x] }
                dependencies { json { } }
                app = "x"
                app x { id = "a" }
                app { id }
                app { id { } }
                ios { min-os = 26 }
            }
            """),
        ("wrong natives", """
            project app {
                native
                native = m
                native "m"
                native m n { }
                native lib { osx-arm64 = 5 }
                native lib { osx-arm64 }
                native lib { win-x64 { url = "u" } }
                native lib { win-x64 { sha256 = "h" } }
                native lib { win-x64 { url = "u", sha256 = "h", extra = "e" } }
                native lib { win-x64 { url = 1, sha256 = "h" } }
                native lib { win-x64 x { url = "u", sha256 = "h" } }
                native lib { files = ["a.c"] }
                native lib { defines = ["X"] }
                native lib { source = 1 }
                native lib { source = "d", files = "a.c" }
                native lib { cargo = 1 }
                native lib { win-x64 = ["a"] }
            }
            """),
        ("wrong startup and upstream", """
            project app {
                startup = 5
                startup main.flet
                startup x { file = "a" }
                startup { }
                startup { file = "a", function = main, event = e }
                startup { file = "a", main = x }
                startup { file = 1, function = main }
                startup { function = main }
                startup { file { } }
                upstream = "u"
                upstream { url = "u" }
                upstream { version = "1" }
                upstream { url = "u", version = "1", extra = "e" }
                upstream { url = 1, version = "1" }
                upstream { url { } }
            }
            """),
        ("wrong blackbox", """
            project app {
                blackbox = on
                blackbox on
                blackbox { enabled = maybe }
                blackbox { enabled = "true" }
                blackbox { hitch = fast }
                blackbox { other = 1 }
                blackbox { enabled }
                blackbox x { }
            }
            """),
        ("unknown keys", "project app {\n    colour = \"red\"\n    frobnicate x\n    gadget { a = 1 }\n}\n"),
        ("host word", "project app {\n    web route \"/\" index\n    web { target = x, port = 8080, hosts = [a, \"b\"] }\n}\n"),
        ("forbid", "project ecs {\n    version = \"0.1.0\"\n    forbid net, process\n}\n"),
        ("settings lists", "project app {\n    platforms ios, android\n    app { id = \"dev.x.y\", scheme = [a, b] }\n    android { min-sdk = 26 }\n}\n"),
        ("nested list in settings", "project app {\n    platforms ios\n    app { scheme = [a, [b]] }\n    features { core.ecs = [[runtime]] }\n}\n"),
        ("quoted name without brace", "project \"app\"\n"),
        ("dotted dependency","project app {\n    dependencies { frogengine.gpu = \"^0.3\" }\n}\n"),
        ("capability option", "project app {\n    capability camera \"Why.\" front\n}\n"),
    ];

    /// <summary>Line-format manifests: converted, and what they say before and after.</summary>
    private static readonly (string Name, string Text)[] Lines =
    [
        ("empty", ""),
        ("byte order mark only", "﻿"),
        ("byte order mark", "﻿name app\ninclude std\nplatforms ios\ncapability camera \"Why.\"\n"),
        ("byte order mark before a platform line", "﻿platforms ios\n"),
        ("comments only", "# just a comment\n\n# another\n"),
        ("blank lines only", "\n\n"),
        ("name only", "name app\n"),
        ("name not first", "# header\ninclude std\nname app # the name\nversion 1.0.0\n"),
        ("name without value", "name\ninclude std\n"),
        ("every directive", """
            # The ecs package.
            name ecs
            version 0.1.0 # semver
            froglet 0.1
            description An entity-component-system "in" pure Froglet
            license MIT
            repository https://example.org/ecs
            registry https://registry.example.org
            edition strict
            keywords ecs game
            author Ada Lovelace
            author Grace Hopper
            include std
            include core
            capabilities net fs
            platforms desktop mobile
            feature core.ecs runtime native
            feature core.flags
            package ext/units
            package ext/time
            dependency json ^1.2.0
            dependency gitlib git+https://example.org/lib.git@v1.0.0
            upstream https://example.org/up 3.46.0
            blackbox on hitch 50ms
            native m
            native "kernel32"
            native lib osx-arm64 native/libx.dylib
            native lib win-x64 https://example.org/x.dll sha256:abababababababababababababababababababababababababababababababab
            native src source csrc a.c b.cpp -DX=1 -DY
            native rs cargo rust
            app id dev.x.y
            app orientation portrait
            ios min-os 26.0
            capability camera "Why the app uses it."
            startup main.flet root
            """),
        ("crlf", "name app\r\nversion 1.0.0\r\ninclude std\r\n"),
        ("no final newline", "name app\nversion 1.0.0"),
        ("semicolons", "name app;\nversion 1.0.0 ;\ninclude std;\n"),
        ("groups with comments", """
            dependency json ^1.2.0 # the parser

            # between
            dependency text ^0.1.0
            author Ada # first
            author Grace
            package ext/a # comment
            package ext/b
            """),
        ("groups split", "dependency json ^1.0.0\ninclude std\ndependency text ^0.1.0\nauthor A\ninclude core\nauthor B\n"),
        ("group split by name", "dependency json ^1.0.0\nname app\ndependency text ^0.1.0\n"),
        ("single members", "author Ada Lovelace\npackage ext/units\nfeature core.ecs\ndependency json ^1.0.0\n"),
        ("single member with comment", "author Ada # a comment\ndependency json ^1.0.0 # the parser\n"),
        ("feature with comment", "feature core.ecs runtime # why\n"),
        ("startups", "startup s.flet function main\n"),
        ("startup event", "startup s.flet event app.ready\n"),
        ("blackbox variants", "blackbox off\n"),
        ("blackbox hitch", "blackbox on hitch 12.5\n"),
        ("blackbox hitch unit", "blackbox on hitch 7ms\n"),
        ("blackbox hitch word", "blackbox on hitch soon\n"),
        ("blackbox ignored", "blackbox sideways\n"),
        ("natives one library", "native lib osx-arm64 native/libx.dylib\nnative lib linux-x64 native/libx.so\n"),
        ("native download", "native lib win-x64 https://example.org/x.dll cdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcd\n"),
        ("native source only", "native src source csrc\n"),
        ("native defines only", "native src source csrc -DX\n"),
        ("native quoted path", "native \"lib/libx.so\"\n"),
        ("native spaced path", "native \"lib/my lib.so\"\n"),
        ("settings", "platforms ios android\napp id dev.x.y\napp orientation portrait\napp scheme a\nandroid target-sdk 34\nios devices phone tablet\n"),
        ("settings unknown", "platforms android\nandroid min-sdk 26\n"),
        ("settings quoted", "platforms ios\napp title \"My App\"\napp id dev.x.y\n"),
        ("odd names", "name my_app2\ninclude true\ninclude false\nfeature core.ecs runtime\nedition strict\n"),
        ("invalid names", "name my-app.v2\ndependency 9lives ^1.0.0\nfeature core.ecs Run-time\n"),
        ("quoting", "description a \\ b \" c\ttab ${x} $y\nlicense \"MIT\"\n"),
        ("keywords quoted", "keywords a \"b c\" d\\e\n"),
        ("capability words", "platforms ios\ncapability camera \"Why \\\"quoted\\\".\"\ncapability location \"Why.\"\n"),
        ("host word", "web route / index\nweb port 8080\n"),
        ("host word quotes", "web title \"a b\" 12 x-y \"\"\n"),
        ("comment after directive", "include std # the standard library\n"),
        ("comment in group at end", "dependency json ^1.0.0\n# trailing\n"),
        ("invalid", "version not-a-version\n"),
        ("invalid unknown", "frobnicate\n"),
        ("upstream", "upstream https://example.org/up 3.46.0 # pinned\n"),
        ("native m only", "native m\nnative kernel32\n"),
        ("aligned keys", "name app\nversion 1.0.0\nlicense MIT\n# break\ndescription d\n"),
    ];

    private static string Escape(string text)
    {
        StringBuilder escaped = new();
        foreach (char character in text)
        {
            escaped.Append(character switch
            {
                '\r' => "\\r",
                '\n' => "\\n",
                '\t' => "\\t",
                '\f' => "\\f",
                '﻿' => "\\uFEFF",
                '\\' => "\\\\",
                _ => character.ToString(),
            });
        }
        return escaped.ToString();
    }

    private static string Span(TextSpan span) => $"@{span.Start}+{span.Length}";

    private static void Diagnostics(StringBuilder output, string indent, string text, IEnumerable<Diagnostic> diagnostics)
    {
        foreach (Diagnostic diagnostic in diagnostics)
        {
            string underlined = diagnostic.Span.Start >= 0 && diagnostic.Span.End <= text.Length
                ? Escape(text.Substring(diagnostic.Span.Start, diagnostic.Span.Length))
                : "?";
            output.Append(indent)
                .Append($"{diagnostic.Severity} {diagnostic.Code} {diagnostic.Position.Line}:{diagnostic.Position.Column} ")
                .Append($"{Span(diagnostic.Span)} «{underlined}» {Escape(diagnostic.Message)}");
            if (diagnostic.Help is { } help)
                output.Append($" help: {Escape(help)}");
            output.Append('\n');
        }
    }

    private static string Value(FletManifestValue value) => value.Kind == FletManifestValueKind.List
        ? $"[{string.Join(", ", value.Items.Select(Value))}]{Span(value.Span)}"
        : $"{value.Kind}:{Escape(value.Text)}{Span(value.Span)}";

    private static void Entries(StringBuilder output, string indent, IEnumerable<FletManifestEntrySyntax> entries)
    {
        foreach (FletManifestEntrySyntax entry in entries)
        {
            output.Append(indent).Append($"{entry.Shape} {Value(entry.Key)}");
            if (entry.Arguments.Count > 0)
                output.Append(" args ").Append(string.Join(" ", entry.Arguments.Select(Value)));
            if (entry.Value is { } value)
                output.Append(" = ").Append(Value(value));
            if (entry.OpenBrace is { } open)
                output.Append($" open{Span(open)} close{(entry.CloseBrace is { } close ? Span(close) : "-")}");
            output.Append($" span{Span(entry.Span)}\n");
            Entries(output, indent + "  ", entry.Entries);
        }
    }

    private static string Words(IEnumerable<FletManifestWord> words) =>
        string.Join(" ", words.Select(word => $"{(word.Quoted ? "q" : "")}'{Escape(word.Text)}'{Span(word.Span)}"));

    /// <summary>Records what a host word receives.</summary>
    private sealed class Host(string keyword) : IFletManifestDirectiveProvider
    {
        public List<FletManifestDirective> Directives { get; } = [];

        public string Keyword { get; } = keyword;

        public FletManifestDirectiveResult Parse(FletManifestDirectiveContext context, IReadOnlyList<FletManifestDirective> directives)
        {
            Directives.AddRange(directives);
            return new FletManifestDirectiveResult(null);
        }
    }

    private static void Read(StringBuilder output, string text)
    {
        Host host = new("web");
        FletProjectManifestResult result = FletProjectManifest.Parse(text, FletProjectManifest.DefaultFileName, [host]);
        output.Append($"  read: {(result.IsSuccess ? "ok" : "refused")} as {result.Format}\n");
        Diagnostics(output, "    ", text, result.Diagnostics);
        foreach (FletManifestDirective directive in host.Directives)
        {
            output.Append($"    host line {directive.Line} {Span(directive.Span)}: ")
                .Append(string.Join(" ", directive.Tokens.Select(token => $"'{Escape(token.Text)}'{Span(token.Span)}")))
                .Append('\n');
        }
        if (result.Manifest is { } manifest)
        {
            foreach (string line in FletManifestMigration.Fingerprint(manifest).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                output.Append("    ").Append(Escape(line)).Append('\n');
            // What the project forbids is not part of the migration's fingerprint; shown only when there is some.
            if (manifest.Forbids.Entries.Count > 0)
            {
                output.Append("    forbids: ")
                    .Append(string.Join(", ", manifest.Forbids.Entries.Select(forbid => $"{forbid.Kind} {Escape(forbid.Name)} line {forbid.Line}")))
                    .Append('\n');
            }
        }
    }

    private static void Legacy(StringBuilder output, string text)
    {
        foreach (string path in new[] { FletProjectManifest.DefaultFileName, LegacyName, Path.Combine("dir", LegacyName) })
        {
            Diagnostic? warning = FletManifestMigration.LegacyWarning(text, path);
            output.Append($"  legacy {path.Replace('\\', '/')}: ");
            if (warning is null)
            {
                output.Append("none\n");
                continue;
            }
            output.Append('\n');
            Diagnostics(output, "    ", text, [warning]);
            if (warning.FilePath != path)
                output.Append($"    file path {warning.FilePath}\n");
        }
    }

    private static string RenderBlock(string name, string text)
    {
        StringBuilder output = new();
        output.Append($"### block: {name}\n  text: {Escape(text)}\n  isBlock: {FletManifestSyntax.IsBlock(text)}\n");
        SourceText source = SourceText.From(text, FletProjectManifest.DefaultFileName);
        DiagnosticBag syntax = new();
        FletManifestDocument? document = FletManifestSyntax.Parse(source, syntax);
        output.Append("  syntax:\n");
        Diagnostics(output, "    ", text, syntax);
        if (document is null)
        {
            output.Append("    no document\n");
        }
        else
        {
            output.Append($"    project{Span(document.ProjectKeyword)} name {(document.Name is { } projectName ? Value(projectName) : "-")}")
                .Append($" open{Span(document.OpenBrace)} close{(document.CloseBrace is { } close ? Span(close) : "-")}\n");
            Entries(output, "    ", document.Entries);

            DiagnosticBag lowering = new();
            IReadOnlyList<FletManifestEntry> entries = FletManifestLowering.Lower(document, lowering);
            output.Append("  lowering:\n");
            foreach (FletManifestEntry entry in entries)
            {
                output.Append($"    {Words(entry.Words)} rest '{Escape(entry.Rest)}' span{Span(entry.Span)} line {entry.Line}")
                    .Append(entry.FromBlock ? " block\n" : " line\n");
            }
            Diagnostics(output, "    ", text, lowering);
        }
        Read(output, text);
        Legacy(output, text);
        FletManifestMigrationResult migration = FletManifestMigration.Migrate(text);
        output.Append($"  migrate: changed {migration.Changed}, same text {migration.Text == text}, ")
            .Append($"{migration.Diagnostics.Count} diagnostics, error {migration.Error ?? "-"}\n");
        return output.ToString();
    }

    private static string RenderLines(string name, string text)
    {
        StringBuilder output = new();
        output.Append($"### lines: {name}\n  text: {Escape(text)}\n  isBlock: {FletManifestSyntax.IsBlock(text)}\n");
        Read(output, text);
        Legacy(output, text);
        FletManifestMigrationResult migration = FletManifestMigration.Migrate(text, LegacyName);
        output.Append($"  migrate: success {migration.IsSuccess}, changed {migration.Changed}, error ")
            .Append(Escape(migration.Error ?? "-")).Append('\n');
        Diagnostics(output, "    ", text, migration.Diagnostics);
        if (migration.Text is { } converted)
        {
            foreach (string line in converted.Split('\n'))
                output.Append("    | ").Append(Escape(line)).Append('\n');
            FletManifestMigrationResult again = FletManifestMigration.Migrate(converted, LegacyName);
            output.Append($"  again: changed {again.Changed}, same {again.Text == converted}\n");
            Read(output, converted);
        }
        return output.ToString();
    }

    /// <summary>The limits, each at its bound and one past it; only the diagnostics are rendered.</summary>
    private static string RenderLimits()
    {
        StringBuilder output = new();
        void Case(string name, string text)
        {
            DiagnosticBag bag = new();
            FletManifestDocument? document = FletManifestSyntax.Parse(SourceText.From(text, FletProjectManifest.DefaultFileName), bag);
            output.Append($"### limit: {name}\n  length {text.Length}, document {(document is null ? "none" : $"{document.Entries.Count} entries")}\n");
            if (document is not null)
            {
                FletManifestEntrySyntax? first = document.Entries.FirstOrDefault();
                if (first is not null)
                {
                    output.Append($"  first {first.Shape} {first.Key.Text} args {first.Arguments.Count} value ")
                        .Append(first.Value is { } value ? $"{value.Kind} {value.Items.Count} items, {value.Text.Length} chars" : "-")
                        .Append('\n');
                }
            }
            foreach (Diagnostic diagnostic in bag)
                output.Append($"  {diagnostic.Code} {Span(diagnostic.Span)} {diagnostic.Message}\n");
        }

        string EntryText(int count) => "project app {\n" + string.Concat(Enumerable.Repeat("include std\n", count)) + "}\n";
        Case("entries at the bound", EntryText(FletManifestSyntax.MaxEntries));
        Case("entries past the bound", EntryText(FletManifestSyntax.MaxEntries + 2));

        string WordText(int count) => "project app {\n    include" + string.Concat(Enumerable.Repeat(" a", count)) + "\n}\n";
        Case("words at the bound", WordText(FletManifestSyntax.MaxListItems));
        Case("words past the bound", WordText(FletManifestSyntax.MaxListItems + 2));

        string ListText(int count) => "project app {\n    keywords = [" + string.Join(", ", Enumerable.Repeat("\"k\"", count)) + "]\n}\n";
        Case("list at the bound", ListText(FletManifestSyntax.MaxListItems));
        Case("list past the bound", ListText(FletManifestSyntax.MaxListItems + 2));

        string StringText(int count) => "project app {\n    description = \"" + new string('d', count) + "\"\n}\n";
        Case("string at the bound", StringText(FletManifestSyntax.MaxStringLength));
        Case("string past the bound", StringText(FletManifestSyntax.MaxStringLength + 1));
        Case("two strings past the bound", "project app {\n    description = \"" + new string('d', FletManifestSyntax.MaxStringLength + 1) +
            "\"\n    license = \"" + new string('l', FletManifestSyntax.MaxStringLength + 1) + "\"\n}\n");

        string Blocks(int depth) => "project app {\n" + string.Concat(Enumerable.Repeat("a {\n", depth)) +
            "x = 1\n" + string.Concat(Enumerable.Repeat("}\n", depth)) + "include std\n}\n";
        Case("blocks at the bound", Blocks(FletManifestSyntax.MaxDepth - 1));
        Case("blocks past the bound", Blocks(FletManifestSyntax.MaxDepth));
        Case("blocks far past the bound", Blocks(FletManifestSyntax.MaxDepth + 3));

        string Lists(int depth) => "project app {\n    k = " + new string('[', depth) + new string(']', depth) + "\n}\n";
        Case("lists at the bound", Lists(FletManifestSyntax.MaxDepth - 1));
        Case("lists past the bound", Lists(FletManifestSyntax.MaxDepth));

        string Padded(int length)
        {
            const string head = "project app {\n}\n";
            return head + new string(' ', length - head.Length);
        }
        Case("text at the bound", Padded(FletManifestSyntax.MaxTextLength));
        Case("text past the bound", Padded(FletManifestSyntax.MaxTextLength + 1));
        return output.ToString();
    }

    private static string Render()
    {
        StringBuilder output = new();
        output.Append("### isBlock\n");
        foreach (string text in BlockDetection)
            output.Append($"  {FletManifestSyntax.IsBlock(text),-5} {Escape(text)}\n");
        foreach ((string name, string text) in Blocks)
            output.Append(RenderBlock(name, text));
        foreach ((string name, string text) in Lines)
            output.Append(RenderLines(name, text));
        output.Append(RenderLimits());
        return output.ToString();
    }

    private static string ExpectedPath()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Froglet.sln")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return Path.Combine(root, "Tests", "Froglet.Tests", "ManifestGolden.expected.txt");
    }

    [Fact]
    public void EveryCaseReadsAsPinned()
    {
        string actual = Render();
        string path = ExpectedPath();
        if (Environment.GetEnvironmentVariable("FROGLET_UPDATE_GOLDEN") == "1")
            File.WriteAllText(path, actual);
        string expected = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);

        // Case by case, so that a failure names the case rather than a line of a long file.
        string[] Split(string text) => text.Split("\n### ");
        string[] expectedCases = Split(expected);
        string[] actualCases = Split(actual);
        for (int index = 0; index < Math.Min(expectedCases.Length, actualCases.Length); index++)
            Assert.Equal(expectedCases[index], actualCases[index]);
        Assert.Equal(expectedCases.Length, actualCases.Length);
    }

    [Fact]
    public void TheArgumentsAreChecked()
    {
        Assert.Throws<ArgumentNullException>(() => FletManifestSyntax.IsBlock(null!));
        Assert.Throws<ArgumentNullException>(() => FletManifestSyntax.Parse(null!, new DiagnosticBag()));
        Assert.Throws<ArgumentNullException>(() => FletManifestSyntax.Parse(SourceText.From("", "x"), null!));
        Assert.Throws<ArgumentNullException>(() => FletManifestMigration.LegacyWarning(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => FletManifestMigration.LegacyWarning("", null!));
        Assert.Throws<ArgumentNullException>(() => FletManifestMigration.Migrate(null!));
        Assert.Throws<ArgumentNullException>(() => FletManifestMigration.Quote(null!));
    }
}
