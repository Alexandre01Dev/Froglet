using System.Text.Json;

namespace Froglet.LanguageServer.Engine;

/// <summary>One entity found in a scene file.</summary>
public sealed record SceneEntity(string Name, string SceneName, IReadOnlyList<string> ComponentTypes);

/// <summary>
/// What a FrogEngine Studio project contains, as far as an editor needs to know.
/// </summary>
/// <remarks>
/// This is the knowledge that makes the server irreplaceable: a generic language server can
/// tell you <c>find</c> takes a string, but only this one knows the strings that will actually
/// match something in your scene.
/// </remarks>
public sealed class StudioProject
{
    /// <summary>Files an <c>assetRoots</c> scan treats as assets.</summary>
    private static readonly string[] AssetExtensions =
    [
        ".png", ".jpg", ".jpeg", ".bmp", ".tga", ".gif",
        ".wav", ".ogg", ".mp3",
        ".ttf", ".otf",
        ".glsl", ".vert", ".frag",
        ".obj", ".gltf", ".glb",
    ];

    private StudioProject(
        string manifestPath,
        string name,
        IReadOnlyList<string> assets,
        IReadOnlyList<SceneEntity> entities,
        IReadOnlyList<string> componentTypes,
        IReadOnlyDictionary<string, IReadOnlyList<string>> propertiesByComponent)
    {
        ManifestPath = manifestPath;
        Directory = Path.GetDirectoryName(manifestPath) ?? ".";
        Name = name;
        Assets = assets;
        Entities = entities;
        ComponentTypes = componentTypes;
        PropertiesByComponent = propertiesByComponent;
    }

    /// <summary>Absolute path of the <c>.frogproj</c> file.</summary>
    public string ManifestPath { get; }

    /// <summary>The directory the manifest sits in; every asset path is relative to it.</summary>
    public string Directory { get; }

    /// <summary>The project's display name.</summary>
    public string Name { get; }

    /// <summary>Asset paths, relative to <see cref="Directory"/>, with forward slashes.</summary>
    public IReadOnlyList<string> Assets { get; }

    /// <summary>Every named entity across every scene of the project.</summary>
    public IReadOnlyList<SceneEntity> Entities { get; }

    /// <summary>Component type names seen in the scenes, short form and fully qualified.</summary>
    public IReadOnlyList<string> ComponentTypes { get; }

    /// <summary>Property names, keyed by the component that carries them.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> PropertiesByComponent { get; }

    /// <summary>Whether an asset path exists in the project.</summary>
    /// <remarks>
    /// Answered from the file system, never from the cached listing. Existence is a question
    /// about the disk right now: consulting the list made a deleted asset keep passing until
    /// something unrelated invalidated the cache, so the diagnostic that should have appeared
    /// the moment the file went away simply never did.
    /// </remarks>
    public bool HasAsset(string relativePath)
    {
        string normalised = Normalise(relativePath).Replace('/', Path.DirectorySeparatorChar);

        try
        {
            return File.Exists(Path.Combine(Directory, normalised));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
            // A path the file system cannot even express is certainly not an asset.
            return false;
        }
    }

    /// <summary>
    /// Finds and loads the project governing a source file, or <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// Walks upward from the file, exactly as the Froglet manifest discovery does, so a script
    /// deep inside <c>Scripts/</c> still finds the project it belongs to.
    /// </remarks>
    public static StudioProject? Discover(string sourceFilePath) =>
        FindManifest(sourceFilePath) is { } path ? Load(path) : null;

    internal static string? FindManifest(string sourceFilePath)
    {
        try
        {
            DirectoryInfo? directory = new FileInfo(Path.GetFullPath(sourceFilePath)).Directory;

            while (directory is not null)
            {
                FileInfo[] manifests = directory.GetFiles("*.frogproj");
                if (manifests.Length > 0)
                    return manifests[0].FullName;

                directory = directory.Parent;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or NotSupportedException)
        {
            // No project is a normal state — a loose .flet file has none — and an unreadable
            // one must not stop the rest of the server working.
        }

        return null;
    }

    /// <summary>Loads a project from its manifest path.</summary>
    public static StudioProject? Load(string manifestPath)
    {
        try
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(manifestPath)) ?? ".";
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = manifest.RootElement;

            string name = root.TryGetProperty("name", out JsonElement nameElement)
                ? nameElement.GetString() ?? Path.GetFileNameWithoutExtension(manifestPath)
                : Path.GetFileNameWithoutExtension(manifestPath);

            List<string> assets = CollectAssets(root, directory);
            (List<SceneEntity> entities, SortedSet<string> components,
                Dictionary<string, SortedSet<string>> properties) = CollectScenes(directory);

            return new StudioProject(
                Path.GetFullPath(manifestPath),
                name,
                assets,
                entities,
                components.ToArray(),
                properties.ToDictionary(
                    pair => pair.Key,
                    pair => (IReadOnlyList<string>)pair.Value.ToArray(),
                    StringComparer.Ordinal));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or JsonException or ArgumentException)
        {
            ServerLog.Warning($"could not read the Studio project '{manifestPath}': {exception.Message}");
            return null;
        }
    }

    private static List<string> CollectAssets(JsonElement manifest, string directory)
    {
        List<string> assets = [];
        List<string> roots = [];

        if (manifest.TryGetProperty("assetRoots", out JsonElement rootsElement)
            && rootsElement.ValueKind == JsonValueKind.Array)
        {
            roots.AddRange(rootsElement.EnumerateArray()
                .Select(entry => entry.GetString())
                .Where(entry => !string.IsNullOrWhiteSpace(entry))!);
        }

        if (roots.Count == 0)
            roots.Add(".");

        foreach (string root in roots)
        {
            string absolute = Path.GetFullPath(Path.Combine(directory, root));
            if (!System.IO.Directory.Exists(absolute))
                continue;

            foreach (string file in System.IO.Directory.EnumerateFiles(absolute, "*", SearchOption.AllDirectories))
            {
                if (!AssetExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                    continue;

                assets.Add(Normalise(Path.GetRelativePath(directory, file)));
            }
        }

        return assets.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
    }

    private static (List<SceneEntity>, SortedSet<string>, Dictionary<string, SortedSet<string>>) CollectScenes(
        string directory)
    {
        List<SceneEntity> entities = [];
        SortedSet<string> components = new(StringComparer.Ordinal);
        Dictionary<string, SortedSet<string>> properties = new(StringComparer.Ordinal);

        foreach (string scene in System.IO.Directory
                     .EnumerateFiles(directory, "*.frogscene", SearchOption.AllDirectories))
        {
            ReadScene(scene, entities, components, properties);
        }

        return (entities, components, properties);
    }

    private static void ReadScene(
        string scenePath,
        List<SceneEntity> entities,
        SortedSet<string> components,
        Dictionary<string, SortedSet<string>> properties)
    {
        try
        {
            using JsonDocument scene = JsonDocument.Parse(File.ReadAllText(scenePath));
            if (!scene.RootElement.TryGetProperty("entities", out JsonElement entityArray)
                || entityArray.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            string sceneName = Path.GetFileNameWithoutExtension(scenePath);

            foreach (JsonElement entity in entityArray.EnumerateArray())
            {
                List<string> entityComponents = [];

                if (entity.TryGetProperty("components", out JsonElement componentArray)
                    && componentArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement component in componentArray.EnumerateArray())
                    {
                        if (!component.TryGetProperty("$type", out JsonElement typeElement))
                            continue;

                        string? qualified = typeElement.GetString();
                        if (string.IsNullOrWhiteSpace(qualified))
                            continue;

                        // Both forms are offered: scripts are written with the short name, and
                        // the qualified one is what the scene file stores.
                        string shortName = qualified[(qualified.LastIndexOf('.') + 1)..];
                        components.Add(shortName);
                        components.Add(qualified);
                        entityComponents.Add(shortName);

                        if (component.TryGetProperty("properties", out JsonElement propertyBag)
                            && propertyBag.ValueKind == JsonValueKind.Object)
                        {
                            if (!properties.TryGetValue(shortName, out SortedSet<string>? names))
                                properties[shortName] = names = new SortedSet<string>(StringComparer.Ordinal);

                            foreach (JsonProperty property in propertyBag.EnumerateObject())
                                names.Add(property.Name);
                        }
                    }
                }

                if (entity.TryGetProperty("name", out JsonElement nameElement)
                    && nameElement.GetString() is { Length: > 0 } entityName)
                {
                    entities.Add(new SceneEntity(entityName, sceneName, entityComponents));
                }
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            ServerLog.Warning($"could not read the scene '{scenePath}': {exception.Message}");
        }
    }

    private static string Normalise(string path) => path.Replace('\\', '/').TrimStart('.', '/');
}
