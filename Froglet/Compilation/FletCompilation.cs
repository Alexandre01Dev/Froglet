using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

public sealed class FletCompilation
{
    private FletCompilation(SyntaxTree syntaxTree)
    {
        SyntaxTree = syntaxTree;
    }

    public SyntaxTree SyntaxTree { get; }

    public static FletCompilation Create(string text, string filePath = "<memory>") =>
        new(SyntaxTree.Parse(text, filePath));

    public static FletCompilation Create(SourceText text) =>
        new(SyntaxTree.Parse(text));

    public FletCompilationResult Compile(FletHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (SyntaxTree.Diagnostics.Count > 0)
            return new FletCompilationResult(null, SyntaxTree.Diagnostics);

        FletProjectSettings projectSettings;
        string entryPath = SyntaxTree.Text.FilePath;
        if (IsPhysicalSourceFile(entryPath))
        {
            FletProjectManifestResult manifestResult = FletProjectManifest.Discover(entryPath);
            if (!manifestResult.IsSuccess)
                return new FletCompilationResult(null, manifestResult.Diagnostics);

            projectSettings = manifestResult.Manifest is null
                ? FletProjectSettings.WithDefaultStandardLibrary(SyntaxTree.Text)
                : FletProjectSettings.FromManifest(manifestResult.Manifest);
        }
        else
        {
            projectSettings = FletProjectSettings.ForEmbeddedSource();
        }

        SourceModuleGraphResult graphResult = SourceModuleGraphBuilder.Build(SyntaxTree, host, projectSettings);
        if (!graphResult.IsSuccess)
            return new FletCompilationResult(null, graphResult.Diagnostics, graphResult.Graph?.Features);

        BytecodeCompiler compiler = new(graphResult.Graph!, host);
        return compiler.Compile();
    }

    private static bool IsPhysicalSourceFile(string filePath)
    {
        if (filePath.Length >= 2 && filePath[0] == '<' && filePath[^1] == '>')
            return false;

        return File.Exists(Path.GetFullPath(filePath));
    }
}
