using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>
/// Where a package's modules sit inside its folder or archive: under the <c>sources</c> folder its project.pad names
/// (<c>sources = "src"</c>), else at its root. The compiler reads an installed or folder package the same way
/// (<see cref="FletInstalledPackage.SourceDirectory"/>), so packing, documenting and running commands follow it too.
/// </summary>
public static class FrogPackageSources
{
    /// <summary>The '/'-separated prefix of the module files in an archive: <c>"src/"</c>, or <c>""</c>.</summary>
    public static string Prefix(FletProjectManifest? manifest)
    {
        string? folder = manifest?.SourcesFolder?.Replace('\\', '/').Trim();
        while (folder is not null && folder.StartsWith("./", StringComparison.Ordinal))
            folder = folder[2..];
        folder = folder?.TrimEnd('/');
        return string.IsNullOrEmpty(folder) || folder == "." ? "" : folder + "/";
    }

    /// <summary>The folder holding the modules of the package unpacked or kept in <paramref name="packageFolder"/>.</summary>
    public static string Folder(string packageFolder)
    {
        if (!FletProjectManifest.ExistsIn(packageFolder))
            return packageFolder;
        string path = FletProjectManifest.PathIn(packageFolder);
        FletProjectManifestResult read = FletProjectManifest.ParsePackageManifest(File.ReadAllText(path), path);
        string prefix = read.IsSuccess ? Prefix(read.Manifest) : "";
        return prefix.Length == 0 ? packageFolder : Path.GetFullPath(Path.Combine(packageFolder, prefix));
    }
}
