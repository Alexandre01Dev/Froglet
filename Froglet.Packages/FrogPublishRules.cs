using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>
/// What every registry requires of a published package, checked by <c>frog publish</c> before it sends anything and
/// again by the registry (folder or server) on the archive it receives, so the two never disagree:
/// <list type="bullet">
/// <item>a <c>license</c> entry;</item>
/// <item>for repackaged code — a package that ships native binaries or C/C++/Rust sources, which are someone else's
/// code — at least one <c>upstream { url = …, version = … }</c> entry;</item>
/// <item>for a package with an <c>upstream</c>, the upstream licence itself: a <c>LICENSE</c> (or <c>LICENCE</c>,
/// <c>COPYING</c>, any extension) file at the package root.</item>
/// </list>
/// </summary>
public static class FrogPublishRules
{
    private static readonly string[] ForeignCodeExtensions =
    [
        ".c", ".h", ".cc", ".cpp", ".cxx", ".hpp", ".hh", ".hxx", ".m", ".mm", ".rs",
        ".dylib", ".so", ".dll", ".a", ".lib", ".o", ".obj", ".wasm"
    ];

    private static readonly string[] LicenseFilePrefixes = ["LICENSE", "LICENCE", "COPYING", "UNLICENSE"];

    /// <summary>
    /// Every command the package declares names an exported function of one of its modules, taking nothing or the
    /// arguments and returning <c>Int</c> or nothing: read with the parser, so a broken command is refused at
    /// publish rather than at someone's install.
    /// </summary>
    public static void ValidateCommands(FletPackageMetadata package, byte[] archive, string sourcesPrefix = "")
    {
        string name = package.Name ?? "the package";
        if (package.Commands.Count == 0)
            return;
        string shortName = FletPackageNaming.ShortName(name);
        foreach (FletPackageCommand command in package.Commands)
        {
            string path = sourcesPrefix + (command.ModulePath.Length == 0
                ? shortName + ".flet"
                : shortName + "/" + command.ModulePath.Replace('.', '/') + ".flet");
            string? source = FrogArchive.TryReadEntryText(archive, path, 4 << 20);
            if (source is null)
            {
                throw new FrogPackageException(
                    $"The command '{command.Name}' of '{name}' names {command.Function}, but the package has no file {path}.",
                    $"Fix its line in the commands block of {FletProjectManifest.DefaultFileName}: <command> = <module>.<function>.");
            }
            if (FrogToolEntry.Parameters(source, path, command.FunctionName, out _, out string? refusal) < 0)
            {
                throw new FrogPackageException($"The command '{command.Name}' of '{name}' cannot run: {refusal}.",
                    "A command's function is exported, takes nothing or the arguments (args: List<String>), and returns Int (the exit code) or nothing.");
            }
        }
    }

    /// <summary>Throws the first rule <paramref name="package"/> breaks; <paramref name="files"/> are its archive paths.</summary>
    public static void Validate(FletPackageMetadata package, IReadOnlyList<string> files,
        IReadOnlySet<string>? versionlessFolders = null)
    {
        string name = package.Name ?? "the package";
        if (package.License is null)
        {
            throw new FrogPackageException(
                $"'{name}' does not state its license, and a registry only accepts packages that do.",
                $"Add a license to {FletProjectManifest.DefaultFileName} with an SPDX identifier, for example license = \"MIT\".");
        }

        if (package.IsPack)
        {
            // A pack has no code (Docs/DESIGN-PACKS.md §5); its members are checked against the registry it goes to.
            // An empty one loads (frog new makes one, frog add fills it) but is not published.
            if (package.Dependencies.Count == 0)
            {
                throw new FrogPackageException($"'{name}' is a pack that brings no package yet.",
                    $"Add the packages it brings first: frog add <owner.name> (each is written in its packages {{ }}).");
            }
            FrogPackRules.ValidateFiles(package, files);
            return;
        }

        string? foreign = ForeignCodeExample(package, files);
        if (foreign is not null && package.Upstreams.Count == 0)
        {
            throw new FrogPackageException(
                $"'{name}' ships {foreign}, which is repackaged code, but does not say where it comes from.",
                $"Add where it comes from to {FletProjectManifest.DefaultFileName}, for example " +
                "upstream { url = \"https://sqlite.org/2024/sqlite-amalgamation-3460000.zip\", version = \"3.46.0\" }.");
        }

        if ((foreign is not null || package.Upstreams.Count > 0) && !HasLicenseFile(files))
        {
            throw new FrogPackageException(
                $"'{name}' repackages upstream code but carries no license file: the upstream license must travel with it.",
                $"Put the upstream's LICENSE (or COPYING) file at the package root, next to {FletProjectManifest.DefaultFileName}.");
        }

        ValidateNatives(package, files, name);

        if (package.Dependencies.FirstOrDefault(dependency => dependency.Git is not null) is { } git)
        {
            throw new FrogPackageException(
                $"'{name}' depends on '{git.Name}' from a Git repository ({git.Git!.Spec}); a registry package depends only " +
                "on registry packages, so everything it needs comes from the registry and is checked by it.",
                $"Publish '{git.Name}' to the registry and depend on a version range, or let users take '{name}' from Git too.");
        }

        if (package.Dependencies.FirstOrDefault(dependency => dependency.Path is not null) is { } path)
        {
            throw new FrogPackageException(
                $"'{name}' depends on '{path.Name}' from the folder {path.Path}, which exists only on this machine; a " +
                "registry package depends only on registry packages." +
                (versionlessFolders?.Contains(path.Name) == true
                    ? $" Its {FletProjectManifest.DefaultFileName} declares no 'version' either: frog reads it as " +
                      $"{FletPathDependencies.ImplicitVersion}, which no registry takes."
                    : ""),
                $"Publish '{path.Name}' too and depend on a version range, for example {path.Name} = \"^1.0\".");
        }

        foreach (FletProjectDependency named in package.Dependencies.Where(dependency => dependency.Registry is not null))
        {
            if (!package.Registries.TryGetValue(named.Registry!, out string? address) || !FrogRegistryAddress.IsHttp(address))
            {
                throw new FrogPackageException(
                    $"'{name}' takes '{named.Name}' from the registry '{named.Registry}' ({address ?? "not declared"}), which is not " +
                    "an http(s) registry; a registry package's dependencies come from registries its users can reach.",
                    $"Publish '{named.Name}' to an HTTP registry and name that one in registries {{ }}.");
            }
        }
    }

    /// <summary>
    /// The native-library rules: a package that ships, downloads or builds native code declares the <c>ffi</c>
    /// capability (its users then see it granted); a downloaded file comes from an <c>https</c> URL — the loopback
    /// form is for local mirrors and tests, never for other machines; and every declared source folder, file and
    /// crate is in the archive.
    /// </summary>
    private static void ValidateNatives(FletPackageMetadata package, IReadOnlyList<string> files, string name)
    {
        if (!package.HasNativeCode)
            return;
        if (!package.Capabilities.Contains(FletCapabilities.Ffi, StringComparer.Ordinal))
        {
            throw new FrogPackageException(
                $"'{name}' carries native code but does not declare the '{FletCapabilities.Ffi}' capability.",
                $"Add 'capabilities {FletCapabilities.Ffi}' to the project block of {FletProjectManifest.DefaultFileName}: whoever adds the package then sees that it " +
                "runs native code.");
        }
        foreach (FletNativeDownload download in package.NativeDownloads)
        {
            if (!download.Url.StartsWith("https://", StringComparison.Ordinal))
            {
                throw new FrogPackageException(
                    $"'{name}' downloads '{download.Name}' ({download.Platform}) from {download.Url}, which only this machine " +
                    "can reach: a published package downloads over https.",
                    "Upload the file somewhere public over https (a CI release, for example) and use that URL.");
            }
        }
        foreach (FletNativeSource source in package.NativeSources)
        {
            string folder = source.Folder + "/";
            if (!files.Any(file => file.StartsWith(folder, StringComparison.Ordinal)))
                throw new FrogPackageException($"'{name}' declares the source folder '{source.Folder}' for '{source.Name}', but it is not in the package.");
            if (source.Kind == FletNativeSourceKind.Cargo && !files.Contains(folder + "Cargo.toml", StringComparer.Ordinal))
                throw new FrogPackageException($"'{name}' declares the Rust crate '{source.Folder}' for '{source.Name}', but it has no Cargo.toml.");
            foreach (string file in source.Files)
            {
                if (!files.Contains(folder + file, StringComparer.Ordinal))
                    throw new FrogPackageException($"'{name}' lists '{folder + file}' for '{source.Name}', but the file is not in the package.");
            }
        }
    }

    /// <summary>
    /// The registry each dependency of a published package comes from, when it names one: dependency → normalised URL,
    /// recorded in the index (<see cref="FrogPublishedVersion.Registries"/>) so that installers look for it there only.
    /// Null when every dependency comes from the package's own registry.
    /// </summary>
    public static IReadOnlyDictionary<string, string>? DependencyRegistries(FletPackageMetadata package)
    {
        SortedDictionary<string, string> registries = new(StringComparer.Ordinal);
        foreach (FletProjectDependency dependency in package.Dependencies.Where(dependency => dependency.Registry is not null))
        {
            if (package.Registries.TryGetValue(dependency.Registry!, out string? address) &&
                FrogRegistryAddress.Normalize(address, out _) is { } normal)
                registries[dependency.Name] = normal;
        }
        return registries.Count == 0 ? null : registries;
    }

    /// <summary>Whether a package root holds a license file (<c>LICENSE</c>, <c>LICENSE.md</c>, <c>COPYING</c>…).</summary>
    public static bool HasLicenseFile(IEnumerable<string> files) =>
        files.Any(file => !file.Contains('/') &&
                          LicenseFilePrefixes.Any(prefix => file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));

    /// <summary>A file or declaration that marks the package as repackaged code, described for a message, or null.</summary>
    public static string? ForeignCodeExample(FletPackageMetadata package, IEnumerable<string> files)
    {
        if (package.NativeLibraries.Count > 0)
            return $"the native library file '{package.NativeLibraries[0].Path}'";
        if (package.NativeDownloads.Count > 0)
            return $"the native library downloaded from {package.NativeDownloads[0].Url}";
        if (package.NativeSources.Count > 0)
            return $"the native sources of '{package.NativeSources[0].Name}' ({package.NativeSources[0].Folder})";
        string? file = files.FirstOrDefault(IsForeignCodeFile);
        return file is null ? null : $"'{file}'";
    }

    private static bool IsForeignCodeFile(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        return ForeignCodeExtensions.Any(extension => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) ||
               name.Contains(".so.", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Package names a reader could take for one another — the typosquatting rule of the registries. Two different
/// names are confusable when they are equal once underscores are dropped and <c>0</c>/<c>1</c> read as <c>o</c>/<c>l</c>
/// (<c>my_json</c>, <c>myjson</c>, <c>js0n</c>); or one is a typo of the other: two adjacent letters swapped, one letter
/// added, dropped or doubled, when the longer has at least four characters (<c>jsno</c>, <c>jsonn</c>, <c>htp</c>); or
/// one letter replaced when both have at least five (<c>colors</c>, <c>colprs</c>). Shorter substitutions are how
/// distinct words differ (<c>path</c>, <c>math</c>), so they are allowed.
/// </summary>
public static class FrogNames
{
    public const int TypoMinimumLength = 4;
    public const int SubstitutionMinimumLength = 5;

    public static bool AreConfusable(string first, string second)
    {
        if (string.Equals(first, second, StringComparison.Ordinal))
            return false;
        if (Skeleton(first) == Skeleton(second))
            return true;
        int longer = Math.Max(first.Length, second.Length);
        int shorter = Math.Min(first.Length, second.Length);
        if (longer < TypoMinimumLength)
            return false;
        if (first.Length == second.Length)
        {
            return IsAdjacentSwap(first, second) ||
                   (shorter >= SubstitutionMinimumLength && Differences(first, second) == 1);
        }
        return longer - shorter == 1 && IsOneInsertion(first.Length > second.Length ? first : second,
            first.Length > second.Length ? second : first);
    }

    private static string Skeleton(string name) =>
        new(name.Where(character => character != '_')
            .Select(character => character switch { '0' => 'o', '1' => 'l', _ => character })
            .ToArray());

    private static bool IsAdjacentSwap(string first, string second)
    {
        int index = 0;
        while (index < first.Length && first[index] == second[index])
            index++;
        return index + 1 < first.Length &&
               first[index] == second[index + 1] && first[index + 1] == second[index] &&
               first.AsSpan(index + 2).SequenceEqual(second.AsSpan(index + 2));
    }

    private static int Differences(string first, string second)
    {
        int count = 0;
        for (int index = 0; index < first.Length; index++)
        {
            if (first[index] != second[index])
                count++;
        }
        return count;
    }

    private static bool IsOneInsertion(string longer, string shorter)
    {
        int index = 0;
        while (index < shorter.Length && longer[index] == shorter[index])
            index++;
        return longer.AsSpan(index + 1).SequenceEqual(shorter.AsSpan(index));
    }
}
