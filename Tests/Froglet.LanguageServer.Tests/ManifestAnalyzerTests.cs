using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Registry;
using Froglet.LanguageServer.Tests.Harness;
using Froglet.ProjectSystem;
using Xunit;
using FrogletDiagnostic = Froglet.Diagnostics.Diagnostic;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// <c>forbid</c> in the manifest in the editor: a bad or contradictory statement, and an installed package a
/// <c>forbid</c> refuses, are underlined where they are written; hover and completion explain <c>forbid</c>.
/// </summary>
public sealed class ManifestAnalyzerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("froglet-manifest-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static ResolvedLanguage Language() =>
        LanguageRegistry.Load([(Path.Combine(RepositoryLayout.Root, "Editors", "Languages"), LanguageSource.Builtin)])
            .Resolve(FletProjectManifest.DefaultFileName)!;

    private TextDocumentState Open(string text, string name = FletProjectManifest.DefaultFileName)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return new TextDocumentState(new Uri(path).AbsoluteUri, path, "froglet-project", 1, text, PositionEncoding.Utf16);
    }

    private static string Underlined(TextDocumentState document, FrogletDiagnostic diagnostic) =>
        document.Content.Substring(diagnostic.Span.Start, diagnostic.Span.Length);

    [Fact]
    public void TheManifestIsServedByItsOwnAnalyzer() =>
        Assert.Equal("froglet-project", Language().AnalyzerId);

    [Fact]
    public void ABadForbidIsUnderlinedWhereItIsWritten()
    {
        TextDocumentState wrong = Open("project app {\n    forbid net, gpu\n}\n");
        FrogletDiagnostic word = Assert.Single(new ManifestDocumentAnalyzer().Diagnose(wrong, Language(), default));
        Assert.Equal("FLET1526", word.Code);
        Assert.Equal("gpu", Underlined(wrong, word));
        Assert.Equal(wrong.FilePath, word.FilePath);

        TextDocumentState contradiction = Open("project app {\n    capabilities net\n    forbid net\n}\n");
        FrogletDiagnostic line = Assert.Single(new ManifestDocumentAnalyzer().Diagnose(contradiction, Language(), default));
        Assert.Equal("FLET1526", line.Code);
        Assert.Equal(3, line.Position.Line);
    }

    [Fact]
    public void AnInstalledPackageTheProjectForbidsIsUnderlinedOnTheForbidStatement()
    {
        // A lock and an unpacked package that declares net, as frog install left them before 'forbid net' was written.
        string integrity = FletDependencyLock.FormatIntegrity(new byte[32]);
        FletDependencyLock packageLock = new(new Dictionary<string, string> { ["weather"] = "^1.0.0" },
            [new FletLockedLibrary("weather", "1.0.0", integrity, null, new Dictionary<string, string>(), ["net"])]);
        File.WriteAllBytes(Path.Combine(_folder, "frog.lock"), packageLock.ToBytes());
        string package = Directory.CreateDirectory(Path.Combine(_folder, ".frog", "packages", "weather")).FullName;
        File.WriteAllText(Path.Combine(package, FletProjectManifest.DefaultFileName),
            "project weather {\n    version = \"1.0.0\"\n    capabilities net\n}\n");

        TextDocumentState document = Open(
            "project app {\n    dependencies { weather = \"^1.0.0\" }\n\n    forbid net   // no network at all\n}\n");
        FrogletDiagnostic diagnostic = Assert.Single(new ManifestDocumentAnalyzer().Diagnose(document, Language(), default));
        Assert.Equal("FLET1747", diagnostic.Code);
        Assert.Equal(4, diagnostic.Position.Line);
        Assert.Contains("Package 'weather' 1.0.0 is installed, but it declares the 'net' capability", diagnostic.Message);
        Assert.Contains("line 4 of project.pad ('forbid net')", diagnostic.Message);
    }

    [Fact]
    public void AValidManifestHasNoDiagnostic() =>
        Assert.Empty(new ManifestDocumentAnalyzer().Diagnose(
            Open("project app {\n    include std\n    forbid net, ffi\n    forbid module std.process\n}\n"), Language(), default));

    [Fact]
    public void TheOldLineFormatIsStillReadWithItsWarning()
    {
        IReadOnlyList<FrogletDiagnostic> diagnostics = new ManifestDocumentAnalyzer().Diagnose(
            Open("include std\nforbid net gpu\n", FletProjectManifest.LegacyFileName), Language(), default);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FLET1526" && diagnostic.Position.Line == 2);
    }

    [Fact]
    public void HoverAndCompletionExplainForbid()
    {
        TextDocumentState document = Open("project app {\n    forbid net\n    forbid \n}\n");
        LanguageHover? hover = new ManifestDocumentAnalyzer().Hover(document, Language(), document.Content.IndexOf("forbid", StringComparison.Ordinal) + 2);
        Assert.NotNull(hover);
        Assert.Contains("no command-line option lifts it", hover.Markdown);

        int afterForbid = document.Content.LastIndexOf("forbid ", StringComparison.Ordinal) + "forbid ".Length;
        string[] labels = new ManifestDocumentAnalyzer().Complete(document, Language(), afterForbid).Select(completion => completion.Label).ToArray();
        Assert.Equal(["net", "fs", "process", "env", "ffi"], labels[..5]);
        Assert.Equal(["module", "package"], labels[^2..]);
        const string module = "project app {\n    forbid module \n}\n";
        Assert.Empty(new ManifestDocumentAnalyzer().Complete(Open(module), Language(), module.IndexOf("module ", StringComparison.Ordinal) + 7));
    }
}
