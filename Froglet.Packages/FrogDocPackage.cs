using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>A refusal of a documentation package, with its code (<c>FD0xx</c>) and a message meant for the publisher.</summary>
public sealed class FrogDocPackageException(string code, string message)
    : FrogPackageException($"The documentation package is invalid ({code}): {message}", "Run 'frog doc' to see what frog publishes, and fix docs/.")
{
    public string Code { get; } = code;
}

/// <summary>One page of a documentation package: its path under <c>docs/</c>, its title and its Markdown.</summary>
public sealed record FrogDocPage(string Path, string Title, string Markdown);

/// <summary>One example shipped with the docs: a path under <c>docs/</c>, a title, the text.</summary>
public sealed record FrogDocExample(string Path, string Title, string Text);

/// <summary>A module of the API reference, as <c>api.json</c> (frog-docs' common model) gives it.</summary>
public sealed record FrogDocApiModule(string Id, string Name, string? Doc, IReadOnlyList<string> Items);

/// <summary>One symbol of the API reference.</summary>
public sealed record FrogDocSymbol(
    string Id, string Name, string QualifiedName, string Kind, string? Signature, string? Summary, string? Doc,
    IReadOnlyList<(string Name, string? Type, string? Doc)> Params, string? Returns, IReadOnlyList<string> Children,
    string? Parent, string? SourcePath, int? Line)
{
    /// <summary>The module the symbol belongs to, set once the reference is linked.</summary>
    public string? Module { get; init; }
}

/// <summary>
/// The documentation package of a library (the user's decision, 02/12: frogpkg reads and shows it, frog-docs no longer
/// renders a site for it). It travels in the <c>.frogpkg</c> under <c>docs/</c>:
/// <list type="bullet">
/// <item><c>docs/frogdoc.json</c> — the format, the package, the pages in navigation order, the API file, examples;</item>
/// <item>the pages, Markdown (<c>.md</c>), with one extension: a link to a symbol, <c>[text](sym:json.quote)</c> or
/// <c>[`json.quote`]</c>;</item>
/// <item><c>docs/api.json</c> — the symbols in frog-docs' common model (<c>frog-docs-model/1</c>);</item>
/// <item>examples, optional.</item>
/// </list>
/// The format is frog-docs' (<c>FORMAT.md</c>, thread docs-frogpkg); until its v0 is published this follows the shape
/// agreed there, as <see cref="FormatName"/>. Reading treats the package as hostile: every bound fails closed with a
/// code (<see cref="FrogDocPackageException"/>), no path leaves <c>docs/</c>, nothing is rendered here.
/// </summary>
public sealed partial record FrogDocPackage(
    string Name,
    string Version,
    IReadOnlyList<FrogDocPage> Pages,
    IReadOnlyList<FrogDocApiModule> Modules,
    IReadOnlyDictionary<string, FrogDocSymbol> Symbols,
    byte[]? ApiJson,
    IReadOnlyList<FrogDocExample> Examples,
    IReadOnlyDictionary<string, byte[]> Images)
{
    public const string Folder = "docs/";
    public const string ManifestName = "frogdoc.json";
    public const string FormatName = "frogdoc/0";

    public const int MaxPages = 500;
    public const int MaxPageBytes = 512 * 1024;
    public const int MaxManifestBytes = 256 * 1024;
    public const int MaxApiBytes = 8 * 1024 * 1024;
    public const int MaxSymbols = 20_000;
    public const int MaxExamples = 200;
    public const int MaxExampleBytes = 64 * 1024;
    public const int MaxImages = 200;
    public const int MaxImageBytes = 2 * 1024 * 1024;
    public const long MaxTotalBytes = 24L * 1024 * 1024;
    public const int MaxTitle = 200;

    /// <summary>Image types a package may ship and pages may show; never SVG, which can carry script.</summary>
    public static readonly IReadOnlyDictionary<string, string> ImageTypes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp",
    };

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$")]
    private static partial Regex Segment();

    /// <summary>Whether <paramref name="path"/> (relative to <c>docs/</c>) is one a package may use.</summary>
    public static bool IsValidPath(string? path) =>
        path is { Length: > 0 and <= 300 } && path.Split('/') is { Length: <= 8 } segments &&
        segments.All(segment => Segment().IsMatch(segment) && segment is not ("." or ".."));

    // ───────────────────────────── building (frog doc, frog publish) ─────────────────────────────

    /// <summary>
    /// The files frog adds to the archive under <c>docs/</c>: <c>api.json</c> from the sources (always regenerated),
    /// <c>frogdoc.json</c> unless the project writes its own, and <c>index.md</c> from the README when the project
    /// has no <c>docs/index.md</c>. Pages are the project's <c>docs/**/*.md</c>; examples its <c>docs/examples/*</c>.
    /// Keys are archive paths (<c>docs/api.json</c>).
    /// </summary>
    public static IReadOnlyDictionary<string, byte[]> Build(string projectDirectory)
    {
        string root = Path.GetFullPath(projectDirectory);
        FrogDocModel model = FrogDocModel.FromDirectory(root);
        SortedDictionary<string, byte[]> generated = new(StringComparer.Ordinal) { [Folder + "api.json"] = model.ToJson() };
        IReadOnlyList<string> files = FrogArchive.ListFiles(root);
        bool hasIndex = files.Contains(Folder + "index.md");
        if (!hasIndex && model.Readme is not null)
            generated[Folder + "index.md"] = Encoding.UTF8.GetBytes(model.Readme);
        if (files.Contains(Folder + ManifestName))
            return generated; // the project orders its own pages; frog publish still validates them

        List<(string Path, string Title)> pages = [];
        if (hasIndex || model.Readme is not null)
        {
            string text = hasIndex ? File.ReadAllText(Path.Combine(root, "docs", "index.md")) : model.Readme!;
            pages.Add(("index.md", TitleOf(text, model.Name)));
        }
        foreach (string file in files.Where(file => file.StartsWith(Folder, StringComparison.Ordinal) && file.EndsWith(".md", StringComparison.Ordinal) &&
                                                    file != Folder + "index.md" && !file.StartsWith(Folder + "examples/", StringComparison.Ordinal)))
        {
            string relative = file[Folder.Length..];
            pages.Add((relative, TitleOf(File.ReadAllText(Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar))),
                Path.GetFileNameWithoutExtension(relative))));
        }
        List<string> examples = files.Where(file => file.StartsWith(Folder + "examples/", StringComparison.Ordinal))
            .Select(file => file[Folder.Length..]).ToList();

        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("format", FormatName);
            writer.WriteStartObject("package");
            writer.WriteString("name", model.Name);
            writer.WriteString("version", model.Version);
            writer.WriteEndObject();
            writer.WriteStartArray("pages");
            foreach ((string path, string title) in pages)
            {
                writer.WriteStartObject();
                writer.WriteString("path", path);
                writer.WriteString("title", title);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteString("api", "api.json");
            writer.WriteStartArray("examples");
            foreach (string example in examples)
            {
                writer.WriteStartObject();
                writer.WriteString("path", example);
                writer.WriteString("title", Path.GetFileNameWithoutExtension(example));
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        generated[Folder + ManifestName] =
            Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n");
        return generated;
    }

    /// <summary>A page's title: its first <c># heading</c>, else the fallback.</summary>
    internal static string TitleOf(string markdown, string fallback)
    {
        foreach (string line in markdown.Split('\n').Take(50))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
                return Clip(trimmed[2..].Trim());
        }
        return Clip(fallback);

        static string Clip(string text) => text.Length > MaxTitle ? text[..MaxTitle] : text;
    }

    // ───────────────────────────── reading (frog publish, the registry) ─────────────────────────────

    /// <summary>
    /// The documentation package inside an archive, validated; null when the archive has no <c>docs/frogdoc.json</c>
    /// (a package from a frog that predates documentation packages).
    /// </summary>
    public static FrogDocPackage? FromArchive(byte[] archive)
    {
        Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
        IReadOnlyDictionary<string, string> texts = FrogArchive.ReadTextEntries(archive,
            path => path.StartsWith(Folder, StringComparison.Ordinal) && !ImageTypes.ContainsKey(Path.GetExtension(path)),
            path => path == Folder + "api.json" ? MaxApiBytes : path == Folder + ManifestName ? MaxManifestBytes : MaxPageBytes,
            MaxTotalBytes);
        if (!texts.ContainsKey(Folder + ManifestName))
            return null;
        foreach ((string path, string text) in texts)
            files[path[Folder.Length..]] = Encoding.UTF8.GetBytes(text);
        foreach ((string path, byte[] bytes) in FrogArchive.ReadBinaryEntries(archive,
                     path => path.StartsWith(Folder, StringComparison.Ordinal) && ImageTypes.ContainsKey(Path.GetExtension(path)),
                     MaxImageBytes, MaxTotalBytes))
            files[path[Folder.Length..]] = bytes;
        return Parse(files);
    }

    /// <summary>Validates a package from its files, keyed by their path under <c>docs/</c>.</summary>
    public static FrogDocPackage Parse(IReadOnlyDictionary<string, byte[]> files) => Parse(files, null);

    /// <summary>
    /// Validates the docs of a package that ships with Froglet (Docs/DESIGN-BUNDLED-PACKAGES.md §8): its name is under
    /// a toolchain owner (<c>std</c>, <c>froglet</c>), which no published package may take, and its API's modules are
    /// the ones its manifest claims (<c>std.core</c>'s is <c>std</c>), not names under the package's own.
    /// </summary>
    public static FrogDocPackage ParseBundled(IReadOnlyDictionary<string, byte[]> files, IReadOnlyCollection<string> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        return Parse(files, modules);
    }

    /// <summary>Whether a name is a toolchain package's: <c>std.x</c> or <c>froglet.x</c>, segments as any name's.</summary>
    public static bool IsToolchainName(string? name)
    {
        int dot = name?.IndexOf('.') ?? -1;
        return dot > 0 && FletPackageNaming.IsLanguageOwner(name![..dot]) &&
               name[(dot + 1)..].Split('.').All(segment => FletPackageNaming.IsSegment(segment));
    }

    private static FrogDocPackage Parse(IReadOnlyDictionary<string, byte[]> files, IReadOnlyCollection<string>? bundledModules)
    {
        if (!files.TryGetValue(ManifestName, out byte[]? manifestBytes))
            throw new FrogDocPackageException("FD001", $"there is no docs/{ManifestName}.");
        if (manifestBytes.Length > MaxManifestBytes)
            throw new FrogDocPackageException("FD005", $"docs/{ManifestName} is over {MaxManifestBytes / 1024} KiB.");
        if (files.Sum(pair => (long)pair.Value.Length) > MaxTotalBytes)
            throw new FrogDocPackageException("FD005", $"docs/ is over {MaxTotalBytes / (1024 * 1024)} MiB.");
        JsonDocument manifest;
        try
        {
            manifest = JsonDocument.Parse(manifestBytes, new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (JsonException exception)
        {
            throw new FrogDocPackageException("FD002", $"docs/{ManifestName} is not JSON: {exception.Message}");
        }
        using (manifest)
        {
            JsonElement root = manifest.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new FrogDocPackageException("FD002", $"docs/{ManifestName} must be an object.");
            string format = String(root, "format", required: true)!;
            if (format != FormatName)
                throw new FrogDocPackageException("FD003", $"unknown format '{Short(format)}' (this registry reads {FormatName}).");
            JsonElement package = Property(root, "package", JsonValueKind.Object, required: true);
            string name = String(package, "name", required: true)!;
            string version = String(package, "version", required: true)!;
            bool validName = bundledModules is null ? FletPackageMetadata.IsValidName(name) : IsToolchainName(name);
            if (!validName || !FletPackageMetadata.TryParseVersion(version, out _))
                throw new FrogDocPackageException("FD002", "package.name or package.version is not a valid package name and version.");

            List<FrogDocPage> pages = [];
            HashSet<string> seen = new(StringComparer.Ordinal);
            JsonElement pageList = Property(root, "pages", JsonValueKind.Array, required: true);
            if (pageList.GetArrayLength() > MaxPages)
                throw new FrogDocPackageException("FD005", $"more than {MaxPages} pages.");
            foreach (JsonElement page in pageList.EnumerateArray())
            {
                if (page.ValueKind != JsonValueKind.Object)
                    throw new FrogDocPackageException("FD002", "each page is an object { path, title }.");
                string path = String(page, "path", required: true)!;
                if (!IsValidPath(path) || !path.EndsWith(".md", StringComparison.Ordinal))
                    throw new FrogDocPackageException("FD004", $"'{Short(path)}' is not a page path (segments of letters, digits, '.', '_', '-'; .md).");
                if (!seen.Add(path))
                    throw new FrogDocPackageException("FD007", $"'{path}' is listed twice.");
                if (!files.TryGetValue(path, out byte[]? bytes))
                    throw new FrogDocPackageException("FD006", $"the page 'docs/{path}' is listed but missing.");
                if (bytes.Length > MaxPageBytes)
                    throw new FrogDocPackageException("FD005", $"docs/{path} is over {MaxPageBytes / 1024} KiB.");
                string title = String(page, "title", required: true)!;
                if (title.Length is 0 or > MaxTitle || title.Any(char.IsControl))
                    throw new FrogDocPackageException("FD002", $"the title of '{path}' must have 1 to {MaxTitle} characters, none a control character.");
                pages.Add(new FrogDocPage(path, title, Utf8(bytes, path)));
            }

            List<FrogDocExample> examples = [];
            if (root.TryGetProperty("examples", out JsonElement exampleList))
            {
                if (exampleList.ValueKind != JsonValueKind.Array || exampleList.GetArrayLength() > MaxExamples)
                    throw new FrogDocPackageException("FD005", $"examples must be a list of at most {MaxExamples}.");
                foreach (JsonElement example in exampleList.EnumerateArray())
                {
                    if (example.ValueKind != JsonValueKind.Object)
                        throw new FrogDocPackageException("FD002", "each example is an object { path, title }.");
                    string path = String(example, "path", required: true)!;
                    if (!IsValidPath(path))
                        throw new FrogDocPackageException("FD004", $"'{Short(path)}' is not an example path.");
                    if (!files.TryGetValue(path, out byte[]? bytes))
                        throw new FrogDocPackageException("FD006", $"the example 'docs/{path}' is listed but missing.");
                    if (bytes.Length > MaxExampleBytes)
                        throw new FrogDocPackageException("FD005", $"docs/{path} is over {MaxExampleBytes / 1024} KiB.");
                    string title = String(example, "title", required: false) ?? path;
                    examples.Add(new FrogDocExample(path, title.Length > MaxTitle ? title[..MaxTitle] : title, Utf8(bytes, path)));
                }
            }

            byte[]? apiJson = null;
            List<FrogDocApiModule> modules = [];
            Dictionary<string, FrogDocSymbol> symbols = new(StringComparer.Ordinal);
            if (String(root, "api", required: false) is { } api)
            {
                if (!IsValidPath(api) || !api.EndsWith(".json", StringComparison.Ordinal))
                    throw new FrogDocPackageException("FD004", $"'{Short(api)}' is not an API path.");
                if (!files.TryGetValue(api, out apiJson))
                    throw new FrogDocPackageException("FD006", $"the API file 'docs/{api}' is listed but missing.");
                if (apiJson.Length > MaxApiBytes)
                    throw new FrogDocPackageException("FD005", $"docs/{api} is over {MaxApiBytes / (1024 * 1024)} MiB.");
                ReadApi(apiJson, name, modules, symbols, bundledModules);
            }

            Dictionary<string, byte[]> images = new(StringComparer.Ordinal);
            foreach ((string path, byte[] bytes) in files)
            {
                if (!ImageTypes.ContainsKey(Path.GetExtension(path)))
                    continue;
                if (!IsValidPath(path))
                    throw new FrogDocPackageException("FD004", $"'{Short(path)}' is not an image path.");
                if (images.Count >= MaxImages || bytes.Length > MaxImageBytes)
                    throw new FrogDocPackageException("FD005", $"at most {MaxImages} images of {MaxImageBytes / (1024 * 1024)} MiB each.");
                images[path] = bytes;
            }
            return new FrogDocPackage(name, version, pages, modules, symbols, apiJson, examples, images);
        }
    }

    /// <summary>Reads frog-docs' common model (format 1) into modules and symbols, bounded, references checked.</summary>
    private static void ReadApi(byte[] json, string package, List<FrogDocApiModule> modules, Dictionary<string, FrogDocSymbol> symbols,
        IReadOnlyCollection<string>? bundledModules)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        }
        catch (JsonException exception)
        {
            throw new FrogDocPackageException("FD008", $"api.json is not JSON: {exception.Message}");
        }
        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || String(root, "$schema", required: false) != FrogDocModel.Schema)
                throw new FrogDocPackageException("FD008", $"api.json must follow {FrogDocModel.Schema}.");
            if (root.TryGetProperty("items", out JsonElement items))
            {
                if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > MaxSymbols)
                    throw new FrogDocPackageException("FD005", $"api.json lists more than {MaxSymbols} symbols.");
                foreach (JsonElement item in items.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        throw new FrogDocPackageException("FD008", "each item of api.json is an object.");
                    string id = String(item, "id", required: true)!;
                    if (id.Length > 300 || !symbols.TryAdd(id, Symbol(item, id)))
                        throw new FrogDocPackageException("FD008", $"the symbol id '{Short(id)}' is too long or repeated.");
                }
            }
            if (root.TryGetProperty("modules", out JsonElement moduleList))
            {
                if (moduleList.ValueKind != JsonValueKind.Array || moduleList.GetArrayLength() > 2_000)
                    throw new FrogDocPackageException("FD005", "api.json lists too many modules.");
                foreach (JsonElement module in moduleList.EnumerateArray())
                {
                    if (module.ValueKind != JsonValueKind.Object)
                        throw new FrogDocPackageException("FD008", "each module of api.json is an object.");
                    string id = String(module, "id", required: true)!;
                    string moduleName = String(module, "name", required: true)!;
                    bool ownModule = bundledModules is not null
                        ? bundledModules.Contains(moduleName)
                        : moduleName.Split('.').All(FletPackageMetadata.IsValidName) &&
                          (moduleName == package || moduleName.StartsWith(package + ".", StringComparison.Ordinal));
                    if (!ownModule)
                        throw new FrogDocPackageException("FD008", $"the module '{Short(moduleName)}' is not one of '{package}'.");
                    List<string> ids = Strings(module, "items");
                    foreach (string itemId in ids)
                    {
                        if (!symbols.TryGetValue(itemId, out FrogDocSymbol? symbol))
                            throw new FrogDocPackageException("FD008", $"the module '{moduleName}' lists an unknown symbol '{Short(itemId)}'.");
                        Assign(symbol, moduleName);
                    }
                    modules.Add(new FrogDocApiModule(id, moduleName, String(module, "doc", required: false), ids));
                }
            }
            foreach (FrogDocSymbol symbol in symbols.Values)
            {
                foreach (string child in symbol.Children)
                {
                    if (!symbols.ContainsKey(child))
                        throw new FrogDocPackageException("FD008", $"'{Short(symbol.Id)}' has an unknown child '{Short(child)}'.");
                }
            }
        }

        void Assign(FrogDocSymbol symbol, string module)
        {
            // Children belong to their parent's module; depth is bounded by the number of symbols (no cycle can loop).
            Stack<(string Id, int Depth)> pending = new([(symbol.Id, 0)]);
            while (pending.TryPop(out (string Id, int Depth) next))
            {
                if (!symbols.TryGetValue(next.Id, out FrogDocSymbol? found) || found.Module is not null || next.Depth > 16)
                    continue;
                symbols[next.Id] = found with { Module = module };
                foreach (string child in found.Children)
                    pending.Push((child, next.Depth + 1));
            }
        }
    }

    private static FrogDocSymbol Symbol(JsonElement item, string id)
    {
        List<(string, string?, string?)> parameters = [];
        if (item.TryGetProperty("params", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement parameter in list.EnumerateArray().Take(64))
            {
                if (parameter.ValueKind == JsonValueKind.Object)
                    parameters.Add((String(parameter, "name", required: true)!, String(parameter, "type", required: false), String(parameter, "doc", required: false)));
            }
        }
        string? returns = item.TryGetProperty("returns", out JsonElement r) && r.ValueKind == JsonValueKind.Object ? String(r, "type", required: false) : null;
        string? sourcePath = null;
        int? line = null;
        if (item.TryGetProperty("source", out JsonElement source) && source.ValueKind == JsonValueKind.Object)
        {
            sourcePath = String(source, "path", required: false);
            line = source.TryGetProperty("line", out JsonElement l) && l.ValueKind == JsonValueKind.Number && l.TryGetInt32(out int value) ? value : null;
        }
        string name = String(item, "name", required: true)!;
        return new FrogDocSymbol(id, name, String(item, "qualified_name", required: false) ?? name, String(item, "kind", required: true)!,
            String(item, "signature", required: false), String(item, "summary", required: false), String(item, "doc", required: false),
            parameters, returns, Strings(item, "children"), String(item, "parent", required: false), sourcePath, line);
    }

    private static List<string> Strings(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement list))
            return [];
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > MaxSymbols)
            throw new FrogDocPackageException("FD008", $"'{name}' must be a list.");
        return list.EnumerateArray().Select(value => value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new FrogDocPackageException("FD008", $"'{name}' must list strings.")).ToList();
    }

    private static JsonElement Property(JsonElement element, string name, JsonValueKind kind, bool required)
    {
        if (element.TryGetProperty(name, out JsonElement value) && value.ValueKind == kind)
            return value;
        if (required)
            throw new FrogDocPackageException("FD002", $"'{name}' is missing or not of the right type.");
        return default;
    }

    private static string? String(JsonElement element, string name, bool required)
    {
        if (element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String)
        {
            string text = value.GetString()!;
            return text.Length > MaxPageBytes ? throw new FrogDocPackageException("FD005", $"'{name}' is too long.") : text;
        }
        if (required)
            throw new FrogDocPackageException("FD002", $"'{name}' is missing or not a string.");
        return null;
    }

    private static string Utf8(byte[] bytes, string path)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new FrogDocPackageException("FD002", $"docs/{path} is not UTF-8.");
        }
    }

    private static string Short(string text)
    {
        string clean = new(text.Select(character => char.IsControl(character) ? '?' : character).Take(80).ToArray());
        return text.Length > 80 ? clean + "…" : clean;
    }
}
