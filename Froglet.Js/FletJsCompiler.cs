using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Js;

/// <summary>Compiles the experimental embedded, gradual Froglet subset to a standalone ES module.</summary>
public static class FletJsCompiler
{
    private static readonly Lazy<string> RUNTIME = new(ReadRuntime);

    /// <summary>
    /// Validates in the standard Froglet compiler with only the standard host. On success, the module exports
    /// <c>run(write)</c>, where <c>write</c> receives a string ending in LF for each Froglet print call.
    /// This API does not resolve files, manifests, extensions, or custom hosts.
    /// </summary>
    public static FletJsCompilationResult Compile(string source)
    {
        FletCompilation compilation = FletCompilation.Create(source);
        SyntaxTree tree = compilation.SyntaxTree;
        if (tree.Diagnostics.Count != 0)
        {
            return new(null, tree.Diagnostics);
        }

        // Reject includes and extension forms before invoking compilation. The accepted tree is the existing
        // compiler's embedded parse, with no installed packages or lowering handlers to change its meaning.
        Diagnostic? unsupported = SupportedSyntax.Check(tree);
        if (unsupported is not null)
        {
            return new(null, [unsupported]);
        }

        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        FletCompilationResult validated = compilation.Compile(host);
        if (!validated.IsSuccess)
        {
            return new(null, validated.Diagnostics);
        }

        BoundCalls calls = new(validated.Module!, host);
        unsupported = calls.Check(tree);
        if (unsupported is not null)
        {
            return new(null, [.. validated.Diagnostics, unsupported]);
        }

        return new(RUNTIME.Value + "\n" + new SyntaxEmitter(calls).Emit(tree.Root), validated.Diagnostics);
    }

    internal static Diagnostic Error(SyntaxTree tree, TextSpan span, string code, string message) =>
        new(code, message, tree.Text.FilePath, span, tree.Text.GetPosition(span.Start));

    private static string ReadRuntime()
    {
        using Stream stream = typeof(FletJsCompiler).Assembly.GetManifestResourceStream("Froglet.Js.froglet-rt.js")
            ?? throw new InvalidOperationException("The Froglet JavaScript runtime resource is missing.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }
}

/// <summary>The output or diagnostics of an experimental JavaScript compilation.</summary>
public sealed class FletJsCompilationResult
{
    internal FletJsCompilationResult(string? javascript, IReadOnlyList<Diagnostic> diagnostics)
    {
        JavaScript = javascript;
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
    }

    /// <summary>The complete ES module, or null on any rejection or compilation error.</summary>
    public string? JavaScript { get; }

    /// <summary>Compiler and/or spike diagnostics.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>True when a complete module is available.</summary>
    public bool IsSuccess => JavaScript is not null;
}
