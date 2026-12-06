using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.ProjectSystem.Bundled;

namespace Froglet.Registry;

/// <summary>
/// The packages that ship with Froglet (Docs/DESIGN-BUNDLED-PACKAGES.md §7), as the registry shows them. They are read
/// from the catalog embedded in the Froglet.dll the registry runs on, so a deploy shows the toolchain of its own build;
/// nothing imports them over the network and nobody publishes them. They are never in the store, so nothing that
/// serves an archive (downloads, sizes, hashes, signatures, yanks, dependents) ever sees one.
/// </summary>
public sealed class BundledPackages
{
    private readonly FletBundledCatalog _catalog;

    public BundledPackages(FletBundledCatalog catalog, string frogletVersion)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentException.ThrowIfNullOrWhiteSpace(frogletVersion);
        _catalog = catalog;
        FrogletVersion = frogletVersion;
    }

    /// <summary>The packages of this build's toolchain, at its release's version.</summary>
    public static BundledPackages Shipped { get; } = new(FletBundledCatalog.Shipped, FrogVersion.Text);

    /// <summary>The Froglet release they ship with: their version, the same for all.</summary>
    public string FrogletVersion { get; }

    /// <summary>Every bundled package, by name.</summary>
    public IReadOnlyList<FletBundledPackage> All => _catalog.Packages;

    /// <summary>The bundled package called <paramref name="name"/>, or null.</summary>
    public FletBundledPackage? Find(string name) => _catalog.Find(name);

    /// <summary>
    /// Whether <paramref name="name"/> is under an owner only the toolchain has (<c>std</c>, <c>froglet</c>): never a
    /// registry package, whether or not this release ships one of that name.
    /// </summary>
    public static bool IsToolchainName(string name)
    {
        // FletPackageNaming.OwnerOf refuses these owners for everyone else's names, so the owner is read here.
        int dot = name.IndexOf('.');
        return dot > 0 && FletPackageNaming.IsLanguageOwner(name[..dot]) &&
               name[(dot + 1)..].Split('.').All(segment => FletPackageNaming.IsSegment(segment));
    }

    /// <summary>The packages matching every word of <paramref name="query"/>; none for an empty query.</summary>
    public IReadOnlyList<FletBundledPackage> Search(string query) =>
        string.IsNullOrWhiteSpace(query) ? [] : _catalog.Search(query);

    /// <summary>The packages of an owner (<c>std</c> or <c>froglet</c>).</summary>
    public IReadOnlyList<FletBundledPackage> OfOwner(string owner) =>
        All.Where(package => package.Owner == owner).ToList();

    /// <summary>A file of a package, or null.</summary>
    public string? File(FletBundledPackage package, string path) => _catalog.ReadFile(package.Name, path);

    /// <summary>The line a program writes to use the package, or null when there is nothing to write.</summary>
    public static string? IncludeLine(FletBundledPackage package) => package switch
    {
        { Kind: not FletBundledPackageKind.Library } => null,
        { Modules: ["std"] } => null,
        _ => "include " + package.Modules[0],
    };

    /// <summary>How a program gets the package, in one sentence (what <c>frog add</c> says of it too).</summary>
    public static string HowToUse(FletBundledPackage package) => package switch
    {
        { Kind: not FletBundledPackageKind.Library } => "It is part of the language in every project.",
        { Modules: ["std"] } => "Its module std is included in every file.",
        _ => $"include {package.Modules[0]} works in every project.",
    };

    /// <summary>What the v2 API says of a package (§7.2): never an archive, a size, a hash or a download count.</summary>
    public Dictionary<string, object?> Entry(FletBundledPackage package) => new()
    {
        ["name"] = package.Name,
        ["bundled"] = true,
        ["owner"] = package.Owner,
        ["kind"] = package.Kind.ToString().ToLowerInvariant(),
        ["froglet"] = FrogletVersion,
        ["latest"] = FrogletVersion,
        ["description"] = package.Description,
        ["license"] = package.License,
        ["keywords"] = package.Keywords,
        ["capabilities"] = package.Capabilities,
        ["platforms"] = package.Platforms,
        ["tiers"] = package.Tiers,
        ["modules"] = package.Modules,
        ["aliases"] = package.Aliases,
        ["include"] = IncludeLine(package),
        ["page"] = "/packages/" + package.Name,
        ["docs"] = Docs.BundledDocs.Url(package.Name, FrogletVersion),
    };

    /// <summary>What v1 answers for a toolchain name: frog explains it, an older frog fails as for any unknown name.</summary>
    public byte[] V1Refusal(string name) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
    {
        ["error"] = Find(name) is null
            ? $"'{name}' is a name only Froglet's own packages take; no package of that name ships with Froglet {FrogletVersion}."
            : $"{name} ships with Froglet {FrogletVersion}: nothing to install.",
        ["bundled"] = Find(name) is not null,
        ["froglet"] = FrogletVersion,
    });
}
