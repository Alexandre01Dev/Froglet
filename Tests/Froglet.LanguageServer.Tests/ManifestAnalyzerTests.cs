using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Registry;
using Froglet.LanguageServer.Tests.Harness;
using Froglet.ProjectSystem;
using Xunit;
using FrogletDiagnostic = Froglet.Diagnostics.Diagnostic;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// froglet.fletproj in the editor: a bad or contradictory <c>forbid</c> line, and an installed package a <c>forbid</c>
/// line refuses, are underlined on that line of the manifest; hover and completion explain <c>forbid</c>.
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
            .Resolve("froglet.fletproj")!;

    private TextDocumentState Open(string text)
    {
        string path = Path.Combine(_folder, "froglet.fletproj");
        File.WriteAllText(path, text);
        return new TextDocumentState(new Uri(path).AbsoluteUri, path, "froglet-project", 1, text, PositionEncoding.Utf16);
    }

    [Fact]
    public void TheManifestIsServedByItsOwnAnalyzer() =>
        Assert.Equal("froglet-project", Language().AnalyzerId);

    [Fact]
    public void ABadForbidLineIsUnderlinedWhereItIsWritten()
    {
        TextDocumentState document = Open("include std\ncapabilities net\nforbid net\n");
        FrogletDiagnostic diagnostic = Assert.Single(new ManifestDocumentAnalyzer().Diagnose(document, Language(), default));
        Assert.Equal("FLET1522", diagnostic.Code);
        Assert.Equal(3, diagnostic.Position.Line);
        Assert.Equal(document.FilePath, diagnostic.FilePath);
    }

    [Fact]
    public void AnInstalledPackageTheProjectForbidsIsUnderlinedOnTheForbidLine()
    {
        // A lock and an unpacked package that declares net, as frog install left them before 'forbid net' was written.
        string integrity = FletDependencyLock.FormatIntegrity(new byte[32]);
        FletDependencyLock packageLock = new(new Dictionary<string, string> { ["weather"] = "^1.0.0" },
            [new FletLockedLibrary("weather", "1.0.0", integrity, null, new Dictionary<string, string>(), ["net"])]);
        File.WriteAllBytes(Path.Combine(_folder, "frog.lock"), packageLock.ToBytes());
        string package = Directory.CreateDirectory(Path.Combine(_folder, ".frog", "packages", "weather")).FullName;
        File.WriteAllText(Path.Combine(package, "froglet.fletproj"), "name weather\nversion 1.0.0\ncapabilities net\n");

        TextDocumentState document = Open("include std\ndependency weather ^1.0.0\n\nforbid net   # no network at all\n");
        FrogletDiagnostic diagnostic = Assert.Single(new ManifestDocumentAnalyzer().Diagnose(document, Language(), default));
        Assert.Equal("FLET1747", diagnostic.Code);
        Assert.Equal(4, diagnostic.Position.Line);
        Assert.Contains("Package 'weather' 1.0.0 is installed, but it declares the 'net' capability", diagnostic.Message);
    }

    [Fact]
    public void AValidManifestHasNoDiagnostic() =>
        Assert.Empty(new ManifestDocumentAnalyzer().Diagnose(Open("include std\nforbid net ffi\n"), Language(), default));

    [Fact]
    public void HoverAndCompletionExplainForbid()
    {
        TextDocumentState document = Open("include std\nforbid net\nforbid ");
        LanguageHover? hover = new ManifestDocumentAnalyzer().Hover(document, Language(), document.Content.IndexOf("net", StringComparison.Ordinal));
        Assert.NotNull(hover);
        Assert.Contains("`net`: network access", hover.Markdown);
        Assert.Contains("only editing this line does", hover.Markdown);

        IReadOnlyList<LanguageCompletion> completions = new ManifestDocumentAnalyzer().Complete(document, Language(), document.Content.Length);
        Assert.Equal(["net", "fs", "process", "env", "ffi", "module", "package"], completions.Select(completion => completion.Label));
    }
}
