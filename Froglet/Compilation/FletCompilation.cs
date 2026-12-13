using Froglet.Compilation.Platforms;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

public sealed class FletCompilation
{
    private readonly Dictionary<string, SourceText?> _texts = new(StringComparer.Ordinal);

    internal FletCompilation(SyntaxTree syntaxTree)
    {
        SyntaxTree = syntaxTree;
    }

    public SyntaxTree SyntaxTree { get; }

    /// <summary>
    /// Also report hints, the suggestions that are neither errors nor warnings (FLET1626: a parameter that could be
    /// <c>readonly</c>). Off for a build; <c>frog check</c> turns it on.
    /// </summary>
    public bool ReportHints { get; set; }

    /// <summary>
    /// A file whose project the entry belongs to, when the entry itself is not a file on disk: the generated entry of
    /// a package build (<see cref="FletPackageBuild"/>) names the package's own source file.
    /// </summary>
    internal string? ManifestAnchor { get; init; }

    public static FletCompilation Create(string text, string filePath = "<memory>") =>
        new(SyntaxTree.Parse(text, filePath));

    public static FletCompilation Create(SourceText text) =>
        new(SyntaxTree.Parse(text));

    public FletCompilationResult Compile(FletHost host) => Compile(host, asPackage: false);

    /// <summary>
    /// Compiles a library project the way the projects that install it will: its own code held to the
    /// capabilities its manifest declares — none without a <c>capabilities</c> line (FLET1736). <c>frog publish</c>
    /// runs this, so a package that reaches more than it declares is never published.
    /// </summary>
    public FletCompilationResult CompileAsPackage(FletHost host) => Compile(host, asPackage: true);

    private FletCompilationResult Compile(FletHost host, bool asPackage)
    {
        ArgumentNullException.ThrowIfNull(host);

        FletProjectManifest? manifest = null;
        IReadOnlyList<FletProviderModuleInfo>? providerModules = null;
        IReadOnlyList<Diagnostic> manifestWarnings = Array.Empty<Diagnostic>();
        FletCompilationResult result = CompileCore(host, asPackage, ref manifest, ref providerModules, ref manifestWarnings);
        if (manifestWarnings.Count > 0)
            result = result.WithLeadingDiagnostics(manifestWarnings);
        return result.WithProject(manifest, SyntaxTree.IsStrict, providerModules);
    }

    private FletCompilationResult CompileCore(
        FletHost host,
        bool asPackage,
        ref FletProjectManifest? manifest,
        ref IReadOnlyList<FletProviderModuleInfo>? providerModules,
        ref IReadOnlyList<Diagnostic> manifestWarnings)
    {
        FletProjectSettings projectSettings;
        FletInstalledPackageSet? installed = null;
        string entryPath = ManifestAnchor ?? SyntaxTree.Text.FilePath;
        if (IsPhysicalSourceFile(entryPath))
        {
            FletProjectManifestResult manifestResult = FletProjectManifest.Discover(
                entryPath,
                host.ManifestDirectiveProviders);
            if (!manifestResult.IsSuccess)
                return new FletCompilationResult(null, manifestResult.Diagnostics);
            manifest = manifestResult.Manifest;
            // Warnings (an ignored blackbox line) do not stop the build; they come first in its diagnostics.
            manifestWarnings = manifestResult.Diagnostics;

            if (manifest is not null)
            {
                // Library packages come from frog.lock and .frog/packages; a missing or stale
                // install is reported here, before any module is read.
                DiagnosticBag installDiagnostics = new();
                installed = FletInstalledPackageSet.Load(manifest, installDiagnostics);
                if (installed is null)
                    return new FletCompilationResult(null, installDiagnostics.ToArray());
            }

            projectSettings = manifest is null
                ? FletProjectSettings.WithDefaultStandardLibrary(SyntaxTree.Text)
                : FletProjectSettings.FromManifest(manifest, installed, holdProjectToCapabilities: asPackage);
        }
        else
        {
            projectSettings = FletProjectSettings.ForEmbeddedSource();
        }

        // Resolve installed JSON language-extension packages before any parsing decision: the
        // entry's `use` directives select which installed syntaxes are active while parsing.
        DiagnosticBag packageDiagnostics = new();
        TextSpan packageSpan = new(0, 0);
        List<FletPackage> installedPackages = [.. host.Packages, .. host.BundledLanguagePackages];
        installedPackages.AddRange(FletPackageResolver.LoadInstalledLanguagePackages(
            projectSettings.InstalledPackages,
            packageDiagnostics,
            SyntaxTree.Text,
            packageSpan));
        if (projectSettings.PackageReferences.Count > 0 && projectSettings.ProjectDirectory is not null)
        {
            installedPackages.AddRange(FletPackageResolver.LoadProjectPackages(
                projectSettings.PackageReferences,
                projectSettings.ProjectDirectory,
                packageDiagnostics,
                SyntaxTree.Text,
                packageSpan));
        }
        FletPackageSet packageSet = FletPackageResolver.Resolve(
            installedPackages,
            packageDiagnostics,
            SyntaxTree.Text,
            packageSpan);
        if (packageDiagnostics.Count > 0)
            return new FletCompilationResult(null, packageDiagnostics.ToArray());
        if (manifest is not null && !manifest.Syntax.IsEmpty)
        {
            List<Diagnostic> syntaxWarnings = [];
            FletSyntaxPolicy.CheckProjectSettings(packageSet, manifest.Syntax, packageDiagnostics, syntaxWarnings);
            if (packageDiagnostics.Count > 0)
                return new FletCompilationResult(null, [.. syntaxWarnings, .. packageDiagnostics]);
            if (syntaxWarnings.Count > 0)
                manifestWarnings = [.. manifestWarnings, .. syntaxWarnings];
        }
        FletValidationPolicy validationPolicy = FletValidationPolicy.Resolve(
            packageSet, projectSettings, packageDiagnostics);
        if (packageDiagnostics.Count > 0)
            return new FletCompilationResult(null, packageDiagnostics.ToArray());

        if (SyntaxTree.Diagnostics.Count > 0 && packageSet.Features.Count == 0)
            return new FletCompilationResult(null, SyntaxTree.Diagnostics);

        FletCompilationResult compiled = CompilePlatforms(
            host, manifest, projectSettings, packageSet, validationPolicy, ref providerModules);
        if (installed is not null)
            compiled = FletPrecompiledPackages.Link(compiled, installed, host);
        return compiled.WithValidationPolicy(validationPolicy);
    }

    /// <summary>
    /// FROGLET_SPEC.md §15.4.3: the program selected for each targeted platform is checked, the compilation platform's
    /// first, and code is generated for the compilation platform only. A diagnostic found in several programs is
    /// reported once; one found in some of them only says on which.
    /// </summary>
    private FletCompilationResult CompilePlatforms(
        FletHost host,
        FletProjectManifest? manifest,
        FletProjectSettings projectSettings,
        FletPackageSet packageSet,
        FletValidationPolicy validationPolicy,
        ref IReadOnlyList<FletProviderModuleInfo>? providerModules)
    {
        FletProjectPlatforms platforms = manifest?.Platforms ?? FletProjectPlatforms.None(SyntaxTree.Text.FilePath);
        // The (target, platform) pair code is generated for (§15.4.16): the platform itself on the native and web
        // targets, jvm:<platform> on the jvm.
        string compilationPlatform = host.Slot;
        FletPlatformSet targeted = platforms.TargetedFor(compilationPlatform);
        List<Diagnostic> manifestDiagnostics = [.. platforms.Warnings];
        if (platforms.TargetedTargets is { } listedTargets && !listedTargets.Contains(compilationPlatform))
        {
            DiagnosticBag untargeted = new();
            untargeted.Report(
                "FLET4103",
                $"This compilation is for the {FletPlatforms.TargetOfSlot(compilationPlatform)} target, which the " +
                "'targets' line does not list: add it, or build for a listed target.",
                platforms.Source,
                platforms.TargetsWord ?? new TextSpan(0, 0));
            return new FletCompilationResult(null, [.. manifestDiagnostics, .. untargeted]);
        }
        if (platforms.Targeted is { } listed && !listed.Contains(compilationPlatform))
        {
            DiagnosticBag untargeted = new();
            untargeted.Report(
                "FLET4103",
                $"This compilation is for {compilationPlatform}, which the 'platforms' line does not list " +
                $"({(listed.IsEmpty ? "no platform" : listed.ToString())}): add it, or build for a listed platform.",
                platforms.Source,
                platforms.PlatformsWord ?? new TextSpan(0, 0));
            return new FletCompilationResult(null, [.. manifestDiagnostics, .. untargeted]);
        }

        manifestDiagnostics.AddRange(FletCapabilityChecks.CheckNames(platforms, host));

        FletPlatformSelection selection = new(targeted, compilationPlatform, explicitTargets: platforms.Targeted is not null);
        FletPlatformPassResults passes = new(targeted);
        FletCompilationResult? primary = null;
        IReadOnlyList<FletProviderModuleInfo>? primaryProviders = null;
        string[] order = [compilationPlatform, .. targeted.Names.Where(name => name != compilationPlatform)];
        foreach (string platform in order)
        {
            selection.BeginPass(platform);
            IReadOnlyList<FletProviderModuleInfo>? passProviders = null;
            FletCompilationResult pass = CompilePlatform(
                host, manifest, projectSettings, packageSet, validationPolicy, selection, passes, ref passProviders);
            passes.Add(platform, selection.MapUses(pass.Diagnostics, TextOf));
            if (primary is null)
            {
                primary = pass;
                primaryProviders = passProviders;
            }
        }

        providerModules = primaryProviders;
        List<Diagnostic> diagnostics =
        [
            .. manifestDiagnostics,
            .. selection.Diagnostics.Items,
            .. passes.Merged(),
            .. FletCapabilityChecks.CheckUses(platforms, passes, targeted),
            .. passes.CheckArmTypes(selection)
        ];
        bool failed = diagnostics.Any(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error);
        return new FletCompilationResult(
            failed ? null : primary!.Module,
            diagnostics,
            primary!.Features,
            primary.ExtensionMetadata,
            primary.AppliedSuppressions);
    }

    /// <summary>Compiles the program of the platform <paramref name="selection"/> is on.</summary>
    private FletCompilationResult CompilePlatform(
        FletHost host,
        FletProjectManifest? manifest,
        FletProjectSettings projectSettings,
        FletPackageSet packageSet,
        FletValidationPolicy validationPolicy,
        FletPlatformSelection selection,
        FletPlatformPassResults passes,
        ref IReadOnlyList<FletProviderModuleInfo>? providerModules)
    {
        FletExtensionPipeline pipeline = new(packageSet, projectSettings, host.LoweringHandlers);
        DiagnosticBag loweringDiagnostics = new();

        // The entry of this platform's program: its per-platform file when it has one (§15.4.4), with the other
        // platforms' declarations and arms blanked out.
        SourceText entryText = SyntaxTree.Text;
        string entryPath = entryText.FilePath;
        // The compilation platform's program starts from the file given, as given (a language server passes the text
        // of an unsaved buffer); another platform's starts from that platform's file of the entry's module.
        if (selection.Platform != selection.CompilationPlatform && IsPhysicalSourceFile(entryPath))
        {
            string resolved = selection.ResolveEntryFile(Path.GetFullPath(entryPath), pipeline.ParseWithSyntaxes);
            if (!string.Equals(resolved, Path.GetFullPath(entryPath), StringComparison.Ordinal) && File.Exists(resolved))
                entryText = SourceText.From(File.ReadAllText(resolved, System.Text.Encoding.UTF8), resolved);
        }
        SourceText selectedEntry = selection.Select(entryText, pipeline.ParseWithSyntaxes);
        SyntaxTree entryTree = ReferenceEquals(selectedEntry, SyntaxTree.Text)
            ? pipeline.ReparseAndLowerEntry(SyntaxTree, loweringDiagnostics)
            : pipeline.ParseAndLower(selectedEntry, loweringDiagnostics);
        if (entryTree.Diagnostics.Count > 0)
            return new FletCompilationResult(null, entryTree.Diagnostics);
        if (loweringDiagnostics.Count > 0)
            return new FletCompilationResult(null, loweringDiagnostics.ToArray());

        // json.decode<T>: the entry again, with the decoders it asks for appended (FletJsonDecodeSynthesis).
        if (FletSourceSynthesis.GenerateForEntry(entryTree, host.BuildTarget) is { } decoders)
        {
            entryTree = pipeline.ParseAndLower(entryTree.Text.Append("\n" + decoders), loweringDiagnostics);
            if (loweringDiagnostics.Count > 0)
                return new FletCompilationResult(null, loweringDiagnostics.ToArray());
        }

        if (entryTree.Diagnostics.Count > 0)
            return new FletCompilationResult(null, entryTree.Diagnostics);

        SyntaxTree validationEntryTree = validationPolicy.IsEmpty ? entryTree : pipeline.ParseWithSyntaxes(selectedEntry);
        SourceModuleGraphResult graphResult = SourceModuleGraphBuilder.Build(
            entryTree,
            host,
            projectSettings,
            pipeline,
            selection,
            validationEntryTree: validationPolicy.IsEmpty ? null : validationEntryTree);
        providerModules = graphResult.Graph?.ProviderModules ?? graphResult.ProviderModules;
        if (!graphResult.IsSuccess)
        {
            // A module a language workbench lowered reports in the file the user wrote (FletSourceMap).
            FletCompilationResult failed = new(
                null,
                [.. FletSourceMap.RemapAll(graphResult.Diagnostics, graphResult.SourceMaps), .. pipeline.AllowDiagnostics,
                    .. validationPolicy.CheckSyntax(validationEntryTree)],
                graphResult.Graph?.Features,
                pipeline.Metadata);
            FletAnalyzerRunResult availableAnalysis = FletAnalyzerRunner.Run(
                host.Analyzers,
                [entryTree],
                pipeline.Suppressions
                    .Where(suppression => string.Equals(
                        suppression.FilePath, entryTree.Text.FilePath, StringComparison.Ordinal))
                    .ToArray(),
                tree => pipeline.CreateAnalyzerSnapshot(tree.Text),
                isLinkedSyntax: false);
            return failed.WithAnalyzerDiagnostics(availableAnalysis).WithValidationPolicy(validationPolicy);
        }

        passes.RecordUses(selection.Platform, graphResult.Graph!, host);
        BytecodeCompiler compiler = new(graphResult.Graph!, host, manifest?.Edition ?? FletEdition.Gradual)
        {
            TypeProbes = FletPlatformPassResults.ArmProbes(selection),
            ValidationPolicy = validationPolicy,
            SelectedPlatform = selection.Platform,
            ReportHints = ReportHints
        };
        FletCompilationResult compiled = compiler.Compile();
        passes.RecordTypes(compiler.ProbedTypes);
        FletCompilationResult result = new(
            compiled.Module,
            [.. FletSourceMap.RemapAll(compiled.Diagnostics, graphResult.SourceMaps), .. pipeline.AllowDiagnostics],
            compiled.Features,
            pipeline.Metadata);
        FletAnalyzerRunResult analysis = FletAnalyzerRunner.Run(
            host.Analyzers,
            graphResult.Graph!.Modules.Select(module => module.SyntaxTree).ToArray(),
            pipeline.Suppressions,
            tree => pipeline.CreateAnalyzerSnapshot(tree.Text),
            isLinkedSyntax: true);
        return result.WithAnalyzerDiagnostics(analysis).WithValidationPolicy(validationPolicy);
    }

    /// <summary>The text of a file a diagnostic points into, for reading the name it names.</summary>
    private SourceText? TextOf(string filePath)
    {
        if (string.Equals(filePath, SyntaxTree.Text.FilePath, StringComparison.Ordinal))
            return SyntaxTree.Text;
        if (_texts.TryGetValue(filePath, out SourceText? cached))
            return cached;
        SourceText? text = null;
        try
        {
            if (File.Exists(filePath))
                text = SourceText.From(File.ReadAllText(filePath, System.Text.Encoding.UTF8), filePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            text = null;
        }
        _texts[filePath] = text;
        return text;
    }

    private static bool IsPhysicalSourceFile(string filePath)
    {
        if (filePath.Length >= 2 && filePath[0] == '<' && filePath[^1] == '>')
            return false;

        return File.Exists(Path.GetFullPath(filePath));
    }
}
