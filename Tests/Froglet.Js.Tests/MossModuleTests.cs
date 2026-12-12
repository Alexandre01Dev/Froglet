#if FROGLET_MOSS
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Js.Web;
using Froglet.Moss;
using LilyFrame.Style.Moss;
using Xunit;

namespace Froglet.Js.Tests;

/// <summary>
/// MOSS in Froglet (LILYFRAME_FLETX_MOSS_PLAN.md §3.1, §3.2): <c>include "app.moss" as s;</c> gives typed styles,
/// their variants checked when compiled, their classes those LilyFrame's emitter gives. Compiled only when the build
/// has LilyFrame's tree (LILYFRAME_ROOT).
/// </summary>
public sealed class MossModuleTests
{
    private const string Moss = """
        tokens {
            color.text: #EDEDF2
            space.md: 16px
        }

        style card {
            padding: space.md
            color: color.text
        }

        style item {
            padding: 8px 12px
            background: #16161B
            :hover { background: #202028 }

            variant selected {
                background: #2A3557
            }
            variant size: small | medium | large {
                small { padding: 4px 8px }
                large { padding: 12px 16px }
            }
            when selected and size.small {
                font-weight: 600
            }
            when not selected {
                color: #9AA2B2
            }
        }
        """;

    private static FletHost Host() => FletWebCompiler.CreateHost([new MossSourceModuleProvider()]);

    [Theory]
    [InlineData("page scoped\n", MossPageReset.AsTheSheetSays, true)]
    [InlineData("", MossPageReset.Scoped, true)]
    [InlineData("page scoped\n", MossPageReset.Global, false)]
    [InlineData("", MossPageReset.AsTheSheetSays, false)]
    public void APageResetScoped_ResetsOnlyInsideTheComponentsRoot(string directive, MossPageReset reset, bool scoped)
    {
        // The documentation site embeds Ribbit's code blocks: a global reset made its own bare div and p flex boxes
        // without margins. Scoped, only what sits inside [data-lf-root] starts from LilyFrame's defaults.
        string moss = directive + "style card {\n    padding: 8px\n}\n";
        FletWebCompilationResult result = Compile("""
            include std.dom;
            include "app.moss" as s;
            export fun App(): Node { return <p class={s.card}>x</p>; }
            """, moss, new MossSourceModuleProvider { PageReset = reset });
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        string css = result.StyleSheets["app.css"];
        Assert.Equal(scoped, css.Contains(":where([data-lf-root]){font-family:", StringComparison.Ordinal));
        Assert.Equal(!scoped, css.Contains(":where(html){", StringComparison.Ordinal));
        Assert.Equal(!scoped, css.Contains(":where(body){", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEditedValue_WithStableClasses_ChangesTheStyleSheetAlone(bool stable)
    {
        if (stable && !MossSourceModuleProvider.SupportsStableClassNames)
            return; // (A LilyFrame checkout older than its MossClassNames.)
        // FrogLight's --watch restyles a page whose script did not change and reloads one whose script did: a MOSS value
        // edited in a development build (frog --moss-classes stable) must leave the module's JavaScript as it was.
        string folder = Directory.CreateTempSubdirectory("froglet-moss-stable-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "app.fletx"), """
                include std.dom;
                include "app.moss" as s;
                export fun App(): Node { return <p class={s.card}>x</p>; }
                """);
            FletWebCompilationResult Build(string color)
            {
                File.WriteAllText(Path.Combine(folder, "app.moss"), $"style card {{\n    padding: 8px\n    color: {color}\n}}\n");
                FletWebCompilationResult result = FletWebCompiler.CompileFile(Path.Combine(folder, "app.fletx"),
                    FletWebCompiler.CreateHost([new MossSourceModuleProvider { StableClassNames = stable }]));
                Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
                return result;
            }

            FletWebCompilationResult before = Build("#1f3b2b");
            FletWebCompilationResult after = Build("#b0302a");
            Assert.Equal(stable, before.JavaScript == after.JavaScript);
            Assert.Contains("#b0302a", after.StyleSheets["app.css"], StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void ASheetWithItsOwnPageRules_IsWrittenWithoutLilyFramesPageBase()
    {
        const string moss = """
            page {
                body { margin: 0 }
            }

            style card {
                padding: 8px
            }
            """;
        FletWebCompilationResult result = Compile("""
            include std.dom;
            include "app.moss" as s;
            export fun App(): Node { return <p class={s.card}>x</p>; }
            """, moss);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        MossModuleDescription description = MossModuleDescriber.Describe(moss, "app.moss");
        Assert.NotEqual(description.Css, description.FullCss);
        Assert.Equal(description.Css, result.StyleSheets["app.css"]);
    }

    [Fact]
    public void AMossFile_IsATypedModule_WhoseStylesAreTheEmittersClasses()
    {
        MossModuleDescription description = MossModuleDescriber.Describe(Moss, "app.moss");
        Assert.True(description.IsSuccess, string.Join("\n", description.Diagnostics));
        string source = MossSourceModuleProvider.Generate(description, []);

        Assert.Contains("export fun card(): Style", source);
        Assert.Contains("export enum ItemSize { small, medium, large }", source);
        Assert.Contains("export fun item(selected: Bool = false, size: ItemSize? = null): Style", source);
        Assert.Contains("export record Tokens { colorText: String, spaceMd: String }", source);
    }

    [Theory]
    [InlineData("s.card", "card", "")]
    [InlineData("s.card()", "card", "")]
    [InlineData("s.item", "item", "")]
    [InlineData("s.item(selected: true)", "item", "selected=on")]
    [InlineData("s.item(size: ItemSize.large)", "item", "size=large")]
    [InlineData("s.item(selected: true, size: ItemSize.small)", "item", "selected=on,size=small")]
    [InlineData("s.item(size: ItemSize.small, selected: flag)", "item", "selected=on,size=small")]
    public async Task AStyle_WithItsVariants_IsTheClassAttributeTheDescriptionGives(string expression, string style, string variants)
    {
        MossModuleDescription description = MossModuleDescriber.Describe(Moss, "app.moss");
        Dictionary<string, string> values = variants.Length == 0
            ? []
            : variants.Split(',').Select(pair => pair.Split('=')).ToDictionary(
                pair => pair[0], pair => pair[1] == "on" ? MossModuleDescription.ON : pair[1]);
        string expected = description.ClassAttributeFor(style, values);
        Assert.NotEmpty(expected);

        string output = await Run("""
            include std.dom;
            include "app.moss" as s;
            export fun App(): Node {
                const flag = true;
                return <p id="p" class={EXPRESSION}>x</p>;
            }
            """.Replace("EXPRESSION", expression, StringComparison.Ordinal));
        Assert.Contains("class=\"" + expected + "\"", output);
    }

    [Fact]
    public async Task AToken_IsReadAsItsCssText_AndAScriptUsesAStyleByItsHelpers()
    {
        string output = await Run("""
            include std.dom;
            include std.ui;
            include "app.moss" as s;
            export fun App(): Node {
                const p = <p id="p">{s.tokens.colorText} {s.tokens.spaceMd}</p>;
                addStyle(p, s.card);
                console.log(className(s.card));
                removeStyle(p, s.card);
                console.log("[" + p.className + "]");
                return p;
            }
            """);
        MossModuleDescription description = MossModuleDescriber.Describe(Moss, "app.moss");
        Assert.Contains("log: " + description.ClassAttributeFor("card", null), output);
        Assert.Contains("log: []", output);
        Assert.Contains("16px", output);
    }

    [Theory]
    [InlineData("s.nope")]
    [InlineData("s.item(chosen: true)")]
    [InlineData("s.item(selected: 1)")]
    [InlineData("s.item(size: ItemSize.huge)")]
    [InlineData("s.item(size: \"small\")")]
    [InlineData("s.card(selected: true)")]
    public void AStyleOrAVariantThatDoesNotExist_DoesNotCompile(string expression)
    {
        FletWebCompilationResult result = Compile("""
            include std.dom;
            include "app.moss" as s;
            export fun App(): Node { return <p class={EXPRESSION}>x</p>; }
            """.Replace("EXPRESSION", expression, StringComparison.Ordinal), Moss);
        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Diagnostics);
    }

    [Fact]
    public void AMossError_IsReportedInTheMossFile_AtItsPlace()
    {
        string broken = "style card {\n    paddding: 4px\n}\n";
        FletWebCompilationResult result = Compile("""
            include std.dom;
            include "app.moss" as s;
            export fun App(): Node { return <p class={s.card}>x</p>; }
            """, broken);
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code.StartsWith("LF", StringComparison.Ordinal) &&
            diagnostic.FilePath.EndsWith("app.moss", StringComparison.Ordinal) &&
            diagnostic.Position.Line == 2);
    }

    [Fact]
    public void TheBuild_WritesTheStyleSheet_AndThePageLinksIt()
    {
        string site = Directory.CreateTempSubdirectory("froglet-moss-site-").FullName;
        string output = site + "-web";
        try
        {
            File.WriteAllText(Path.Combine(site, "app.moss"), Moss);
            File.WriteAllText(Path.Combine(site, "app.fletx"), """
                include std.dom;
                include "app.moss" as s;
                export fun App(): Node { return <p class={s.item(selected: true)}>x</p>; }
                """);
            FletWebSiteResult built = FletWebSite.Build(site, output, Host());
            Assert.True(built.Success, string.Join("\n", built.Diagnostics));
            Assert.Contains("app.css", built.Files);
            Assert.DoesNotContain("app.moss", built.Files);
            MossModuleDescription description = MossModuleDescriber.Describe(Moss, "app.moss");
            Assert.Equal(description.FullCss, File.ReadAllText(Path.Combine(output, "app.css")));
            Assert.Contains("@layer", description.Css);
            Assert.Contains("<link rel=\"stylesheet\" href=\"app.css\">", File.ReadAllText(Path.Combine(output, "app.html")));
        }
        finally
        {
            Directory.Delete(site, recursive: true);
            if (Directory.Exists(output))
                Directory.Delete(output, recursive: true);
        }
    }

    [Theory]
    [InlineData("tree-head", false, "treeHead")]
    [InlineData("color.text", false, "colorText")]
    [InlineData("size", true, "Size")]
    [InlineData("a.b-c_d", true, "ABC_d")]
    [InlineData("9lives", false, "_9lives")]
    [InlineData("bad name", false, "")]
    public void AMossName_BecomesAFrogletName(string moss, bool type, string expected) =>
        Assert.Equal(expected, MossSourceModuleProvider.Identifier(moss, type));

    private static FletWebCompilationResult Compile(string application, string moss) =>
        Compile(application, moss, new MossSourceModuleProvider());

    private static FletWebCompilationResult Compile(string application, string moss, MossSourceModuleProvider provider)
    {
        string folder = Directory.CreateTempSubdirectory("froglet-moss-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "app.moss"), moss);
            File.WriteAllText(Path.Combine(folder, "app.fletx"), application);
            return FletWebCompiler.CompileFile(Path.Combine(folder, "app.fletx"), FletWebCompiler.CreateHost([provider]));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task<string> Run(string application)
    {
        FletWebCompilationResult result = Compile(application, Moss);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Contains("app.css", result.StyleSheets.Keys);
        string folder = Directory.CreateTempSubdirectory("froglet-moss-run-").FullName;
        try
        {
            string page = FletPage.Generate("app", "app.fletx", result.StyleSheets.Keys, result.Templates);
            return await FletxTests.RunPage(folder, page, result.JavaScript!, "[{\"dump\": true}]");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
#endif
