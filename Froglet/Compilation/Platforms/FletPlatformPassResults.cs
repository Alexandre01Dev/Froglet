using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation.Platforms;

/// <summary>A use of a native module that stands for a device capability, in one platform's program.</summary>
internal sealed record FletCapabilityUse(string Module, string Capability, SourceText Text, TextSpan Anchor, string Platform);

/// <summary>A call of <c>std.permissions</c>, whose first argument names a device capability (FLET4205).</summary>
internal sealed record FletPermissionCall(ExpressionSyntax? Argument, SourceText Text, TextSpan Call, string Platform);

/// <summary>
/// What the passes of one compilation found (FROGLET_SPEC.md §15.4.3): each platform's diagnostics, merged so that one
/// found in several programs is reported once with the platforms it holds on; the modules standing for device
/// capabilities each program uses; and the types of the <c>when platform</c> arms each program kept.
/// </summary>
internal sealed class FletPlatformPassResults(FletPlatformSet targeted)
{
    private readonly List<(Diagnostic Diagnostic, FletPlatformSet Platforms)> _merged = [];
    private readonly Dictionary<(string, string, int, int, string, FletDiagnosticSeverity), int> _index = [];
    private readonly Dictionary<(string File, int Start), string> _armTypes = [];

    /// <summary>The device-capability modules the programs use.</summary>
    public List<FletCapabilityUse> Uses { get; } = [];

    /// <summary>The <c>std.permissions</c> calls the programs make.</summary>
    public List<FletPermissionCall> PermissionCalls { get; } = [];

    /// <summary>Adds one platform's diagnostics.</summary>
    public void Add(string platform, IEnumerable<Diagnostic> diagnostics)
    {
        FletPlatformSet set = FletPlatformSet.Of(platform);
        foreach (Diagnostic diagnostic in diagnostics)
        {
            (string, string, int, int, string, FletDiagnosticSeverity) key = (diagnostic.Code, diagnostic.FilePath,
                diagnostic.Span.Start, diagnostic.Span.Length, diagnostic.Message, diagnostic.Severity);
            if (_index.TryGetValue(key, out int at))
            {
                _merged[at] = (_merged[at].Diagnostic, _merged[at].Platforms.Union(set));
                continue;
            }
            _index[key] = _merged.Count;
            _merged.Add((diagnostic, set));
        }
    }

    /// <summary>Every diagnostic once, naming its platforms when it holds on some targeted platforms only.</summary>
    public IEnumerable<Diagnostic> Merged() =>
        _merged.Select(entry => FletPlatformDiagnostics.WithPlatforms(entry.Diagnostic, entry.Platforms, targeted));

    /// <summary>Records what one platform's program uses: device-capability modules and <c>std.permissions</c> calls.</summary>
    public void RecordUses(string platform, SourceModuleGraph graph, FletHost host)
    {
        foreach (SourceModule module in graph.Modules)
        {
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (ResolvedModuleImport import in module.Imports)
            {
                string? moduleName = import.NativeFunction?.ModuleName ?? import.NativeEvent?.ModuleName;
                if (moduleName is null || import.IsAutomatic || !seen.Add(moduleName) ||
                    !host.TryGetModuleInfo(moduleName, out FletModuleInfo? info) ||
                    info!.Capability is not { } capability || !FletDeviceCapabilities.IsDeviceCapability(capability))
                    continue;
                SourceText text = module.SyntaxTree.Text;
                Uses.Add(new FletCapabilityUse(moduleName, capability, text, AnchorOf(text, import.Span, moduleName), platform));
            }
            CollectPermissionCalls(module.SyntaxTree, platform);
        }
    }

    /// <summary>The module path inside an include or import: where FLET4202 points.</summary>
    private static TextSpan AnchorOf(SourceText text, TextSpan statement, string moduleName)
    {
        string source = text.GetText(statement);
        int at = source.IndexOf(moduleName, StringComparison.Ordinal);
        return at < 0 ? statement : new TextSpan(statement.Start + at, moduleName.Length);
    }

    private void CollectPermissionCalls(SyntaxTree tree, string platform)
    {
        IncludeDeclarationSyntax? include = tree.Root.Statements
            .Select(statement => statement as IncludeDeclarationSyntax)
            .FirstOrDefault(candidate => candidate?.ModuleQualifiedName == StandardLibrary.Permissions.StandardPermissionsModule.Name);
        if (include is null)
            return;
        string? alias = include.Alias?.Text;
        foreach (SyntaxNode node in tree.Root.DescendantsAndSelf())
        {
            if (node is not CallExpressionSyntax call)
                continue;
            bool named = call.Target switch
            {
                MemberAccessExpressionSyntax { Receiver: NameExpressionSyntax receiver, NameToken.Text: "status" or "request" }
                    => alias is not null && receiver.IdentifierToken.Text == alias,
                NameExpressionSyntax { IdentifierToken.Text: "status" or "request" } => alias is null,
                _ => false
            };
            if (named)
                PermissionCalls.Add(new FletPermissionCall(call.Arguments.FirstOrDefault(), tree.Text, call.Span, platform));
        }
    }

    // ---- when platform values ----------------------------------------------------------------------------------

    /// <summary>Where the arms of every value-form <c>when platform</c> start: the expressions whose types are compared.</summary>
    public static IReadOnlySet<(string File, int Start)>? ArmProbes(FletPlatformSelection selection)
    {
        HashSet<(string, int)> probes = [];
        foreach (FletPlatformFile file in selection.Files)
        {
            foreach (IWhenPlatformSyntax when in file.ValueWhens)
            {
                foreach (WhenPlatformArmSyntax arm in when.Arms)
                {
                    if (arm.Value is { } value)
                        probes.Add((file.Text.FilePath, value.Span.Start));
                }
            }
        }
        return probes.Count == 0 ? null : probes;
    }

    /// <summary>Records the arm types one program's compilation inferred.</summary>
    public void RecordTypes(IReadOnlyDictionary<(string File, int Start), string> types)
    {
        foreach (((string, int) key, string type) in types)
            _armTypes.TryAdd(key, type);
    }

    /// <summary>FLET1299 for a value-form <c>when platform</c> whose arms, each kept by its platforms' program, differ in type.</summary>
    public IEnumerable<Diagnostic> CheckArmTypes(FletPlatformSelection selection)
    {
        foreach (FletPlatformFile file in selection.Files)
        {
            foreach (IWhenPlatformSyntax when in file.ValueWhens)
            {
                string? first = null;
                int firstLine = 0;
                foreach (WhenPlatformArmSyntax arm in when.Arms)
                {
                    if (arm.Value is not { } value ||
                        !_armTypes.TryGetValue((file.Text.FilePath, value.Span.Start), out string? type) ||
                        type == Runtime.FletTypeFacts.Any)
                        continue;
                    if (first is null)
                    {
                        first = type;
                        firstLine = file.Text.GetPosition(value.Span.Start).Line;
                        continue;
                    }
                    if (type == first)
                        continue;
                    TextPosition position = file.Text.GetPosition(value.Span.Start);
                    yield return new Diagnostic(
                        "FLET1299",
                        $"The arms of a 'when platform' value have one type: '{first}' at line {firstLine}, '{type}' here.",
                        file.Text.FilePath,
                        value.Span,
                        position);
                    break;
                }
            }
        }
    }
}

/// <summary>
/// The checks of the <c>capability</c> lines (FROGLET_SPEC.md §15.4.8) that need the host or the programs: the names
/// (FLET4201), the device-capability modules used without their line (FLET4202), the lines no module needs
/// (FLET4203), and the <c>std.permissions</c> arguments (FLET4205).
/// </summary>
internal static class FletCapabilityChecks
{
    /// <summary>FLET4201: a requested name that is neither a device capability nor one the host registered.</summary>
    public static IEnumerable<Diagnostic> CheckNames(FletProjectPlatforms platforms, FletHost host)
    {
        DiagnosticBag diagnostics = new();
        foreach (FletCapabilityRequest request in platforms.Capabilities)
        {
            // net, fs, fs-read and env are Froglet's own run-time grants (FletRuntimeGrants), whatever the host registers.
            if (request.IsDevice || host.HostCapabilities.Contains(request.Name, StringComparer.Ordinal) ||
                FletRuntimeGrants.Names.Contains(request.Name, StringComparer.Ordinal))
                continue;
            string? nearest = FletPlatforms.Nearest(
                request.Name,
                FletDeviceCapabilities.All.Select(capability => capability.Name).Concat(host.HostCapabilities)
                    .Concat(FletRuntimeGrants.Names),
                maximumDistance: Math.Max(2, request.Name.Length / 3));
            diagnostics.Report(
                "FLET4201",
                nearest is null
                    ? $"'{request.Name}' is not a capability: neither a device capability nor one this host registers."
                    : $"'{request.Name}' is not a capability; did you mean '{nearest}'?",
                platforms.Source,
                request.NameSpan);
        }
        return diagnostics;
    }

    /// <summary>FLET4202, FLET4203 and FLET4205, over the uses every targeted platform's program made.</summary>
    public static IEnumerable<Diagnostic> CheckUses(
        FletProjectPlatforms platforms,
        FletPlatformPassResults passes,
        FletPlatformSet targeted)
    {
        HashSet<string> requested = new(
            platforms.Capabilities.Where(request => request.IsDevice).SelectMany(request => FletDeviceCapabilities.Implied(request.Name)),
            StringComparer.Ordinal);

        List<Diagnostic> diagnostics = [];
        foreach (var group in passes.Uses
                     .Where(use => !requested.Contains(use.Capability))
                     .GroupBy(use => (use.Text.FilePath, use.Anchor.Start, use.Anchor.Length, use.Module, use.Capability)))
        {
            FletCapabilityUse use = group.First();
            FletPlatformSet where = FletPlatformSet.Empty;
            foreach (FletCapabilityUse each in group)
                where = where.Union(FletPlatformSet.Of(each.Platform));
            TextPosition position = use.Text.GetPosition(use.Anchor.Start);
            Diagnostic diagnostic = new(
                "FLET4202",
                $"'{use.Module}' uses {FletDeviceCapabilities.Find(use.Capability)?.Summary ?? use.Capability}: add " +
                $"'capability {use.Capability} \"<why your app uses it>\"' to {FletProjectManifest.DefaultFileName}.",
                use.Text.FilePath,
                use.Anchor,
                position);
            diagnostics.Add(FletPlatformDiagnostics.WithPlatforms(diagnostic, where, targeted));
        }

        HashSet<string> used = new(passes.Uses.Select(use => use.Capability), StringComparer.Ordinal);
        foreach (FletCapabilityRequest request in platforms.Capabilities)
        {
            if (FletDeviceCapabilities.Find(request.Name) is not { StoodForByModules: true } device ||
                FletDeviceCapabilities.Implied(request.Name).Any(used.Contains) ||
                passes.PermissionCalls.Any(call => LiteralOf(call.Argument) == request.Name))
                continue;
            DiagnosticBag warning = new();
            warning.Report(
                "FLET4203",
                $"'capability {device.Name}' is requested, but no module the programs use reaches {device.Summary}: " +
                "remove the line, or it will be shown to users and stores for nothing.",
                platforms.Source,
                request.NameSpan);
            diagnostics.AddRange(warning.Select(item => item with { Severity = FletDiagnosticSeverity.Warning }));
        }

        HashSet<(string, int)> reported = [];
        foreach (FletPermissionCall call in passes.PermissionCalls)
        {
            string? literal = LiteralOf(call.Argument);
            if (literal is not null && requested.Contains(literal))
                continue;
            TextSpan span = call.Argument?.Span ?? call.Call;
            if (!reported.Add((call.Text.FilePath, span.Start)))
                continue;
            string message = literal is null
                ? "A std.permissions call names its capability with a string literal, so that what the program may ask " +
                  "is written in its manifest."
                : FletDeviceCapabilities.IsDeviceCapability(literal)
                    ? $"'{literal}' is not requested by {FletProjectManifest.DefaultFileName}: add 'capability {literal} \"<why your app uses it>\"'."
                    : $"'{literal}' is not a device capability.";
            diagnostics.Add(new Diagnostic("FLET4205", message, call.Text.FilePath, span, call.Text.GetPosition(span.Start)));
        }
        return diagnostics;
    }

    private static string? LiteralOf(ExpressionSyntax? argument) =>
        argument is LiteralExpressionSyntax { Value: string text } ? text : null;
}
