namespace Froglet.ProjectSystem.Bundled;

/// <summary>What a bundled package brings (Docs/DESIGN-BUNDLED-PACKAGES.md §3).</summary>
public enum FletBundledPackageKind
{
    /// <summary>Modules a program imports or includes: <c>std.dom</c>, <c>std.sync</c>.</summary>
    Library,

    /// <summary>A syntax or a source-module provider: files of another language become Froglet modules.</summary>
    Syntax,

    /// <summary>Lowering handlers that language-feature packages name; nothing to import.</summary>
    Feature
}

/// <summary>
/// The roles a C# type plays in a bundled package's <c>implementation</c> block. Each names the interface the type
/// implements, so a test can check the manifest against the assemblies that ship.
/// </summary>
public static class FletBundledRoles
{
    /// <summary>An <c>IFletModule</c>: natives the virtual machine and typed IL call.</summary>
    public const string Module = "module";

    /// <summary>An <c>IFletGeneratedModuleProvider</c>: Froglet source served as a module.</summary>
    public const string Generated = "generated";

    /// <summary>An <c>IFletSourceModuleProvider</c>: files of another language included as modules.</summary>
    public const string Provider = "provider";

    /// <summary>An <c>IFletLoweringHandler</c> that feature packages name.</summary>
    public const string Lowering = "lowering";

    /// <summary>Every role, in the order the manifest documents them.</summary>
    public static IReadOnlyList<string> All { get; } = [Module, Generated, Provider, Lowering];
}

/// <summary>
/// One package that ships with the Froglet toolchain: its manifest, read by <see cref="FletBundledManifestReader"/>,
/// and the files of its folder under <c>Bundled/</c>.
/// </summary>
public sealed class FletBundledPackage
{
    internal FletBundledPackage(
        string name,
        FletBundledPackageKind kind,
        string description,
        string license,
        IReadOnlyList<string> keywords,
        IReadOnlyList<string> capabilities,
        IReadOnlyList<string> platforms,
        IReadOnlyList<string> tiers,
        IReadOnlyList<string> modules,
        IReadOnlyList<string> internalModules,
        IReadOnlyList<string> aliases,
        IReadOnlyDictionary<string, IReadOnlyList<string>> implementation,
        IReadOnlyList<string> files)
    {
        Name = name;
        Kind = kind;
        Description = description;
        License = license;
        Keywords = keywords;
        Capabilities = capabilities;
        Platforms = platforms;
        Tiers = tiers;
        Modules = modules;
        InternalModules = internalModules;
        Aliases = aliases;
        Implementation = implementation;
        Files = files;
    }

    /// <summary>The package name, <c>owner.name</c> with the owner <c>std</c> or <c>froglet</c>.</summary>
    public string Name { get; }

    /// <summary>The owner: <c>std</c> or <c>froglet</c>.</summary>
    public string Owner => Name[..Name.IndexOf('.')];

    public FletBundledPackageKind Kind { get; }

    public string Description { get; }

    public string License { get; }

    public IReadOnlyList<string> Keywords { get; }

    /// <summary>What its code reaches outside the program (<see cref="FletCapabilities"/>), in documented order.</summary>
    public IReadOnlyList<string> Capabilities { get; }

    /// <summary>The platforms it exists on, as written; empty for everywhere.</summary>
    public IReadOnlyList<string> Platforms { get; }

    /// <summary>
    /// The compilers that take it (<see cref="FletBundledTiers"/>), in their order; empty when the manifest does not say
    /// (a language piece runs at compile time, on none of them).
    /// </summary>
    public IReadOnlyList<string> Tiers { get; }

    /// <summary>The module paths a program imports or includes.</summary>
    public IReadOnlyList<string> Modules { get; }

    /// <summary>Modules the package uses itself and that are not meant to be included by name.</summary>
    public IReadOnlyList<string> InternalModules { get; }

    /// <summary>Earlier import paths of its one module (<see cref="Modules"/> has exactly one then), still resolved.</summary>
    public IReadOnlyList<string> Aliases { get; }

    /// <summary>The C# types behind it, by role (<see cref="FletBundledRoles"/>).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Implementation { get; }

    /// <summary>The paths of its files relative to its folder, with <c>/</c>, in ordinal order.</summary>
    public IReadOnlyList<string> Files { get; }

    /// <summary>
    /// The package's language extension, a file of its folder (<c>extension = "froglet-package.json"</c>), or null: the
    /// keywords and lowering it brings, with its <c>"syntaxLevel"</c> (FROGLET_SPEC.md §15.1, "Library syntax").
    /// </summary>
    public string? Extension { get; init; }

    /// <summary>
    /// The extension read by the catalog: installed in every compilation, its syntax active as its level and the
    /// project's <c>syntax</c> lists say. Null without <see cref="Extension"/>.
    /// </summary>
    public Extensions.FletPackage? LanguagePackage { get; internal set; }

    /// <summary>The C# types playing one role, or none.</summary>
    public IReadOnlyList<string> TypesFor(string role) =>
        Implementation.TryGetValue(role, out IReadOnlyList<string>? types) ? types : [];

    /// <summary>Whether a module path is one of this package's, an internal one or an alias.</summary>
    public bool Claims(string moduleName) =>
        Modules.Contains(moduleName, StringComparer.Ordinal)
        || InternalModules.Contains(moduleName, StringComparer.Ordinal)
        || Aliases.Contains(moduleName, StringComparer.Ordinal);

    public override string ToString() => Name;
}

/// <summary>
/// The tiers a bundled package's <c>tiers</c> key names (Docs/DESIGN-BUNDLED-PACKAGES.md §3): the compilers that take
/// a program using it. <c>vm</c> is the bytecode VM, <c>il</c> typed IL on .NET, <c>c</c> native C, <c>web</c> JavaScript.
/// </summary>
public static class FletBundledTiers
{
    /// <summary>Every tier, in the order pages list them.</summary>
    public static IReadOnlyList<string> All { get; } = ["vm", "il", "c", "web"];

    public static bool IsKnown(string tier) => All.Contains(tier, StringComparer.Ordinal);

    /// <summary>The tiers in <see cref="All"/>'s order, each once.</summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string> tiers)
    {
        HashSet<string> wanted = new(tiers, StringComparer.Ordinal);
        return All.Where(wanted.Contains).ToArray();
    }

    /// <summary>A tier as a page names it: <c>VM</c>, <c>typed IL</c>, <c>native C</c>, <c>web</c>.</summary>
    public static string Label(string tier) => tier switch
    {
        "vm" => "VM",
        "il" => "typed IL",
        "c" => "native C",
        "web" => "web",
        _ => tier,
    };

    /// <summary>A package's tiers in words, or what to say when its manifest names none.</summary>
    public static string Describe(FletBundledPackage package) =>
        package.Tiers.Count > 0 ? string.Join(", ", package.Tiers.Select(Label))
        : package.Kind == FletBundledPackageKind.Library ? "not stated yet"
        : "compile time";
}
