using Froglet.Hosting;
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

        SourceModuleGraphResult graphResult = SourceModuleGraphBuilder.Build(SyntaxTree, host);
        if (!graphResult.IsSuccess)
            return new FletCompilationResult(null, graphResult.Diagnostics);

        BytecodeCompiler compiler = new(graphResult.Graph!, host);
        return compiler.Compile();
    }
}
