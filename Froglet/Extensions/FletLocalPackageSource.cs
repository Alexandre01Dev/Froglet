namespace Froglet.Extensions;

/// <summary>
/// A source backed by explicitly supplied project-relative JSON paths or package directories.
/// Paths are re-read on every query so lock verification sees content changes. Symlinks below
/// the trusted project root are rejected. The host must prevent concurrent filesystem mutation.
/// </summary>
public sealed class FletLocalPackageSource : IFletPackageSource
{
    private readonly string _root;
    private readonly string[] _paths;

    public FletLocalPackageSource(string projectDirectory, IReadOnlyList<string> packagePaths)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        ArgumentNullException.ThrowIfNull(packagePaths);
        _root = Path.GetFullPath(projectDirectory);
        _paths = packagePaths.ToArray();
    }

    public IReadOnlyList<FletPackageCandidate> GetCandidates(string packageId)
    {
        List<FletPackageCandidate> candidates = [];
        foreach (string path in _paths)
        {
            FletPackageCandidate candidate = FletPackageResolver.ReadProjectCandidate(_root, path);
            FletPackageReadResult result = FletPackageSourceResolver.ReadCandidate(candidate);
            if (!result.IsSuccess)
                throw new FormatException($"Invalid package '{path}': {string.Join("; ", result.Errors)}");
            if (result.Package!.Id == packageId) candidates.Add(candidate);
        }
        return candidates;
    }
}
