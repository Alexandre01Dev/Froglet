using Froglet.Bytecode;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;

namespace Froglet.Compilation;

public sealed class FletCompilationResult
{
    internal FletCompilationResult(
        BytecodeModule? module,
        IReadOnlyList<Diagnostic> diagnostics,
        FletFeatureRegistry? features = null,
        IReadOnlyList<FletExtensionMetadataRecord>? extensionMetadata = null)
    {
        Module = module;
        Diagnostics = diagnostics;
        Features = features ?? FletFeatureRegistry.Empty;
        ExtensionMetadata = extensionMetadata ?? Array.Empty<FletExtensionMetadataRecord>();
    }

    public BytecodeModule? Module { get; }

    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    public FletFeatureRegistry Features { get; }

    /// <summary>Normalized metadata records produced by extension syntaxes and annotations.</summary>
    public IReadOnlyList<FletExtensionMetadataRecord> ExtensionMetadata { get; }

    public bool IsSuccess => Module is not null && Diagnostics.Count == 0;
}
