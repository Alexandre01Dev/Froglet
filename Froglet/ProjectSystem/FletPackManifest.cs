namespace Froglet.ProjectSystem;

/// <summary>
/// The rules of a pack's manifest (Docs/DESIGN-PACKS.md §1): a package with no code whose <c>packages { }</c> block
/// names the packages it brings, each by its full <c>owner.name</c> and a version range. A pack carries nothing that
/// runs or builds, so it owns no module namespace and reaches nothing by itself.
/// </summary>
public static class FletPackManifest
{
    /// <summary>A pack's manifest holds what a pack cannot, or a project's holds a pack's <c>packages { }</c>.</summary>
    public const string Code = "FLET1749";

    /// <summary>The block of a pack's members: <c>packages { owner.name = "^1.0.0" }</c>.</summary>
    public const string PackagesKey = "packages";

    /// <summary>The most packages one pack brings.</summary>
    public const int MaxMembers = 64;

    /// <summary>How many packs deep a chain of packs may go (a pack that brings a pack that brings a pack…).</summary>
    public const int MaxNesting = 4;

    /// <summary>
    /// The settings a pack may hold, as lowered entries name them: what describes it, its <c>capabilities</c> (the union
    /// of its members', a bound they may not exceed), and its members (<c>dependency</c>, lowered from <c>packages</c>).
    /// </summary>
    public static readonly IReadOnlySet<string> AllowedKeywords = new HashSet<string>(StringComparer.Ordinal)
    {
        FletManifestSyntax.PackHeader, "name", "version", "froglet", "description", "license", "author", "repository",
        "homepage", "keywords", "registry", "capabilities", "dependency"
    };

    /// <summary>Why <paramref name="keyword"/> has no place in a pack, or null when it has one.</summary>
    public static string? Refusal(string keyword) =>
        AllowedKeywords.Contains(keyword)
            ? null
            : keyword switch
            {
                "include" or "startup" or "feature" or "package" =>
                    $"A pack has no code: '{keyword}' has no place in it. Put the code in a package, and bring that package.",
                "native" or "upstream" =>
                    $"A pack carries no native code: '{keyword}' belongs in the package that ships the library.",
                "forbid" =>
                    "'forbid' is a project's choice for itself and its dependencies; a pack cannot make it for its users.",
                _ => $"'{keyword}' has no place in a pack, which only describes itself and lists the packages it brings."
            };

    /// <summary>Why <paramref name="name"/> cannot be a pack's member, or null when it can.</summary>
    public static string? MemberRefusal(string name, string range)
    {
        if (FletPackageNaming.Classify(name) != FletPackageNaming.Kind.Qualified)
        {
            return $"A pack names each package in full, owner first ('frogengine.{name}' rather than '{name}'): an old " +
                   "name is an alias that will go away.";
        }
        if (range.StartsWith("git+", StringComparison.Ordinal))
            return "A pack brings published packages only: a Git source is not one.";
        return null;
    }
}
