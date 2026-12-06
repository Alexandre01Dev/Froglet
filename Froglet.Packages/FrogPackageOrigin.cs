using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>Where a package of the graph is read from.</summary>
public enum FrogOriginKind
{
    /// <summary>The project's registry (<c>registry</c>, <c>--registry</c>, <c>FROG_REGISTRY</c> or the default one).</summary>
    Default,

    /// <summary>A registry <c>registries { }</c> names.</summary>
    Registry,

    /// <summary>A Git repository at a tag or commit.</summary>
    Git,

    /// <summary>A folder on this machine, read in place.</summary>
    Path
}

/// <summary>
/// The one source a package name is taken from. A name has exactly one origin in a graph: two requirements on it
/// from different origins are a conflict, never a fallback from one to the other — that fallback is how a public
/// package named like a private one gets installed in its place (dependency confusion).
/// </summary>
/// <param name="Kind">What kind of source.</param>
/// <param name="Name">For <see cref="FrogOriginKind.Registry"/>, the name the project gives the registry.</param>
/// <param name="Location">
/// The registry's address as the lock records it, the Git source's spelling, or the folder relative to the project
/// with '/' separators; null for <see cref="FrogOriginKind.Default"/>.
/// </param>
public sealed record FrogPackageOrigin(FrogOriginKind Kind, string? Name = null, string? Location = null)
{
    public static FrogPackageOrigin Default { get; } = new(FrogOriginKind.Default);

    public static FrogPackageOrigin Registry(string name, string address) => new(FrogOriginKind.Registry, name, address);

    public static FrogPackageOrigin Git(FletGitSource source) => new(FrogOriginKind.Git, null, source.Spec);

    public static FrogPackageOrigin Folder(string relative) => new(FrogOriginKind.Path, null, relative);

    /// <summary>For messages: <c>the registry 'work' (https://…)</c>, <c>the folder ../mylib</c>….</summary>
    public string Describe() => Kind switch
    {
        FrogOriginKind.Registry => $"the registry '{Name}' ({FletRegistryAddress.Redact(Location!)})",
        FrogOriginKind.Git => Location!,
        FrogOriginKind.Path => $"the folder {Location}",
        _ => "the default registry"
    };
}

/// <summary>
/// An index source that serves several origins (<see cref="FrogSourceRouter"/>). The resolver asks it for each
/// package at the origin its requirements agree on, and asks where each dependency of a version comes from.
/// </summary>
public interface IFrogRoutedIndexSource : IFrogIndexSource
{
    /// <summary>Where a dependency of the project comes from.</summary>
    FrogPackageOrigin OriginOf(FletProjectDependency root);

    /// <summary>The package's index at that origin, or null when the origin does not know it.</summary>
    Task<FrogPackageIndex?> GetIndexAsync(string name, FrogPackageOrigin origin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Where <paramref name="dependency"/> of <paramref name="package"/> <paramref name="version"/>, read from
    /// <paramref name="from"/>, comes from. Throws a <see cref="FrogPackageException"/> when the version names a
    /// registry the project does not declare.
    /// </summary>
    FrogPackageOrigin DependencyOrigin(string package, FrogPackageOrigin from, FrogPublishedVersion version, string dependency);
}
