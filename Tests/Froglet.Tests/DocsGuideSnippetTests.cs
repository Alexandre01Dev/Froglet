using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class DocsGuideSnippetTests
{
    private static readonly Regex HTML_COMMENT = new(
        @"<!--.*?-->",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex CODE_TAG = new(
        @"<code\b(?<attributes>[^>]*)>",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex ATTRIBUTE = new(
        """\G\s+(?<name>[a-z][a-z0-9-]*)\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)')""",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex SNIPPET_ID = new(
        @"\A[a-z][a-z0-9]*(?:-[a-z0-9]+)*\z",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    public static TheoryData<string> SnippetIds()
    {
        TheoryData<string> data = new();
        foreach (GuideSnippet snippet in ReadSnippets())
        {
            data.Add(snippet.Id);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(SnippetIds))]
    public void MarkedSnippet_CompilesAndMatchesStdout(string id)
    {
        GuideSnippet snippet = ReadSnippets().Single(candidate => candidate.Id == id);
        using StringWriter output = new(CultureInfo.InvariantCulture) { NewLine = "\n" };
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation
            .Create(snippet.Source, $"{FindGuidePath()}#{id}")
            .Compile(host);

        string diagnostics = string.Join(Environment.NewLine, compilation.Diagnostics);
        Assert.True(compilation.IsSuccess, $"Guide snippet '{id}' did not compile:\n{diagnostics}");
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, $"Guide snippet '{id}' failed: {execution.Error}");
        Assert.Equal(snippet.ExpectedOutput, output.ToString());
        Assert.InRange(execution.ExecutedInstructionCount, 1, FletExecutionOptions.DefaultInstructionBudget);
    }

    [Fact]
    public void MarkedSnippets_HaveUniqueIdsAndCoverAtLeastFiveExamples()
    {
        IReadOnlyList<GuideSnippet> snippets = ReadSnippets();
        Assert.True(snippets.Count >= 5, "Keep at least five standalone guide examples under regression test.");
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (GuideSnippet snippet in snippets)
        {
            Assert.True(ids.Add(snippet.Id), $"Duplicate guide snippet id '{snippet.Id}'.");
        }
    }

    [Fact]
    public void Parser_DecodesCodeAndExactExpectedOutputAndIgnoresUnmarkedBlocks()
    {
        const string html = """
            <pre><code class="language-flet">not a standalone program</code></pre>
            <!-- <code class="language-flet" data-froglet-test="commented">disabled example</code> -->
            <pre><code data-expected='&lt;&amp;&gt;&#10;&#10;' data-froglet-test='sample'
                       class='extra language-flet'>print(&quot;&lt;&amp;&gt;&quot;);</code></pre>
            <pre><code class="language-flet" data-froglet-test="silent" data-expected="">var n = 1;</code></pre>
            """;

        IReadOnlyList<GuideSnippet> snippets = ParseSnippets(html);

        Assert.Equal(2, snippets.Count);
        Assert.Equal("sample", snippets[0].Id);
        Assert.Equal("print(\"<&>\");", snippets[0].Source);
        Assert.Equal("<&>\n\n", snippets[0].ExpectedOutput);
        Assert.Equal(string.Empty, snippets[1].ExpectedOutput);
    }

    [Fact]
    public void Parser_RejectsGuideWithoutMarkedSnippets()
    {
        Assert.Throws<InvalidDataException>(() => ParseSnippets("<code class=\"language-flet\">print(1);</code>"));
    }

    [Theory]
    [InlineData("<code class=\"language-flet\" data-froglet-test=\"sample\"></code>")]
    [InlineData("<code class=\"language-flet\" data-froglet-test=\"sample\" data-expected></code>")]
    [InlineData("<code class=\"language-flet\" data-froglet-test=\"sample\" data-expected=1></code>")]
    [InlineData("<code class=\"language-flet\" data-froglet-test=\"sample\" data-expected=\"\">print(1);")]
    [InlineData("<code class=\"language-flet\" data-froglet-test=\"sample\" " +
                "data-expected=\"\" data-expected=\"\"></code>")]
    [InlineData("<code class=\"language-flet\" data-froglet-test=\"sample\" data-expected=\"unterminated></code>")]
    [InlineData("<code class=\"language-flet\" data-froglet-test=\"\" data-expected=\"\"></code>")]
    [InlineData("<code class=\"language-text\" data-froglet-test=\"sample\" data-expected=\"\"></code>")]
    [InlineData("<code class=\"language-flet\" data-froglet-test=\"sample\" data-expected=\"\"><span>1</span></code>")]
    public void Parser_RejectsInvalidMarkedBlocksEvenAlongsideAValidSnippet(string html)
    {
        const string validBlock = """
            <code class="language-flet" data-froglet-test="valid" data-expected=""></code>
            """;
        Assert.Throws<InvalidDataException>(() => ParseSnippets(validBlock + html));
    }

    private static IReadOnlyList<GuideSnippet> ReadSnippets() => ParseSnippets(File.ReadAllText(FindGuidePath()));

    /// <summary>
    /// A deliberately narrow guide convention, not a general HTML parser: lowercase code tags and attributes,
    /// quoted attribute values with HTML-escaped angle brackets, an exact closing code tag, and HTML-escaped
    /// plain source without nested markup. HTML comments are ignored; only tags bearing data-froglet-test
    /// are parsed. data-expected is required (empty means silent); it contains exact stdout with LF encoded
    /// as &amp;#10;, not backslash escapes.
    /// Attribute order and either quote style are supported. Nothing is trimmed from the source or expectation.
    /// </summary>
    private static IReadOnlyList<GuideSnippet> ParseSnippets(string html)
    {
        html = HTML_COMMENT.Replace(html, string.Empty);
        List<GuideSnippet> snippets = new();
        foreach (Match tag in CODE_TAG.Matches(html))
        {
            string attributeText = tag.Groups["attributes"].Value;
            if (!attributeText.Contains("data-froglet-test", StringComparison.Ordinal))
            {
                continue;
            }

            Dictionary<string, string> attributes = new(StringComparer.Ordinal);
            int position = 0;
            while (!string.IsNullOrWhiteSpace(attributeText[position..]))
            {
                Match attribute = ATTRIBUTE.Match(attributeText, position);
                if (!attribute.Success)
                {
                    throw new InvalidDataException($"Invalid quoted attributes on marked guide block: {tag.Value}");
                }
                string name = attribute.Groups["name"].Value;
                string value = WebUtility.HtmlDecode(attribute.Groups["value"].Value);
                if (!attributes.TryAdd(name, value))
                {
                    throw new InvalidDataException($"Duplicate '{name}' metadata on marked guide block.");
                }
                position += attribute.Length;
            }

            if (!attributes.TryGetValue("data-froglet-test", out string? id) || !SNIPPET_ID.IsMatch(id))
            {
                throw new InvalidDataException("Guide snippet IDs must be nonempty lowercase kebab-case.");
            }
            if (!attributes.TryGetValue("class", out string? classes) ||
                !classes.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains("language-flet"))
            {
                throw new InvalidDataException($"Guide snippet '{id}' must have class language-flet.");
            }
            if (!attributes.TryGetValue("data-expected", out string? expected))
            {
                throw new InvalidDataException($"Guide snippet '{id}' requires quoted data-expected stdout.");
            }

            int sourceStart = tag.Index + tag.Length;
            int sourceEnd = html.IndexOf("</code>", sourceStart, StringComparison.Ordinal);
            if (sourceEnd < 0 || html.AsSpan(sourceStart, sourceEnd - sourceStart).Contains('<'))
            {
                throw new InvalidDataException($"Guide snippet '{id}' must be plain escaped text ending in </code>.");
            }
            string source = WebUtility.HtmlDecode(html[sourceStart..sourceEnd]);
            snippets.Add(new GuideSnippet(id, source, expected));
        }

        if (snippets.Count == 0)
        {
            throw new InvalidDataException("No data-froglet-test code snippets found in Docs/guide/index.html.");
        }
        return snippets;
    }

    private static string FindGuidePath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "FROGLET_SPEC.md")) &&
                File.Exists(Path.Combine(directory.FullName, "FrogEngine.sln")))
            {
                string guidePath = Path.Combine(directory.FullName, "Docs", "guide", "index.html");
                if (!File.Exists(guidePath))
                {
                    throw new FileNotFoundException(
                        "The Froglet guide is missing from the repository root.", guidePath);
                }
                return guidePath;
            }
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException(
            $"Could not find FROGLET_SPEC.md / FrogEngine.sln above {AppContext.BaseDirectory}.");
    }

    private sealed record GuideSnippet(string Id, string Source, string ExpectedOutput);
}
