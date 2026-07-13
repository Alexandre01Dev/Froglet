using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.ProjectSystem;

public sealed class FletProjectManifest
{
    public const string DefaultFileName = "froglet.fletproj";

    internal FletProjectManifest(
        string filePath,
        IReadOnlyList<FletAutoInclude> autoIncludes)
    {
        FilePath = filePath;
        AutoIncludes = autoIncludes.Select(include => include.ModuleName).ToArray();
        Includes = autoIncludes;
    }

    public string FilePath { get; }

    public IReadOnlyList<string> AutoIncludes { get; }

    internal IReadOnlyList<FletAutoInclude> Includes { get; }

    public static FletProjectManifestResult Discover(string sourceFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilePath);
        return FletProjectManifestLoader.Discover(sourceFilePath);
    }

    public static FletProjectManifestResult Parse(string text, string filePath = DefaultFileName)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return FletProjectManifestLoader.Parse(text, filePath);
    }
}

public sealed class FletProjectManifestResult
{
    internal FletProjectManifestResult(
        FletProjectManifest? manifest,
        IReadOnlyList<Diagnostic> diagnostics)
    {
        Manifest = manifest;
        Diagnostics = diagnostics;
    }

    public FletProjectManifest? Manifest { get; }

    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    public bool IsSuccess => Diagnostics.Count == 0;
}

internal sealed record FletAutoInclude(
    string ModuleName,
    SourceText Source,
    TextSpan Span);
