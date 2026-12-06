using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Froglet.Packages;
using Froglet.ProjectSystem.Bundled;
using Froglet.Hosting;
using Froglet.Registry.Security;

namespace Froglet.Registry.Docs;

/// <summary>
/// The frogdoc pages of the packages that ship with Froglet (Docs/DESIGN-BUNDLED-PACKAGES.md §8): the same site as a
/// published version's (pages, API reference by module, search, <c>api.json</c>, <c>api.md</c>, <c>llms.txt</c>), built
/// from the catalog embedded in this build instead of an archive. The API comes from the package's contracts
/// (<c>.fleti</c>) and Froglet sources (<see cref="FrogDocModel.FromBundled"/>), the first page from its README, or
/// one generated from its manifest. Nothing is stored: each package is rendered once, on its first visit, and kept in
/// memory; a redeploy shows the new release's.
/// </summary>
public static class BundledDocs
{
    /// <summary>One package's rendered docs: the files <see cref="DocBuilder.Render"/> makes, and its listing.</summary>
    public sealed record Rendered(IReadOnlyDictionary<string, (byte[] Bytes, string Type)> Files, byte[] Listing);

    private static readonly ConcurrentDictionary<string, Lazy<Rendered>> Cache = new(StringComparer.Ordinal);

    /// <summary>Where a bundled package's docs start.</summary>
    public static string Url(string name, string version) => SafeUrl.Path("docs", name, version) + "/";

    /// <summary>The rendered docs of a package of <paramref name="bundled"/>, made on the first call.</summary>
    public static Rendered For(BundledPackages bundled, FletBundledPackage package, Uri? publicUrl) =>
        Cache.GetOrAdd(package.Name + "@" + bundled.FrogletVersion,
            _ => new Lazy<Rendered>(() => Render(bundled, package, publicUrl), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    /// <summary>A file of the rendered docs by key (<c>_files.json</c> is the listing), or null.</summary>
    public static byte[]? Get(Rendered rendered, string key) =>
        key == "_files.json" ? rendered.Listing : rendered.Files.TryGetValue(key, out (byte[] Bytes, string Type) file) ? file.Bytes : null;

    private static Rendered Render(BundledPackages bundled, FletBundledPackage package, Uri? publicUrl)
    {
        FrogDocPackage docs = PackageOf(bundled, package);
        DocSite site = new(docs, Url(package.Name, bundled.FrogletVersion))
        {
            UseLine = $"Ships with Froglet {bundled.FrogletVersion}: nothing to install. {BundledPackages.HowToUse(package)}",
        };
        (Dictionary<string, (byte[] Bytes, string Type)> files, byte[] listing) = DocBuilder.Render(docs, site, publicUrl);
        return new Rendered(files, listing);
    }

    /// <summary>The docs package of a bundled package: its README (or a generated page) and its <c>api.json</c>.</summary>
    public static FrogDocPackage PackageOf(BundledPackages bundled, FletBundledPackage package)
    {
        Dictionary<string, string> sources = new(StringComparer.Ordinal);
        foreach (string path in package.Files)
        {
            if ((path.EndsWith(".fleti", StringComparison.Ordinal) || path.EndsWith(".flet", StringComparison.Ordinal) || path == "README.md") &&
                bundled.File(package, path) is { } text)
                sources[path] = text;
        }
        AddGenerated(package, sources);

        string readme = sources.GetValueOrDefault("README.md") ?? Web.Pages.GeneratedReadme(package);
        if (!readme.TrimStart().StartsWith('#'))
            readme = $"# {package.Name}\n\n{readme}";
        FrogDocModel model = FrogDocModel.FromBundled(package.Name, bundled.FrogletVersion, package.Description, package.License,
            package.Keywords, package.Modules, sources);

        Dictionary<string, byte[]> files = new(StringComparer.Ordinal)
        {
            ["index.md"] = Encoding.UTF8.GetBytes(readme),
            ["api.json"] = model.ToJson(),
        };
        files[FrogDocPackage.ManifestName] = JsonSerializer.SerializeToUtf8Bytes(new
        {
            format = FrogDocPackage.FormatName,
            package = new { name = package.Name, version = bundled.FrogletVersion },
            pages = new[] { new { path = "index.md", title = FrogDocPackage.TitleOf(readme, package.Name) } },
            api = "api.json",
        });
        // The modules its manifest claims (std.core's is std): a contract naming any other is refused.
        HashSet<string> modules = new(package.Modules.Concat(package.InternalModules).Concat(package.Aliases),
            StringComparer.Ordinal);
        return FrogDocPackage.ParseBundled(files, modules);
    }

    /// <summary>
    /// The API of the modules a package's folder holds no contract or source for, from its implementation as this
    /// build has it: a generated module's Froglet source (<c>generated</c> types, <see cref="IFletGeneratedModuleProvider"/>)
    /// and a native module's contract as the host writes it (<c>module</c> types, <see cref="FletLibraryInterfaceGenerator"/>).
    /// Only the modules the package lists are documented, never its internal ones. A type this process cannot make (not
    /// loaded, no parameterless constructor) is left out: its module's page lists nothing rather than failing.
    /// </summary>
    private static void AddGenerated(FletBundledPackage package, Dictionary<string, string> sources)
    {
        HashSet<string> documented = new(StringComparer.Ordinal);
        foreach (string path in sources.Keys.Where(path => path.EndsWith(".fleti", StringComparison.Ordinal)))
        {
            string? line = sources[path].Split('\n').Select(text => text.Trim()).FirstOrDefault(text => text.StartsWith("module ", StringComparison.Ordinal));
            if (line is not null)
                documented.Add(line[7..].TrimEnd(';').Trim());
        }
        if (sources.Keys.Any(path => path.EndsWith(".flet", StringComparison.Ordinal)) && package.Modules.Count == 1)
            documented.Add(package.Modules[0]);

        foreach (string typeName in package.TypesFor("generated"))
        {
            if (Make(typeName) is IFletGeneratedModuleProvider provider && package.Modules.Contains(provider.ModuleName) &&
                !documented.Contains(provider.ModuleName))
            {
                string? source = Safely(() => provider.Generate(new FletGeneratedModuleContext(null, null, null)).Source);
                if (source is not null)
                {
                    sources[$"generated/{provider.ModuleName}.flet"] = source;
                    documented.Add(provider.ModuleName);
                }
            }
        }

        foreach (string typeName in package.TypesFor("module"))
        {
            if (Make(typeName) is not IFletModule module || !package.Modules.Contains(module.Info.Name) || documented.Contains(module.Info.Name))
                continue;
            string? contract = Safely(() =>
                FletLibraryInterfaceGenerator.Generate(new FletHostBuilder().AddModule(module).Build(), module.Info.Name));
            if (contract is not null)
            {
                sources[$"generated/{module.Info.Name}.fleti"] = contract;
                documented.Add(module.Info.Name);
            }
        }
    }

    /// <summary>An instance of a type of a loaded assembly by its full name, or null.</summary>
    private static object? Make(string typeName)
    {
        Type? type = AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType(typeName, throwOnError: false))
            .FirstOrDefault(found => found is not null);
        // A public constructor that needs nothing this page cannot give: parameters with defaults (a module's sink, its
        // input) or the build target, which is the native one (the web's differs only in what its natives return).
        System.Reflection.ConstructorInfo? constructor = type?.GetConstructors()
            .Where(candidate => candidate.GetParameters().All(parameter => parameter.HasDefaultValue || parameter.ParameterType == typeof(FletBuildTarget)))
            .OrderBy(candidate => candidate.GetParameters().Length).FirstOrDefault();
        return constructor is null
            ? null
            : Safely(() => constructor.Invoke(constructor.GetParameters()
                .Select(parameter => parameter.ParameterType == typeof(FletBuildTarget) ? FletBuildTarget.Native : parameter.DefaultValue)
                .ToArray()));
    }

    /// <summary>
    /// A value made by the toolchain's own code, or null when that code throws: the docs page of one package must not
    /// fail because one implementation cannot describe itself outside a host.
    /// </summary>
    private static T? Safely<T>(Func<T?> make) where T : class
    {
        try
        {
            return make();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }
}
