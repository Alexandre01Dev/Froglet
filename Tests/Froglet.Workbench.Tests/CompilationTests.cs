using Froglet.Compilation;
using Froglet.Diagnostics;
using Xunit;

namespace Froglet.Workbench.Tests;

/// <summary>
/// A .dlg file included from Froglet (§5.1): lowered by the provider, compiled as a typed module, its errors moved back
/// into the .dlg file by the source map; and the runnable example of Examples/Froglet/dialogue.
/// </summary>
public sealed class CompilationTests
{
    private static string ExampleFolder => Path.Combine(AppContext.BaseDirectory, "Examples", "dialogue");

    [Fact]
    public void The_dialogue_example_runs_and_prints_its_expected_output()
    {
        (FletCompilationResult compilation, string output) = WorkbenchTestKit.CompileAndRun(Path.Combine(ExampleFolder, "main.flet"));

        Assert.True(compilation.IsSuccess, WorkbenchTestKit.Format(compilation));
        string expected = File.ReadAllText(Path.Combine(ExampleFolder, "expected-output.txt"));
        Assert.Equal(expected.ReplaceLineEndings("\n"), output.ReplaceLineEndings("\n"));
    }

    private static (Diagnostic Diagnostic, string Source) CompileCorpusFile(string name)
    {
        string project = WorkbenchTestKit.Project(("main.flet", $"include \"{name}\" as dialogue;\n"));
        string copy = Path.Combine(project, name);
        File.Copy(WorkbenchTestKit.CorpusPath(name), copy);
        (FletCompilationResult compilation, _) = WorkbenchTestKit.CompileAndRun(Path.Combine(project, "main.flet"));
        Assert.False(compilation.IsSuccess);
        return (Assert.Single(compilation.Diagnostics), File.ReadAllText(copy));
    }

    [Fact]
    public void A_type_error_inside_a_hole_is_reported_on_the_user_s_own_text()
    {
        (Diagnostic diagnostic, string source) = CompileCorpusFile("hole_type.dlg");

        Assert.Equal("FLET1213", diagnostic.Code);
        Assert.EndsWith("hole_type.dlg", diagnostic.FilePath);
        Assert.Equal("coins", source.Substring(diagnostic.Span.Start, diagnostic.Span.Length));
        Assert.Equal(4, diagnostic.Position.Line);
        Assert.Equal(30, diagnostic.Position.Column);
    }

    [Fact]
    public void A_typed_splice_reports_a_value_of_another_type_at_the_hole()
    {
        (Diagnostic diagnostic, string source) = CompileCorpusFile("splice_type.dlg");

        Assert.Equal("FLET1216", diagnostic.Code);
        Assert.Contains("expects 'Bool', but received 'Int'", diagnostic.Message);
        Assert.EndsWith("splice_type.dlg", diagnostic.FilePath);
        Assert.Equal("gold", source.Substring(diagnostic.Span.Start, diagnostic.Span.Length));
    }

    [Theory]
    [InlineData("syntax.dlg", WorkbenchCodes.Syntax)]
    [InlineData("unresolved.dlg", WorkbenchCodes.Unresolved)]
    [InlineData("duplicate.dlg", WorkbenchCodes.Duplicate)]
    public void Workbench_errors_stop_the_include_and_are_reported_in_the_dlg_file(string name, string code)
    {
        (Diagnostic diagnostic, _) = CompileCorpusFile(name);

        Assert.Equal(code, diagnostic.Code);
        Assert.EndsWith(name, diagnostic.FilePath);
    }

    [Fact]
    public void A_refused_declaration_is_one_diagnostic_naming_the_language()
    {
        string languages = Path.Combine(Path.GetTempPath(), "froglet-workbench-tests", Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(languages, "broken");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "language.json"), """
            { "schemaVersion": 1, "id": "broken", "kind": "language", "displayName": "Broken",
              "match": { "extensions": [".brk"] }, "analyzer": "workbench", "workbench": { "grammar": "broken.fgram" } }
            """);
        File.WriteAllText(Path.Combine(folder, "broken.fgram"), "language broken { start = File }\nwidgets { }\n");
        WorkbenchSourceModuleProvider provider = new(WorkbenchCatalog.Find([languages]));

        Froglet.Hosting.FletSourceModuleResult result = provider.Load(new Froglet.Hosting.FletSourceModuleRequest(
            Path.Combine(folder, "x.brk"), "anything", null));

        FletProviderDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(WorkbenchCodes.Declaration, diagnostic.Code);
        Assert.Contains("'broken' language is refused", diagnostic.Message);
        Assert.Contains("unknown block 'widgets'", diagnostic.Message);
    }

    [Fact]
    public void The_catalog_finds_project_languages_before_the_tool_s_own()
    {
        string project = WorkbenchTestKit.Project();
        string[] folders = WorkbenchCatalog.FoldersFor(project, null, AppContext.BaseDirectory).ToArray();

        Assert.Equal(Path.Combine(project, ".froglet", "languages"), folders[0]);
        Assert.Equal(WorkbenchTestKit.LanguagesFolder, folders[^1]);
        Assert.Contains(WorkbenchCatalog.Find(folders), entry => entry.Id == "dialogue");
    }
}
