using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>
/// What every registry requires of a published package, checked by <c>frog publish</c> before it sends anything and
/// again by the registry (folder or server) on the archive it receives, so the two never disagree:
/// <list type="bullet">
/// <item>a <c>license</c> line;</item>
/// <item>for repackaged code — a package that ships native binaries or C/C++/Rust sources, which are someone else's
/// code — at least one <c>upstream &lt;source-url&gt; &lt;version&gt;</c> line;</item>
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

    /// <summary>Throws the first rule <paramref name="package"/> breaks; <paramref name="files"/> are its archive paths.</summary>
    public static void Validate(FletPackageMetadata package, IReadOnlyList<string> files)
    {
        string name = package.Name ?? "the package";
        if (package.License is null)
        {
            throw new FrogPackageException(
                $"'{name}' does not state its license, and a registry only accepts packages that do.",
                "Add a 'license' line to froglet.fletproj with an SPDX identifier, for example 'license MIT'.");
        }

        string? foreign = ForeignCodeExample(package, files);
        if (foreign is not null && package.Upstreams.Count == 0)
        {
            throw new FrogPackageException(
                $"'{name}' ships {foreign}, which is repackaged code, but does not say where it comes from.",
                "Add 'upstream <source-url> <version>' to froglet.fletproj, for example " +
                "'upstream https://sqlite.org/2024/sqlite-amalgamation-3460000.zip 3.46.0'.");
        }

        if ((foreign is not null || package.Upstreams.Count > 0) && !HasLicenseFile(files))
        {
            throw new FrogPackageException(
                $"'{name}' repackages upstream code but carries no license file: the upstream license must travel with it.",
                "Put the upstream's LICENSE (or COPYING) file at the package root, next to froglet.fletproj.");
        }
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
