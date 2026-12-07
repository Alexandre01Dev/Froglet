using System.Diagnostics;
using Froglet.ProjectSystem;
using Froglet.Registry.Web;
using Froglet.Registry.Web.Highlight;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.Registry.Tests;

/// <summary>
/// Code coloured by TextMate grammars on the server (Web/Highlight): every language the site knows, what each kind of
/// text becomes, the text kept whole, and the limits that hold whatever a publisher's file holds.
/// </summary>
public sealed class CodeHighlightTests(ITestOutputHelper output)
{
    /// <summary>A sample of each language and, for pieces of it, the kind they must be coloured as.</summary>
    public static TheoryData<string, string, string[]> Samples => new()
    {
        { "json", "{\"name\": \"frog\", \"n\": 12, \"ok\": true, \"x\": null}", ["\"name\"=type", "\"frog\"=string", "12=number", "true=constant", "null=constant"] },
        { "jsonc", "{\n  // why\n  \"a\": 1\n}", ["// why=comment", "\"a\"=type", "1=number"] },
        { "toml", "[package]\nname = \"frog\" # the name\nversion = 1.5\ndate = 1979-05-27\nflag = true\n'lit' = 'x\\n'\n",
            ["package=type", "name=type", "\"frog\"=string", "# the name=comment", "1.5=number", "1979-05-27=constant", "true=constant", "'x\\n'=string"] },
        { "markdown", "# Title\n\nSome **bold** and *it* and `code`.\n\n> quoted\n\n[link](https://example.org)\n\n```rust\nfn main() {}\n```\n",
            ["Title=heading", "bold=strong", "*it*=emphasis", "code=string", "quoted=comment", "link=function", "fn=keyword"] },
        { "c", "#include <stdio.h>\nint main(void) { return 0; } // done\n", ["include=keyword", "<stdio.h>=string", "int=keyword", "main=function", "return=keyword", "0=number", "// done=comment"] },
        { "rust", "fn main() { let x: u32 = 5; println!(\"hi\"); } // done\n", ["fn=keyword", "main=function", "let=keyword", "u32=keyword", "5=number", "\"hi\"=string", "// done=comment"] },
        { "shell", "echo \"hi $USER\" # done\nif [ -f x ]; then exit 1; fi\n", ["\"hi =string", "# done=comment", "if=keyword", "then=keyword"] },
        { "powershell", "$x = Get-Item \"a\" # done\nfunction F { return 1 }\n", ["\"a\"=string", "# done=comment", "function=keyword", "return=keyword"] },
        { "python", "def greet(x):\n    return \"s\" # done\n", ["def=keyword", "greet=function", "return=keyword", "\"s\"=string", "# done=comment"] },
        { "javascript", "const x = (a) => \"s\"; // done\nfunction greet() { return 1; }\n", ["const=keyword", "\"s\"=string", "// done=comment", "function=keyword", "greet=function", "1=number"] },
        { "typescript", "interface A { b: number }\nlet c: A = { b: 2 };\n", ["interface=keyword", "A=type", "number=type", "let=keyword", "2=number"] },
        { "css", "a.b { color: red; } /* done */\n", ["color=type", "red=constant", "/* done */=comment"] },
        { "xml", "<a href=\"x\"><!-- done --></a>\n", ["a=keyword", "href=type", "\"x\"=string", "<!-- done -->=comment"] },
        { "ini", "[section]\nkey=value ; done\n", ["section=heading", "; done=comment"] },
        { "diff", "--- a\n+++ b\n@@ -1 +1 @@\n-old\n+new\n", ["-old=deleted", "+new=string"] },
        { "csharp", "public class A { int x = 1; } // done\n", ["public=keyword", "class=keyword", "A=type", "int=keyword", "1=number", "// done=comment"] },
        { "lua", "local x = \"s\" -- done\n", ["local=keyword", "\"s\"=string", "-- done=comment"] },
        { "moss", "style card {\n    color: red // done\n}\n", ["style=keyword", "// done=comment"] },
        { "froglet-project", "name greet\nversion 1.0.0\n", ["name=keyword"] },
        { "dialogue", "# done\nsay \"hello\" 3\n", ["# done=comment", "\"hello\"=string", "3=number"] },
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void EachLanguageColoursItsPiecesAsTheirKind(string id, string code, string[] expected)
    {
        CodeLanguage language = CodeHighlighter.Languages.Single(item => item.Id == id);
        IReadOnlyList<SiteModels.Token> tokens = CodeHighlighter.Tokens(language, code);
        // One plain piece is the fallback when time runs out (the 400 ms budget, a 40 ms match timeout): on a machine
        // busy with the whole suite, a thread can be held that long. This test is about the grammars, so it asks again.
        for (int attempt = 0; attempt < 3 && tokens is [{ K: "" }]; attempt++)
            tokens = CodeHighlighter.Tokens(language, code);
        output.WriteLine(string.Join(" ", tokens.Select(token => (token.K.Length == 0 ? "" : token.K + ":") + Show(token.T))));
        Assert.Equal(code, string.Concat(tokens.Select(token => token.T)));
        foreach (string expectation in expected)
        {
            int equals = expectation.LastIndexOf('=');
            string piece = expectation[..equals];
            string kind = expectation[(equals + 1)..];
            Assert.True(KindOf(tokens, code, piece) == kind, $"{id}: {piece} is {KindOf(tokens, code, piece)}, not {kind}");
        }
    }

    private static string Show(string text) => "«" + text.Replace("\n", "\\n") + "»";

    /// <summary>The kind of every character of <paramref name="piece"/> (its first occurrence), or "mixed".</summary>
    private static string KindOf(IReadOnlyList<SiteModels.Token> tokens, string code, string piece)
    {
        int at = code.IndexOf(piece, StringComparison.Ordinal);
        Assert.True(at >= 0, piece + " is not in the sample");
        HashSet<string> kinds = [];
        int position = 0;
        foreach (SiteModels.Token token in tokens)
        {
            int end = position + token.T.Length;
            if (end > at && position < at + piece.Length)
                kinds.Add(token.K);
            position = end;
        }
        return kinds.Count == 1 ? kinds.Single() : "mixed(" + string.Join(",", kinds) + ")";
    }

    /// <summary>Every grammar the site carries is read, and .NET reads nearly all of its patterns.</summary>
    [Fact]
    public void EveryGrammarIsReadAndNearlyAllItsPatternsWithIt()
    {
        List<CodeLanguage> textMate = CodeHighlighter.Languages.Where(language => language.Engine == CodeEngine.TextMate).ToList();
        Assert.True(textMate.Count >= 20, string.Join(", ", textMate.Select(language => language.Id)));
        foreach (CodeLanguage language in textMate)
        {
            Grammar? grammar = CodeHighlighter.GrammarOf(language.ScopeName!);
            Assert.NotNull(grammar);
            output.WriteLine($"{language.Id} ({language.ScopeName}): {grammar.Unreadable} of {grammar.Patterns} patterns unreadable");
            Assert.True(grammar.Unreadable * 50 <= grammar.Patterns, $"{language.Id}: {grammar.Unreadable} of {grammar.Patterns} patterns unreadable");
        }
        // Froglet's own: the compiler's lexer, and its variants with it.
        Assert.Equal(CodeEngine.Froglet, CodeHighlighter.ForFile("greet.flet")!.Engine);
        Assert.Equal(CodeEngine.Froglet, CodeHighlighter.ForFile("ui/card.fletx")!.Engine);
        Assert.Equal(CodeEngine.Froglet, CodeHighlighter.ForFile("app.web.flet")!.Engine);
        Assert.Equal("froglet-project", CodeHighlighter.ForFile("project.pad")!.Id);
        Assert.Equal("moss", CodeHighlighter.ForFile("site.moss")!.Id);
    }

    [Theory]
    [InlineData("Cargo.toml", "toml")]
    [InlineData("Cargo.lock", "toml")]
    [InlineData("src/lib.rs", "rust")]
    [InlineData("include/frog.h", "c")]
    [InlineData("README.md", "markdown")]
    [InlineData("tsconfig.json", "jsonc")]
    [InlineData("data.JSON", "json")]
    [InlineData("build.sh", "shell")]
    [InlineData("notes.txt", null)]
    [InlineData("LICENSE", null)]
    public void AFileIsMatchedByItsNameThenItsExtension(string path, string? id) => Assert.Equal(id, CodeHighlighter.ForFile(path)?.Id);

    [Theory]
    [InlineData("rust", "rust")]
    [InlineData("rs", "rust")]
    [InlineData("Bash", "shell")]
    [InlineData("toml title=\"Cargo.toml\"", "toml")]
    [InlineData("c#", "csharp")]
    [InlineData("{.json}", "json")]
    [InlineData("", null)]
    [InlineData("nosuchlanguage", null)]
    public void AFenceIsMatchedByItsInfoStringsFirstWord(string info, string? id) => Assert.Equal(id, CodeHighlighter.ForFence(info)?.Id);

    /// <summary>
    /// Whatever the text, the pieces put back together are the text, and colouring ends in time: hostile inputs to
    /// every grammar (deep nesting, unclosed strings and comments, long lines, many lines, binary noise).
    /// </summary>
    [Fact]
    public void HostileTextStaysWholeAndEndsInTime()
    {
        string[] inputs =
        [
            new string('(', 20_000) + new string(')', 20_000),
            string.Concat(Enumerable.Repeat("\"\\\"/*<!--`${[", 3000)),
            "a" + new string(' ', 3990) + "b\n" + new string('x', 70_000),
            string.Concat(Enumerable.Repeat("# h\n> q **b *i `c", 3000)),
            string.Concat(Enumerable.Range(0, 20_000).Select(i => (char)(i * 7919 % 0x2FFF + 1))),
            "\r\n\r\n\n\r" + string.Concat(Enumerable.Repeat("x = 1\r\n", 2000)),
        ];
        foreach (CodeLanguage language in CodeHighlighter.Languages)
            foreach (string input in inputs)
            {
                string text = input.Length > CodeHighlighter.MaxChars ? input[..CodeHighlighter.MaxChars] : input;
                Stopwatch clock = Stopwatch.StartNew();
                IReadOnlyList<SiteModels.Token> tokens = CodeHighlighter.Tokens(language, text);
                clock.Stop();
                Assert.Equal(text, string.Concat(tokens.Select(token => token.T)));
                Assert.True(clock.Elapsed < CodeHighlighter.Budget + TimeSpan.FromSeconds(1), $"{language.Id}: {clock.ElapsedMilliseconds} ms");
            }
    }

    /// <summary>
    /// Froglet strings nested in interpolations as deep as a README's code block allows: the compiler's lexer recurses
    /// once a level, which overflowed the stack and ended the registry's process. It runs on a stack made for it.
    /// </summary>
    [Fact]
    public void FrogletInterpolationsNestedAsDeepAsAllowedDoNotEndTheProcess()
    {
        string deep = string.Concat(Enumerable.Repeat("\"${", FrogletHighlighter.MaxChars / 3));
        Assert.Equal(deep, string.Concat(FrogletHighlighter.Tokens(deep).Select(token => token.T)));
        string block = "```froglet\n" + deep + "\n```\n";
        Assert.NotNull(Security.SafeMarkdown.Model(block, null));
    }

    /// <summary>Past its budget, the tokenizer stops and leaves the rest plain; a line past the limit is plain.</summary>
    [Fact]
    public void PastItsBudgetTheRestIsPlain()
    {
        Grammar grammar = CodeHighlighter.GrammarOf("source.json")!;
        string text = string.Concat(Enumerable.Repeat("{\"a\": 1}\n", 200));
        Tokenizer stopped = new(grammar, CodeHighlighter.GrammarOf, TimeSpan.Zero);
        TokenKind[] kinds = stopped.Run(text);
        Assert.True(stopped.Stopped);
        Assert.All(kinds[20..], kind => Assert.Equal(TokenKind.Plain, kind));

        Tokenizer whole = new(grammar, CodeHighlighter.GrammarOf, TimeSpan.FromSeconds(5));
        Assert.Contains(TokenKind.Number, whole.Run(text)[^5..]);
        Assert.False(whole.Stopped);

        // Within one line too.
        string oneLine = "[" + string.Concat(Enumerable.Repeat("1, ", 1000)) + "1]";
        TokenKind[] lineKinds = new Tokenizer(grammar, CodeHighlighter.GrammarOf, TimeSpan.Zero).Run(oneLine);
        Assert.All(lineKinds[10..], kind => Assert.Equal(TokenKind.Plain, kind));

        string longLine = "{\"a\": " + new string('1', Tokenizer.MaxLineLength) + "}\n{\"b\": 2}";
        TokenKind[] longKinds = new Tokenizer(grammar, CodeHighlighter.GrammarOf, TimeSpan.FromSeconds(5)).Run(longLine);
        Assert.All(longKinds[..Tokenizer.MaxLineLength], kind => Assert.Equal(TokenKind.Plain, kind));
        Assert.Equal(TokenKind.Number, longKinds[^2]);

        // Past MaxChars, one plain piece, whatever the language.
        string huge = string.Concat(Enumerable.Repeat("{\"a\": 1}\n", CodeHighlighter.MaxChars / 9 + 1));
        Assert.Equal([new SiteModels.Token("", huge)], CodeHighlighter.Tokens(CodeHighlighter.ForFile("a.json"), huge));
    }

    /// <summary>A grammar of the test's own, run on a text, on another thread: false if it has not ended in 10 s.</summary>
    private static bool EndsInTime(string grammarJson, string text, out Tokenizer tokenizer, out TokenKind[] kinds)
    {
        Tokenizer run = new(Grammar.Read(grammarJson), _ => null, TimeSpan.FromSeconds(30));
        tokenizer = run;
        Task<TokenKind[]> task = Task.Factory.StartNew(() => run.Run(text), TaskCreationOptions.LongRunning);
        bool ended = task.Wait(TimeSpan.FromSeconds(10));
        kinds = ended ? task.Result : [];
        return ended;
    }

    /// <summary>
    /// A pattern that backtracks without end gives up at its match timeout, and the rest is plain; a rule that matches
    /// nothing is stepped over; a capture that scans itself stops at a depth.
    /// </summary>
    [Fact]
    public void BadGrammarsEndToo()
    {
        Assert.Equal(Pattern.MatchTimeout, Pattern.Of(@"^(\w+\s?)*$")!.Regex.MatchTimeout);
        Stopwatch clock = Stopwatch.StartNew();
        Assert.True(EndsInTime("""{"scopeName": "source.t", "patterns": [{"match": "^(\\w+\\s?)*$", "name": "keyword"}]}""",
            string.Concat(Enumerable.Repeat("word ", 12)) + "wordwordwordwordwordword!", out Tokenizer slow, out TokenKind[] slowKinds));
        Assert.True(slow.Stopped);
        Assert.All(slowKinds, kind => Assert.Equal(TokenKind.Plain, kind));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), clock.ElapsedMilliseconds + " ms");

        Assert.True(EndsInTime("""{"scopeName": "source.t", "patterns": [{"match": "(?=x)", "name": "keyword"}, {"match": "y", "name": "string"}]}""",
            "xxxy", out _, out TokenKind[] empty));
        Assert.Equal([TokenKind.Plain, TokenKind.Plain, TokenKind.Plain, TokenKind.String], empty);

        Assert.True(EndsInTime("""{"scopeName": "source.t", "patterns": [{"begin": "(?=x)", "end": "(?=x)", "name": "string"}, {"match": "y", "name": "constant.numeric"}]}""",
            "xxy", out _, out TokenKind[] openClose));
        Assert.Equal(TokenKind.Number, openClose[2]);

        Assert.True(EndsInTime("""{"scopeName": "source.t", "patterns": [{"match": "(a)", "captures": {"1": {"name": "string", "patterns": [{"include": "$self"}]}}}]}""",
            "aaa", out _, out TokenKind[] nested));
        Assert.All(nested, kind => Assert.Equal(TokenKind.String, kind));
    }

    /// <summary>Oniguruma's syntax in .NET's: what is rewritten, and what is refused (the rule is left out).</summary>
    [Theory]
    [InlineData(@"\h+", @"[0-9A-Fa-f]+")]
    [InlineData(@"[\h_]", @"[0-9A-Fa-f_]")]
    [InlineData(@"a++b*+c?+", @"a+b*c?")]
    [InlineData(@"a{,3}", @"a{0,3}")]
    [InlineData(@"[a-z[0-9]]", @"[a-z0-9]")]
    [InlineData(@"[[:alpha:]_]", @"[\p{L}\p{M}_]")]
    [InlineData(@"(?m:.)", @"(?s:.)")]
    [InlineData(@"(?x) a # comment", @"(?x) a # comment")]
    [InlineData(@"\x{41}", "\\u0041")]
    [InlineData(@"\p{Alpha}", @"[\p{L}\p{M}]")]
    [InlineData(@"(?<=a)(?<n>b)\k<n>", @"(?<=a)(b)(?:\1)")]
    [InlineData(@"(x)(?<n>b)(y)\k<n>\k<2>", @"(x)(b)(y)(?:\2)(?:\2)")]
    [InlineData(@"(?<name>a|\[\g<name>\])", @"(a|\[(?:a|\[(?:a|\[(?:(?!))\])\])\])")]
    [InlineData(@"(?<t>\w+(?:<\g<t>>)?)", @"(\w+(?:<(?:\w+(?:<(?:\w+(?:<(?:(?!))>)?)>)?)>)?)")]
    [InlineData(@"a{2}+b{,3}+{x}", @"a{2}b{0,3}{x}")]
    [InlineData(@"a\Kb", null)]
    [InlineData(@"(?~abc)", null)]
    [InlineData(@"[a-z&&[^aeiou]]", null)]
    public void OnigurumaPatternsAreReadAsDotNetOnes(string pattern, string? expected) => Assert.Equal(expected, Oniguruma.Translate(pattern));

    /// <summary>A README's code blocks and the Code tab are coloured by their language, in the page.</summary>
    [Fact]
    public async Task ReadmeBlocksAndTheCodeTabAreColouredByLanguage()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        HttpResponseMessage published = await registry.PublishAsync(token, registry.Archive("greet", manifestExtra: "upstream https://example.org/greet.zip 1.0", files: new Dictionary<string, string>
        {
            ["README.md"] = "# Greet\n\n```rust\nfn main() { let n = 42; }\n```\n\n```toml\n[package]\nname = \"greet\"\n```\n\n```nosuch\nfn plain()\n```\n",
            ["native/greet.rs"] = "// Native side.\npub fn hello() -> u32 { 7 }\n",
            ["Cargo.toml"] = "[package]\nname = \"greet\" # here\n",
            ["LICENSE"] = "MIT License\n",
        }));
        Assert.True(published.IsSuccessStatusCode, await published.Content.ReadAsStringAsync());

        string readme = Markup.Readable(await registry.Http.GetStringAsync("/packages/greet"));
        Assert.Contains("<span class=\"tok-kw\">fn</span>", readme);
        Assert.Contains("<span class=\"tok-num\">42</span>", readme);
        Assert.Contains("<span class=\"tok-type\">package</span>", readme);
        Assert.Contains("<span class=\"tok-str\">\"greet\"</span>", readme);
        Assert.Contains("fn plain()", readme);   // an unknown language: plain text

        string rust = Markup.Readable(await registry.Http.GetStringAsync("/packages/greet?tab=code&file=native%2Fgreet.rs"));
        Assert.Contains("Rust · 2 lines", rust);
        Assert.Contains("<span class=\"tok-com\">// Native side.", rust);
        Assert.Contains("<span class=\"tok-fn\">hello</span>", rust);
        string toml = Markup.Readable(await registry.Http.GetStringAsync("/packages/greet?tab=code&file=Cargo.toml"));
        Assert.Contains("TOML · 2 lines", toml);
        Assert.Contains("<span class=\"tok-com\"># here</span>", toml);
        string manifest = Markup.Readable(await registry.Http.GetStringAsync("/packages/greet?tab=code&file=" + Uri.EscapeDataString(FletProjectManifest.DefaultFileName)));
        Assert.Contains("Froglet Project · ", manifest);
    }
}
