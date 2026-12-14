using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Workbench;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

public sealed class ModularTests
{
    private static string Root => Path.GetFullPath("../../../../../", AppContext.BaseDirectory);

    private static FletCompilationResult Run(string file, out string output)
    {
        StringWriter writer = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(writer), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule()).Build();
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(file), file).Compile(host);
        if (result.IsSuccess)
        {
            using FletVirtualMachine vm = new(result.Module!, host);
            Assert.True(vm.Execute().IsSuccess);
        }
        output = writer.ToString().ReplaceLineEndings("\n").Trim();
        return result;
    }

    [Theory]
    [InlineData("resources", "close source copy\nclose source\n42\nclose first\nBUSY")]
    [InlineData("explicit", "80\n1280\n12\n8080\n3\nfr\n25")]
    [InlineData("data", "potion\ntea, green\n25\n0\n80\n1280\n12\n8080\n3\nfr")]
    [InlineData("reflection", "List\nPlayer\nname = String\nscore = Int\nPlayer\nGold\nPlayer\ntrue\n1\nget\ntrue\nInt")]
    [InlineData("ribbit", "épée\n2")]
    [InlineData("canvas", "Luna\n27\nblue\n5")]
    [InlineData("ribbit-module", "42")]
    [InlineData("studio", "Hello, world!")]
    [InlineData("counting", "42")]
    [InlineData("polyglot", "42")]
    [InlineData("mini-c", "42")]
    [InlineData("interop.json", "30")]
    [InlineData("json-client", "13\n20\n22")]
    [InlineData("shader", "")]
    [InlineData("scopes", "40\n1")]
    [InlineData("game", "true\nfalse\nfalse")]
    [InlineData("moss", "display: flex; direction: column; gap: 6px; padding: 12px; radius: 8px; background: color.panel\npadding: 4px 8px; font-weight: 600")]
    [InlineData("providers", "11\n12\n13\n11\n13\n11\n12")]
    public void Example(string name, string expected)
    {
        var result = Run(Path.Combine(Root, "Examples", "modular", name, "main.flet"), out string output);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal(expected, output);
    }

    [Theory]
    [InlineData("using-uninitialized", "FLET1107")]
    [InlineData("duplicate-id", "FLW1002")]
    [InlineData("ribbit-incomplete", "FLW1002")]
    [InlineData("canvas-choice", "FLW1002")]
    [InlineData("ribbit-interface", "FLET1426")]
    [InlineData("studio-missing-name", "FLW1002")]
    [InlineData("bad-env", "FLW1002")]
    [InlineData("bad-completion", "FLW1000")]
    [InlineData("bad-column", "FLW1002")]
    [InlineData("flat-alias", "FLET1213")]
    [InlineData("reader-denied", "FLET1759")]
    [InlineData("blocked-data", "FLET1759")]
    [InlineData("erased-reflection", "FLET3310")]
    [InlineData("invalid-reflection", "FLET3310")]
    [InlineData("unknown-reflection", "FLET1214")]
    [InlineData("loop", "FLET1759")]
    [InlineData("block", "FLET1759")]
    [InlineData("import", "FLET1759")]
    [InlineData("mismatch", "FLET1764")]
    [InlineData("denied-provider", "FLET1760")]
    [InlineData("allocation", "FLET1765")]
    [InlineData("recursion", "FLET1766")]
    [InlineData("async", "FLET1759")]
    [InlineData("await", "FLET1759")]
    [InlineData("alias", "FLET1759")]
    public void Refusal(string name, string expected)
    {
        var result = Run(Path.Combine(Root, "Tests", "Froglet.Conformance", "modular", name, "main.flet"), out _);
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == expected);
        if (name == "blocked-data")
            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "FLET1758");
    }

    [Theory]
    [InlineData("polyglot")]
    [InlineData("providers")]
    public void EditorKeepsOriginalNamesAndPositions(string example)
    {
        string path = Path.Combine(Root, "Examples", "modular", example, "main.flet");
        string source = File.ReadAllText(path);
        var result = FletSyntaxAnalysis.Parse(source, path);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(source, result.SyntaxTree.Text.ToString());
        if (example == "polyglot")
        {
            var function = Assert.Single(result.SyntaxTree.Root.Statements.OfType<Syntax.FunctionDeclarationSyntax>());
            Assert.Equal("fonction", function.FunKeyword.Text);
            Assert.Equal(source.IndexOf("lire", StringComparison.Ordinal), function.Identifier.Position);
        }
    }

    [Theory]
    [InlineData("repeat", "repeat 3 { print(2); }", "FLET1759")]
    [InlineData("allocation", "var values = [1, 2];", "FLET1765")]
    public void BlockRestrictionsApplyToActiveSyntaxAndEffects(string restriction, string body, string expected)
    {
        string path = Path.Combine(Root, "Examples", "modular", "counting", "main.flet");
        var host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        var result = FletCompilation.Create($"with disable({restriction}) {{ {body} }}", path).Compile(host);
        Assert.Contains(result.Diagnostics, d => d.Code == expected);
    }

    [Fact]
    public void NestedSettingsUseTheOriginalKeyPath()
    {
        var result = Run(Path.Combine(Root, "Examples", "modular", "data", "nested.flet"), out string output);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal("1280\n12", output);
    }

    [Fact]
    public void CompletionVocabularyDoesNotChangeTheOwningGrammarsOutput()
    {
        var result = Run(Path.Combine(Root, "Examples", "modular", "game", "tooltip.flet"), out string output);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal("drop ruby at level 5 chance 20%", output);
    }

    [Fact]
    public void QueryDataWithStandardListOperations()
    {
        var result = Run(Path.Combine(Root, "Examples", "modular", "data", "query.flet"), out string output);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal("potion\n1\n30\n25", output);
    }

    [Fact]
    public void StringIdLookup()
    {
        var result = Run(Path.Combine(Root, "Examples", "modular", "data", "roles.flet"), out string output);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal("20", output);
    }

    [Fact]
    public void ExperimentalInteropJsonCoexistsWithStandardJson()
    {
        var result = Run(Path.Combine(Root, "Examples", "modular", "interop.json", "coexist.flet"), out string output);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal("13", output);
    }

    [Fact]
    public void JsonProgramBranchesAndComposesExpressions()
    {
        var result = Run(Path.Combine(Root, "Examples", "modular", "interop.json", "program.flet"), out string output);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal("13\n20\n22", output);
    }

    [Fact]
    public void LanguageModulesExposeOrdinaryFrogletExports()
    {
        var result = Run(Path.Combine(Root, "Examples", "modular", "polyglot", "consumer.flet"), out string output);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal("42", output);
    }

    [Fact]
    public void GrammarEditorPreservesCommentsAndDistinguishesRepeatedSymbols()
    {
        const string grammar = """
            language pairs {
                forms = module
                start = Pair
            }
            tokens {
                token ID = /[a-z]+/
            }
            rules {
                Pair = ID   // keep me
                       ID value:ID? EOF
            }
            lower {
                Pair = "print(1);"
            }
            """;
        var language = FgramReader.Read(grammar, "pairs.fgram", Root, [".pair"], out var index);
        var sequence = Assert.IsType<SequenceExpression>(language.Rules["Pair"].Body);
        var first = index.Elements[sequence.Items[0]];
        var second = index.Elements[sequence.Items[1]];
        Assert.True(first.End < second.Start);
        Assert.Equal("ID", grammar.Substring(first.Start, first.Length));
        var last = index.Elements[sequence.Items[2]];
        Assert.Equal("value:ID?", grammar.Substring(last.Start, last.Length));
        var pattern = index.Patterns["ID"];
        Assert.Equal("/[a-z]+/", grammar.Substring(pattern.Start, pattern.Length));
        Assert.Equal('}', grammar[index.TokensEnd]);
        Assert.Equal('}', grammar[index.RulesEnd]);
        Assert.Equal('"', grammar[index.Templates["Pair"].Start]);
    }

    [Fact]
    public void TemplateLocalsAreDeterministicAndDoNotCaptureHoles()
    {
        string folder = Path.Combine(Root, "Examples", "modular", "counting");
        var grammar = WorkbenchCatalog.Load(new("counting", folder, Path.Combine(folder, "repeat.fgram"), []));
        var input = SourceText.From("repeat __fl0 { print(__fl0); }", "input.flet");
        var first = WorkbenchEngine.Lower(grammar, input);
        Assert.True(first.IsClean, string.Join("\n", first.Diagnostics));
        Assert.Equal(first.Froglet, WorkbenchEngine.Lower(grammar, input).Froglet);
        Assert.Contains("Int __fl1 = __fl0;", first.Froglet);
        Assert.Contains("print(__fl0);", first.Froglet);
    }
}
