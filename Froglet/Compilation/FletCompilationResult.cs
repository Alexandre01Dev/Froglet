using Froglet.Bytecode;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.ProjectSystem;

namespace Froglet.Compilation;

public sealed class FletCompilationResult
{
    internal FletCompilationResult(
        BytecodeModule? module,
        IReadOnlyList<Diagnostic> diagnostics,
        FletFeatureRegistry? features = null,
        IReadOnlyList<FletExtensionMetadataRecord>? extensionMetadata = null,
        IReadOnlyList<FletAppliedSuppression>? appliedSuppressions = null,
        FletValidationPolicy? validationPolicy = null)
    {
        Module = module;
        Diagnostics = diagnostics;
        Features = features ?? FletFeatureRegistry.Empty;
        ExtensionMetadata = extensionMetadata ?? Array.Empty<FletExtensionMetadataRecord>();
        AppliedSuppressions = appliedSuppressions ?? Array.Empty<FletAppliedSuppression>();
        ValidationPolicy = validationPolicy ?? FletValidationPolicy.Empty;
    }

    public BytecodeModule? Module { get; }

    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    public FletFeatureRegistry Features { get; }
    public FletValidationPolicy ValidationPolicy { get; }

    /// <summary>Normalized metadata records produced by extension syntaxes and annotations.</summary>
    public IReadOnlyList<FletExtensionMetadataRecord> ExtensionMetadata { get; }

    /// <summary>Valid allow directives that actually suppressed host-analyzer findings.</summary>
    public IReadOnlyList<FletAppliedSuppression> AppliedSuppressions { get; }

    public bool IsSuccess => Module is not null &&
        Diagnostics.All(diagnostic => diagnostic.Severity != FletDiagnosticSeverity.Error);

    /// <summary>The project manifest that governed the compilation, when one was found and parsed.</summary>
    public FletProjectManifest? Manifest { get; private init; }

    /// <summary>The project edition (<see cref="FletEdition.Gradual"/> without a manifest).</summary>
    public FletEdition Edition => Manifest?.Edition ?? FletEdition.Gradual;

    /// <summary>True when the entry file starts with a <c>strict;</c> header.</summary>
    public bool IsStrictSource { get; private init; }

    /// <summary>
    /// Provider-backed modules the compilation read: constant modules from source module providers and generated
    /// modules with their invalidation inputs. Tools use them to know when to re-analyse.
    /// </summary>
    public IReadOnlyList<FletProviderModuleInfo> ProviderModules { get; private init; } =
        Array.Empty<FletProviderModuleInfo>();

    /// <summary>Gets the typed object a manifest directive provider returned for <paramref name="keyword"/>.</summary>
    public bool TryGetManifestDirective<T>(string keyword, out T? value) where T : class
    {
        if (Manifest is not null)
            return Manifest.TryGetDirective(keyword, out value);
        value = null;
        return false;
    }

    /// <summary>The same result with <paramref name="leading"/> (the manifest's warnings) before its own diagnostics.</summary>
    internal FletCompilationResult WithLeadingDiagnostics(IReadOnlyList<Diagnostic> leading) =>
        new(Module, [.. leading, .. Diagnostics], Features, ExtensionMetadata, AppliedSuppressions, ValidationPolicy);

    internal FletCompilationResult WithAnalyzerDiagnostics(FletAnalyzerRunResult analysis) =>
        new(Module, [.. Diagnostics, .. analysis.Diagnostics], Features, ExtensionMetadata, analysis.AppliedSuppressions, ValidationPolicy);

    internal FletCompilationResult WithValidationPolicy(FletValidationPolicy policy) =>
        new(Module, Diagnostics, Features, ExtensionMetadata, AppliedSuppressions, policy);

    internal FletCompilationResult WithProject(
        FletProjectManifest? manifest,
        bool isStrictSource,
        IReadOnlyList<FletProviderModuleInfo>? providerModules) =>
        new(Module, Diagnostics, Features, ExtensionMetadata, AppliedSuppressions, ValidationPolicy)
        {
            Manifest = manifest,
            IsStrictSource = isStrictSource,
            ProviderModules = providerModules ?? Array.Empty<FletProviderModuleInfo>()
        };
}
