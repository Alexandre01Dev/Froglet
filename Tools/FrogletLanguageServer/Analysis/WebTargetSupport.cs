using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Js.Web;

namespace Froglet.LanguageServer.Analysis;

/// <summary>
/// The web target for the server, as <c>frog build --target web</c> has it (Froglet.Js/Web/FletWebCompiler.cs):
/// the host registers <c>webplatform</c>, which the web build's <c>std.platform</c> reads, and a file that compiles is
/// then run through the web emitter, whose FLETJS diagnostics say what the web build cannot emit yet.
/// </summary>
public sealed class WebTargetSupport : IFrogletTargetSupport
{
    /// <inheritdoc />
    public void Configure(FletHostBuilder builder, FletBuildTarget target)
    {
        if (target == FletBuildTarget.Web)
            builder.AddModule(new WebPlatformModule());
    }

    /// <inheritdoc />
    public IReadOnlyList<Diagnostic> CheckBackend(string source, string filePath, FletHost host, FletBuildTarget target)
    {
        if (target != FletBuildTarget.Web)
            return [];

        // The emitter compiles again and lowers; only what it adds is reported, the compiler's own findings are
        // already there.
        FletWebCompilationResult result = FletWebCompiler.CompileSource(source, filePath, host);
        return result.Diagnostics
            .Where(diagnostic => diagnostic.Code.StartsWith("FLETJS", StringComparison.Ordinal))
            .ToArray();
    }
}
