using System.Reflection;

namespace Froglet.ProjectSystem.Bundled;

/// <summary>Thrown when the bundled packages do not form a valid catalog; every error is in the message.</summary>
public sealed class FletBundledCatalogException(IReadOnlyList<string> errors)
    : Exception("The bundled packages are invalid:" + Environment.NewLine + string.Join(Environment.NewLine, errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>
/// The packages that ship with Froglet (Docs/DESIGN-BUNDLED-PACKAGES.md): every folder of <c>Bundled/</c>, embedded in
/// this assembly under <c>Froglet.Bundled/&lt;package&gt;/&lt;path&gt;</c>. The compiler, <c>frog</c>, the language
/// server and the registry tools read this one list. Nothing is read from disk at run time.
/// </summary>
public sealed class FletBundledCatalog
{
    /// <summary>The prefix of the embedded resources that hold the bundled packages.</summary>
    public const string ResourcePrefix = "Froglet.Bundled/";

    private static readonly Lazy<FletBundledCatalog> ShippedCatalog = new(LoadShipped);

    private readonly Dictionary<string, FletBundledPackage> _byName;
    private readonly Dictionary<string, FletBundledPackage> _byModule;
    private readonly IReadOnlyDictionary<string, string> _files;

    private FletBundledCatalog(
        IReadOnlyList<FletBundledPackage> packages,
        Dictionary<string, FletBundledPackage> byModule,
        IReadOnlyDictionary<string, string> files)
    {
        Packages = packages;
        _byName = packages.ToDictionary(package => package.Name, StringComparer.Ordinal);
        _byModule = byModule;
        _files = files;
    }

    /// <summary>The catalog embedded in this assembly: what this toolchain ships.</summary>
    public static FletBundledCatalog Shipped => ShippedCatalog.Value;

    /// <summary>Every bundled package, by name in ordinal order.</summary>
    public IReadOnlyList<FletBundledPackage> Packages { get; }

    /// <summary>The package of this name, or null.</summary>
    public FletBundledPackage? Find(string packageName) =>
        _byName.GetValueOrDefault(packageName);

    /// <summary>
    /// The package that provides a module path, through its modules, internal modules or aliases. A submodule
    /// (<c>std.dom.events</c>) belongs to the package of its longest listed prefix of two segments or more: the
    /// prelude's one-word <c>std</c> does not own every <c>std.x</c>.
    /// </summary>
    public FletBundledPackage? PackageOfModule(string moduleName)
    {
        ArgumentNullException.ThrowIfNull(moduleName);
        if (_byModule.TryGetValue(moduleName, out FletBundledPackage? exact))
            return exact;
        string candidate = moduleName;
        while (true)
        {
            int dot = candidate.LastIndexOf('.');
            if (dot <= 0 || candidate.IndexOf('.') == dot)
                return null;
            candidate = candidate[..dot];
            if (_byModule.TryGetValue(candidate, out FletBundledPackage? package))
                return package;
        }
    }

    /// <summary>
    /// The module an older import path stands for (<c>http</c> → <c>std.http</c>, Docs/DESIGN-BUNDLED-PACKAGES.md §4.3),
    /// or null when the path is no alias.
    /// </summary>
    public string? ModuleOfAlias(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return _byModule.TryGetValue(path, out FletBundledPackage? package) &&
               package.Aliases.Contains(path, StringComparer.Ordinal)
            ? package.Modules[0]
            : null;
    }

    /// <summary>Every alias with the module it stands for, in ordinal order of the alias.</summary>
    public IEnumerable<KeyValuePair<string, string>> ModuleAliases =>
        Packages
            .SelectMany(package => package.Aliases.Select(alias => new KeyValuePair<string, string>(alias, package.Modules[0])))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal);

    /// <summary>
    /// The packages a search finds (<c>frog search</c>): every word of the query, ignoring case, is in the package's
    /// name, a module, an alias, a keyword or its description. An empty query finds every package.
    /// </summary>
    public IReadOnlyList<FletBundledPackage> Search(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        string[] words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return Packages
            .Where(package => words.All(word =>
                package.Name.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                package.Description.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                package.Modules.Concat(package.Aliases).Concat(package.Keywords)
                    .Any(name => name.Contains(word, StringComparison.OrdinalIgnoreCase))))
            .ToArray();
    }

    /// <summary>
    /// The packages whose name is close to one that is not a package (<c>std.uii</c> → <c>std.ui</c>): at most two
    /// edits away, nearest first.
    /// </summary>
    public IReadOnlyList<FletBundledPackage> Near(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Packages
            .Select(package => (Package: package, Distance: Hosting.FletPlatforms.EditDistance(name, package.Name)))
            .Where(candidate => candidate.Distance is > 0 and <= 2)
            .OrderBy(candidate => candidate.Distance)
            .ThenBy(candidate => candidate.Package.Name, StringComparer.Ordinal)
            .Select(candidate => candidate.Package)
            .ToArray();
    }

    /// <summary>A file of a package (<c>README.md</c>, <c>interfaces/dom.fleti</c>), or null.</summary>
    public string? ReadFile(string packageName, string relativePath) =>
        _files.GetValueOrDefault(packageName + "/" + relativePath);

    /// <summary>
    /// Builds a catalog from files keyed by their path under <c>Bundled/</c> (<c>std.dom/project.pad</c>), with
    /// <c>/</c> or <c>\</c>. Every folder must hold a <c>project.pad</c>; every error of every manifest is collected
    /// and thrown together.
    /// </summary>
    public static FletBundledCatalog Load(IEnumerable<KeyValuePair<string, string>> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        List<string> errors = [];
        Dictionary<string, string> byPath = new(StringComparer.Ordinal);
        foreach ((string rawPath, string text) in files)
        {
            string path = rawPath.Replace('\\', '/');
            string[] parts = path.Split('/');
            if (parts.Length < 2 || parts.Any(part => part is "" or "." or ".."))
            {
                errors.Add($"{rawPath}: a bundled file sits in a package folder: <package>/<path>.");
                continue;
            }

            if (!byPath.TryAdd(path, text))
                errors.Add($"{path}: the file is given twice.");
        }

        List<FletBundledPackage> packages = [];
        foreach (IGrouping<string, string> folder in byPath.Keys
                     .GroupBy(path => path[..path.IndexOf('/')], StringComparer.Ordinal)
                     .OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            string manifestPath = folder.Key + "/" + FletProjectManifest.DefaultFileName;
            if (!byPath.TryGetValue(manifestPath, out string? manifest))
            {
                errors.Add($"{folder.Key}: a bundled package folder holds a {FletProjectManifest.DefaultFileName}.");
                continue;
            }

            string[] relative = folder.Select(path => path[(folder.Key.Length + 1)..]).ToArray();
            if (FletBundledManifestReader.Read(folder.Key, manifest, relative, errors) is { } package)
                packages.Add(package);
        }

        Dictionary<string, FletBundledPackage> byModule = new(StringComparer.Ordinal);
        foreach (FletBundledPackage package in packages)
        {
            foreach (string module in package.Modules.Concat(package.InternalModules).Concat(package.Aliases))
            {
                if (!byModule.TryAdd(module, package))
                    errors.Add($"the module '{module}' is claimed by both {byModule[module].Name} and {package.Name}.");
            }
        }

        foreach (FletBundledPackage package in packages)
        {
            if (package.Extension is { } extension)
                package.LanguagePackage = ReadExtension(package, extension, byPath, errors);
        }

        if (errors.Count > 0)
            throw new FletBundledCatalogException(errors);

        return new FletBundledCatalog(packages, byModule, byPath);
    }

    /// <summary>
    /// The language packages the bundled packages ship (<see cref="FletBundledPackage.Extension"/>), by name: installed in
    /// every compilation, like a host's own packages.
    /// </summary>
    public IReadOnlyList<Extensions.FletPackage> LanguagePackages =>
        Packages.Select(package => package.LanguagePackage).OfType<Extensions.FletPackage>().ToArray();

    /// <summary>
    /// Reads a bundled package's extension: its id is the package's name and each feature's name starts with it, so a
    /// bundled syntax is always named after the package that ships it.
    /// </summary>
    private static Extensions.FletPackage? ReadExtension(
        FletBundledPackage package,
        string extension,
        IReadOnlyDictionary<string, string> files,
        List<string> errors)
    {
        string path = package.Name + "/" + extension;
        Extensions.FletPackageReadResult result = Extensions.FletPackageJsonReader.Read(files[path], "bundled:" + path);
        if (!result.IsSuccess)
        {
            errors.AddRange(result.Issues.Select(issue => $"{path}: {issue.Code} {issue.Message}"));
            return null;
        }
        Extensions.FletPackage read = result.Package!;
        if (read.Id != package.Name)
            errors.Add($"{path}: the extension's id is '{read.Id}'; a bundled extension is named after its package, '{package.Name}'.");
        foreach (Extensions.FletPackageFeature feature in read.Features)
        {
            if (!feature.Name.StartsWith(package.Name + ".", StringComparison.Ordinal))
                errors.Add($"{path}: the feature '{feature.Name}' must be named under its package: {package.Name}.<feature>.");
        }

        string folder = path[..(path.LastIndexOf('/') + 1)];
        return read with
        {
            IsBundled = true,
            Libraries = package.Modules,
            ReadFile = relative => files.GetValueOrDefault(folder + relative.Replace('\\', '/'))
        };
    }

    /// <summary>Reads the bundled files embedded in an assembly (<see cref="ResourcePrefix"/>).</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> EmbeddedFiles(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        List<KeyValuePair<string, string>> files = [];
        foreach (string resource in assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            if (!resource.StartsWith(ResourcePrefix, StringComparison.Ordinal))
                continue;
            using Stream stream = assembly.GetManifestResourceStream(resource)!;
            using StreamReader reader = new(stream);
            files.Add(new(resource[ResourcePrefix.Length..], reader.ReadToEnd()));
        }

        return files;
    }

    /// <summary>
    /// One file the toolchain ships (<c>std.sync/sync.flet</c>), read straight from the resources without building the
    /// catalog, or null. MSBuild names a resource with the build machine's separator, so both are accepted.
    /// </summary>
    public static string? ReadShippedFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        Assembly assembly = typeof(FletBundledCatalog).Assembly;
        foreach (string candidate in new[] { path.Replace('\\', '/'), path.Replace('/', '\\') })
        {
            using Stream? stream = assembly.GetManifestResourceStream(ResourcePrefix + candidate);
            if (stream is null)
                continue;
            using StreamReader reader = new(stream);
            return reader.ReadToEnd();
        }

        return null;
    }

    private static FletBundledCatalog LoadShipped() =>
        Load(EmbeddedFiles(typeof(FletBundledCatalog).Assembly));
}
