using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.ProjectSystem;
using Froglet.Text;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>Host providers registered on the analyzer reach every analysis (LilyFrame A10).</summary>
public sealed class ModuleProviderAnalysisTests : IDisposable
{
    private readonly string _workspace = Directory.CreateTempSubdirectory("froglet-lsp-providers-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // Teardown has nothing better to do.
        }
    }

    [Fact]
    public void Analyze_uses_providers_registered_on_the_host()
    {
        File.WriteAllText(Path.Combine(_workspace, $"{FletProjectManifest.DefaultFileName}"), "include std\nweb out dist/\n");
        File.WriteAllText(Path.Combine(_workspace, "values.const"), string.Empty);
        string path = Path.Combine(_workspace, "main.flet");
        const string script = "include \"values.const\" as v;\nprint(v.answr);\n";
        File.WriteAllText(path, script);

        FrogletAnalyzer plain = new();
        FrogletAnalyzer extended = new(builder => builder
            .AddSourceModuleProvider(new ConstantProvider())
            .AddManifestDirectiveProvider(new IgnoringDirectiveProvider("web")));
        TextDocumentState document = new(
            new Uri(path).AbsoluteUri, path, "froglet", 1, script, PositionEncoding.Utf16);

        IReadOnlyList<Diagnostic> withoutProviders = plain.Analyze(document, CancellationToken.None)
            .DiagnosticsByFile[path];
        IReadOnlyList<Diagnostic> withProviders = extended.Analyze(document, CancellationToken.None)
            .DiagnosticsByFile[path];

        Assert.Contains(withoutProviders, diagnostic => diagnostic.Code == "FLET1501");
        Diagnostic missing = Assert.Single(withProviders);
        Assert.Equal("FLET1284", missing.Code);
        Assert.Contains("answer", missing.Message, StringComparison.Ordinal);
    }

    private sealed class ConstantProvider : IFletSourceModuleProvider
    {
        public IReadOnlyList<string> Extensions { get; } = [".const"];

        public FletSourceModuleResult Load(FletSourceModuleRequest request) =>
            FletSourceModuleResult.Success(new FletConstantModule([
                new FletConstantExport("answer", FletConstantValue.FromInteger(42), "Int", new TextSpan(0, 0))
            ]));
    }

    private sealed class IgnoringDirectiveProvider(string keyword) : IFletManifestDirectiveProvider
    {
        public string Keyword { get; } = keyword;

        public FletManifestDirectiveResult Parse(
            FletManifestDirectiveContext context,
            IReadOnlyList<FletManifestDirective> directives) =>
            new(directives.Count);
    }
}
