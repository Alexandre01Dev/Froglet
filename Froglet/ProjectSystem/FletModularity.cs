using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Text;
using Froglet.StandardLibrary.Data;
using Froglet.Workbench;

namespace Froglet.ProjectSystem;

/// <summary>Project-owned spellings, module defaults and language declarations.</summary>
public sealed class FletModularity
{
    internal Dictionary<string, string> Languages { get; } = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _datasets = new(StringComparer.Ordinal);

    /// <summary>Names available for unquoted dataset includes in this project.</summary>
    public IEnumerable<string> DatasetNames => _datasets.Keys;

    /// <summary>A named data module is rooted at the manifest and only resolves to a data language.</summary>
    public static string? DatasetPath(FletProjectManifest? project, string name)
    {
        if (project is null || !project.Modularity._datasets.TryGetValue(name, out string? relative))
            return null;
        if (!project.Modularity.Languages.TryGetValue(Path.GetExtension(relative), out var language) ||
            !DataFormats.IsLanguage(language))
            throw new ArgumentException($"Dataset '{name}' requires a mapped data language.");
        return ProjectInclude(project.FilePath, relative, project);
    }

    internal Dictionary<string, string> Keywords { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, string> Replacements { get; } = new(StringComparer.Ordinal);
    internal bool Shader { get; private set; }

    internal bool DeclaresSyntax(string name) =>
        Keywords.ContainsKey(name) || Languages.ContainsKey("." + name) || Languages.ContainsValue(name) || DataFormats.IsLanguage(name);

    internal void Read(string[] parts, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        if (parts is ["profile", "shader"] && !Shader)
        {
            Shader = true;
            return;
        }
        if (parts is [var kind, var key, var value])
        {
            bool valid = kind switch
            {
                "datasets" => FletPackageNames.IsIdentifier(key) && !FletCoreKeywords.IsKeyword(key) &&
                    !Path.IsPathRooted(value) && !value.Contains(':') && value.Split('/', '\\').All(p => p is not ("" or "." or "..")) &&
                    _datasets.TryAdd(key, value),
                "languages" => FletPackageNames.IsIdentifier(key) && key.ToLowerInvariant() is not ("flet" or "fletx" or "fletproj" or "fleti" or "pad") &&
                    (DataFormats.IsLanguage(value) || value.EndsWith(".fgram", StringComparison.Ordinal)) && !Path.IsPathRooted(value) &&
                    !value.Contains(':') && value.Split('/', '\\').All(p => p is not ("" or "." or "..")) &&
                    Languages.TryAdd("." + key, value),
                "rename" => FletPackageNames.IsIdentifier(key) && !FletCoreKeywords.IsKeyword(key) &&
                    FletCoreKeywords.IsKeyword(value) && Keywords.TryAdd(key, value),
                "replace" => FletPackageNames.IsModuleName(key) && FletPackageNames.IsModuleName(value) &&
                    key != value && Replacements.TryAdd(key, value),
                _ => false
            };
            if (valid)
                return;
        }
        diagnostics.Report("FLET1763", $"Invalid or duplicate '{parts[0]}' setting. Use languages {{ calc = \"calc.fgram\" }}, " +
            "datasets { stock = \"items.csv\" }, rename { si = if }, replace { allocator = arena } or profile = shader.", source, span);
    }

    /// <summary>File suffixes to advertise to editors of this project.</summary>
    public IEnumerable<string> LanguageExtensions => Languages.Keys;

    /// <summary>Additional spellings and the core keywords they stand for.</summary>
    public IEnumerable<KeyValuePair<string, string>> KeywordAliases => Keywords;

    public bool Maps(string path) => Languages.ContainsKey(Path.GetExtension(path));

    /// <summary>Readers available without a project mapping.</summary>
    public static IReadOnlyList<string> DataLanguages => DataFormats.Languages;

    /// <summary>Resolve a mapped path include for tools, confined to regular files under the project.</summary>
    public static string? ProjectInclude(string importer, string relative, FletProjectManifest? project, string? reader = null)
    {
        if (Path.IsPathRooted(relative) || relative.Contains(':') ||
            !(reader is null ? project?.Modularity.Maps(relative) == true : DataFormats.IsLanguage(reader)))
            return null;
        string root = Path.GetDirectoryName(Path.GetFullPath(project?.FilePath ?? importer))!;
        string path = Path.GetFullPath(relative, Path.GetDirectoryName(Path.GetFullPath(importer))!);
        FletPackageResolver.EnsureNoLinks(root, path);
        return path;
    }

    /// <summary>Resolve the project mapping without searching the process's language registry.</summary>
    public static WorkbenchLanguageEntry? LanguageFor(string path, FletProjectManifest? manifest, string? reader = null)
    {
        string extension = Path.GetExtension(path);
        if (reader is not null)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(manifest?.FilePath ?? path))!;
            return DataFormats.IsLanguage(reader)
                ? new WorkbenchLanguageEntry(reader, folder, Path.Combine(folder, reader), [extension])
                : null;
        }
        if (manifest is null || !manifest.Modularity.Languages.TryGetValue(extension, out string? grammar))
            return null;
        string root = Path.GetDirectoryName(Path.GetFullPath(manifest.FilePath))!;
        string file = Path.GetFullPath(grammar, root);
        if (DataFormats.IsLanguage(grammar))
            return new WorkbenchLanguageEntry(grammar, root, file, [extension]);
        FletPackageResolver.EnsureNoLinks(root, file);
        return new WorkbenchLanguageEntry(Path.GetFileNameWithoutExtension(file), Path.GetDirectoryName(file)!, file, [extension]);
    }
}
