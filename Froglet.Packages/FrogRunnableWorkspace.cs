using System.Text;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>One package of a runnable example's closure: its exact version, the integrity the registry published, its archive.</summary>
public sealed record FrogRunnablePackage(string Name, string Version, string Integrity, byte[] Archive);

/// <summary>
/// The project a runnable example compiles in (frogpkg's "Run" button, docs pages): a folder with a manifest that
/// depends on every package of the example's closure at its exact version, a <c>frog.lock</c>, and each package
/// unpacked under <c>.frog/packages</c> — so <c>import json</c> resolves exactly as it does for an installed package,
/// with no change to the compiler. In the browser the folder lives in .NET's in-memory file system.
/// <para>
/// Each archive is checked against its published integrity first (a mismatch refuses the whole example, as
/// <c>frog install</c> refuses it), then unpacked by the same hostile-archive rules as an install. Only pure Froglet
/// packages run: one that declares a capability or a native library is refused with the reason
/// (<see cref="WhyNotRunnable"/>), since the playground host offers standard output and nothing else.
/// </para>
/// </summary>
public static class FrogRunnableWorkspace
{
    public const string EntryFileName = "main.flet";

    /// <summary>At most this many packages in one example's closure, and this many bytes of archives in all.</summary>
    public const int MaxPackages = 64;
    public const long MaxArchiveBytes = 32L * 1024 * 1024;

    /// <summary>
    /// Why a version cannot run in the playground, or null when it can: it declares a capability (network, files,
    /// processes, environment, native code) or native libraries, which the playground host does not offer.
    /// </summary>
    public static string? WhyNotRunnable(string name, FrogPublishedVersion version)
    {
        if (version.NativePlatforms is { Count: > 0 })
            return $"{name} {version.Version} ships native libraries, which a browser cannot load.";
        if (version.DeclaredCapabilities.Count > 0)
            return $"{name} {version.Version} needs {string.Join(", ", version.DeclaredCapabilities)}, which examples in the browser do not get.";
        return null;
    }

    /// <summary>
    /// Writes the example's project under <paramref name="root"/> (emptied first) and returns the path of its entry
    /// file, where the example's source goes. <paramref name="root"/> must be a folder only this workspace uses.
    /// <paramref name="hostModules"/> are host modules the project includes besides <c>std</c> (the runner's
    /// <c>io</c>, say): a project-governed build reaches nothing it does not include.
    /// </summary>
    public static string Prepare(string root, IReadOnlyList<FrogRunnablePackage> packages, IReadOnlyList<string>? hostModules = null)
    {
        ArgumentNullException.ThrowIfNull(packages);
        foreach (string module in hostModules ?? [])
        {
            if (!IsModuleName(module))
                throw new FrogPackageException($"Invalid host module name '{module}'.");
        }
        if (packages.Count is 0 or > MaxPackages)
            throw new FrogPackageException($"An example needs between 1 and {MaxPackages} packages.");
        if (packages.Sum(package => (long)package.Archive.Length) > MaxArchiveBytes)
            throw new FrogPackageException("The example's packages are too large to load in a page.");

        // Every archive verified before anything is written: a mismatch leaves nothing behind.
        Dictionary<string, (FrogRunnablePackage Package, FrogPublishedVersion Described)> verified = new(StringComparer.Ordinal);
        foreach (FrogRunnablePackage package in packages)
        {
            if (!FletPackageMetadata.IsValidName(package.Name) || !FletPackageMetadata.TryParseVersion(package.Version, out _))
                throw new FrogPackageException($"Invalid package '{package.Name}@{package.Version}'.");
            string actual = FrogArchive.Integrity(package.Archive);
            if (!string.Equals(actual, package.Integrity, StringComparison.Ordinal))
            {
                throw new FrogPackageException(
                    $"The integrity of {package.Name} {package.Version} does not match: the registry published " +
                    $"{Short(package.Integrity)}, the archive received is {Short(actual)}. Nothing was run.");
            }
            FrogPublishedVersion described = FrogFolderRegistry.Describe(package.Archive, out string name);
            if (name != package.Name || described.Version != package.Version)
                throw new FrogPackageException($"The archive of {package.Name} {package.Version} holds {name} {described.Version}.");
            if (WhyNotRunnable(name, described) is { } reason)
                throw new FrogPackageException(reason);
            if (!verified.TryAdd(name, (package, described)))
                throw new FrogPackageException($"{name} is listed twice.");
        }

        // Each package's dependencies must be in the closure, at a version their range accepts.
        foreach ((string name, (FrogRunnablePackage _, FrogPublishedVersion described)) in verified)
        {
            foreach ((string dependency, string range) in described.Dependencies)
            {
                if (!verified.TryGetValue(dependency, out var resolved) ||
                    !FletVersionRange.TryParse(range, out FletVersionRange? parsed) || parsed is null ||
                    !parsed.IsSatisfiedBy(resolved.Described.SemanticVersion))
                    throw new FrogPackageException($"{name} needs {dependency} {range}, which the example's packages do not provide.");
            }
        }

        string folder = Path.GetFullPath(root);
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        // The standard library, as any project includes it (a project-governed build reaches nothing it does not include).
        StringBuilder manifest = new("project example {\n    version = \"0.0.0\"\n    include std\n");
        foreach (string module in hostModules ?? [])
            manifest.Append("    include ").Append(module).Append('\n');
        manifest.Append("    dependencies {\n");
        List<FletLockedLibrary> locked = [];
        Dictionary<string, string> requires = new(StringComparer.Ordinal);
        foreach ((string name, (FrogRunnablePackage package, FrogPublishedVersion described)) in verified.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            // Every package of the closure is a direct dependency: an example may import any of them.
            manifest.Append("        ").Append(name).Append(" = ").Append(FletManifestMigration.Quote(package.Version)).Append('\n');
            requires[name] = package.Version;
            locked.Add(new FletLockedLibrary(name, package.Version, package.Integrity, described.Froglet,
                described.Dependencies.ToDictionary(pair => pair.Key, pair => verified[pair.Key].Package.Version, StringComparer.Ordinal)));
            FrogArchive.ExtractTo(package.Archive, FletPackageLayout.PackageDirectory(folder, name));
        }
        manifest.Append("    }\n}\n");
        File.WriteAllText(Path.Combine(folder, FletProjectManifest.DefaultFileName), manifest.ToString());
        File.WriteAllBytes(FletPackageLayout.LockPath(folder), new FletDependencyLock(requires, locked).ToBytes());
        string entry = Path.Combine(folder, EntryFileName);
        File.WriteAllText(entry, "");
        return entry;
    }

    private static bool IsModuleName(string name) =>
        name.Length is > 0 and <= 64 && name[0] is >= 'a' and <= 'z' &&
        name.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_');

    private static string Short(string integrity) => integrity.Length > 19 ? integrity[..19] + "…" : integrity;
}
