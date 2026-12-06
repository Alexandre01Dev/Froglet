using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.ProjectSystem.Bundled;

namespace Froglet.Cli;

/// <summary>
/// The packages that ship with Froglet (Docs/DESIGN-BUNDLED-PACKAGES.md §4.4): <c>frog add std.x</c> explains
/// instead of installing, <c>frog remove std.x</c> says there is nothing to remove, <c>frog search</c> lists them
/// first, <c>frog doc std.x</c> reads them offline, and <c>frog bundled list</c> prints the catalog.
/// </summary>
internal sealed partial class Cli
{
    private static FletBundledCatalog BundledCatalog => FletBundledCatalog.Shipped;

    /// <summary>Whether a name, or a <c>name@range</c> spec, is under an owner only the language has (std, froglet).</summary>
    private static bool IsBundledName(string spec)
    {
        string name = spec.Split('@')[0];
        int dot = name.IndexOf('.');
        return dot > 0 && FletBundledManifestReader.Owners.Contains(name[..dot], StringComparer.Ordinal);
    }

    /// <summary>The bundled package of this name, or a failure that names the nearest ones.</summary>
    private static FletBundledPackage FindBundled(string name)
    {
        if (BundledCatalog.Find(name) is { } package)
            return package;
        IReadOnlyList<FletBundledPackage> near = BundledCatalog.Near(name);
        throw new FrogPackageException(
            $"'{name}' is not a package that ships with Froglet {FrogVersion.Text}, and no other package can be named " +
            $"{name[..name.IndexOf('.')]}.*.",
            near.Count > 0
                ? $"Did you mean {string.Join(" or ", near.Select(candidate => candidate.Name))}? Every one: frog bundled list"
                : "Every package that ships with Froglet: frog bundled list");
    }

    /// <summary>
    /// <c>frog add</c>: a bundled package is explained, never written to the manifest (nothing to install, nothing to
    /// pin but the toolchain). Returns the specs left for the registry.
    /// </summary>
    private IReadOnlyList<string> ExplainBundledAdds(IReadOnlyList<string> specs)
    {
        List<string> rest = [];
        foreach (string spec in specs)
        {
            if (!IsBundledName(spec))
            {
                rest.Add(spec);
                continue;
            }

            FletBundledPackage package = FindBundled(spec.Split('@')[0]);
            _out.Line($"{_out.Bold(package.Name)} ships with Froglet {FrogVersion.Text}: nothing to install. {HowToUse(package)}");
            _out.Line(_out.Dim($"  capabilities: {Capabilities(package)}   runs on: {Platforms(package)}   compiles to: {FletBundledTiers.Describe(package)}"));
            _out.Line(_out.Dim($"  docs: frog doc {package.Name}"));
        }

        return rest;
    }

    /// <summary><c>frog remove std.x</c>: a bundled package is never a dependency.</summary>
    private static void RefuseBundledRemove(string name)
    {
        if (!IsBundledName(name))
            return;
        FletBundledPackage package = FindBundled(name);
        throw new FrogPackageException(
            $"{package.Name} ships with Froglet and is not a dependency: there is nothing to remove.",
            "A program uses it only where a file includes or imports it.");
    }

    /// <summary><c>frog search</c>: the bundled packages that match, before the registry's. Returns how many.</summary>
    private int PrintBundledMatches(string query)
    {
        IReadOnlyList<FletBundledPackage> matches = BundledCatalog.Search(query);
        if (matches.Count == 0)
            return 0;
        int nameWidth = Math.Min(28, matches.Max(package => package.Name.Length));
        int descriptionWidth = Math.Max(16, _out.Width - nameWidth - 16);
        foreach (FletBundledPackage package in matches)
        {
            _out.Line("  " + Terminal.PadVisible(_out.Bold(_out.Green(package.Name)), nameWidth) + "  " +
                      Terminal.PadVisible(_out.Dim("[bundled]"), 10) + "  " +
                      Terminal.Truncate(package.Description, descriptionWidth));
        }

        return matches.Count;
    }

    /// <summary>
    /// <c>frog doc std.x</c>: a bundled package's card and readme, from the catalog, offline. Null when the argument
    /// is not a bundled name (or is a folder of that name), so <c>frog doc</c> documents a project as before.
    /// </summary>
    private int? BundledDoc()
    {
        if (_args.Positionals.FirstOrDefault() is not { } name || !IsBundledName(name) || Directory.Exists(name))
            return null;
        FletBundledPackage package = FindBundled(name);
        PrintCard(package);
        if (BundledCatalog.ReadFile(package.Name, "README.md") is { } readme)
        {
            _out.Line();
            _out.Line(readme.TrimEnd());
        }

        return 0;
    }

    /// <summary>
    /// <c>frog bundled list [--json]</c>: every package that ships with this toolchain.
    /// <c>frog bundled export --output DIR</c>: <c>DIR/bundled.json</c> (format <c>frog-bundled/1</c>) and every
    /// package's files under <c>DIR/&lt;package&gt;/</c> (manifest, README, contracts, sources), for tools that read
    /// the catalog without running frog (Docs/DESIGN-BUNDLED-PACKAGES.md §7.1).
    /// </summary>
    private int BundledCommand()
    {
        string verb = _args.Positionals.FirstOrDefault() ?? "list";
        if (verb == "export")
            return BundledExport();
        if (verb != "list")
            throw new CliUsageException($"frog bundled has two commands: list and export (not '{verb}').");

        if (_args.Flag("json"))
        {
            _out.Line(BundledDocument(withFiles: false).ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }

        _out.Line($"Packages that ship with Froglet {FrogVersion.Text} (nothing to install):");
        int nameWidth = BundledCatalog.Packages.Max(package => package.Name.Length);
        foreach (FletBundledPackage package in BundledCatalog.Packages)
        {
            _out.Line("  " + Terminal.PadVisible(_out.Bold(_out.Green(package.Name)), nameWidth) + "  " +
                      Terminal.Truncate(package.Description, Math.Max(16, _out.Width - nameWidth - 4)));
        }

        return 0;
    }

    /// <summary>The catalog as JSON: the Froglet release and each package (with its files' paths when asked).</summary>
    private static JsonObject BundledDocument(bool withFiles)
    {
        JsonArray packages = [];
        foreach (FletBundledPackage package in BundledCatalog.Packages)
        {
            JsonObject entry = new()
            {
                ["name"] = package.Name,
                ["kind"] = package.Kind.ToString().ToLowerInvariant(),
                ["description"] = package.Description,
                ["license"] = package.License,
                ["keywords"] = new JsonArray([.. package.Keywords.Select(keyword => (JsonNode)keyword)]),
                ["modules"] = new JsonArray([.. package.Modules.Select(module => (JsonNode)module)]),
                ["aliases"] = new JsonArray([.. package.Aliases.Select(alias => (JsonNode)alias)]),
                ["capabilities"] = new JsonArray([.. package.Capabilities.Select(capability => (JsonNode)capability)]),
                ["platforms"] = new JsonArray([.. package.Platforms.Select(platform => (JsonNode)platform)]),
                ["tiers"] = new JsonArray([.. package.Tiers.Select(tier => (JsonNode)tier)]),
            };
            if (withFiles)
                entry["files"] = new JsonArray([.. package.Files.Order(StringComparer.Ordinal).Select(path => (JsonNode)path)]);
            packages.Add(entry);
        }

        JsonObject document = [];
        if (withFiles)
            document["format"] = "frog-bundled/1";
        document["froglet"] = FrogVersion.Text;
        document["packages"] = packages;
        return document;
    }

    /// <summary><c>frog bundled export --output DIR</c>: refuses a folder that holds anything already.</summary>
    private int BundledExport()
    {
        string folder = Path.GetFullPath(_args.Value("output") ?? throw new CliUsageException("frog bundled export needs --output DIR."));
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new CliUsageException($"{folder} is not empty: frog bundled export writes into an empty or new folder.");
        Directory.CreateDirectory(folder);
        int files = 0;
        foreach (FletBundledPackage package in BundledCatalog.Packages)
        {
            foreach (string path in package.Files)
            {
                // Paths come from the catalog's own resources, checked when it was read (no '..', no empty segment).
                string target = Path.Combine(folder, package.Name, path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, BundledCatalog.ReadFile(package.Name, path) ?? "");
                files++;
            }
        }

        File.WriteAllText(Path.Combine(folder, "bundled.json"),
            BundledDocument(withFiles: true).ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        _out.Line($"Exported {BundledCatalog.Packages.Count} packages ({files} files) of Froglet {FrogVersion.Text} to {folder}.");
        return 0;
    }

    private void PrintCard(FletBundledPackage package)
    {
        _out.Line($"{_out.Bold(package.Name)} {_out.Dim("[bundled]")}  {package.Description}");
        _out.Line($"  Ships with Froglet {FrogVersion.Text}. {HowToUse(package)}");
        if (package.Modules.Count > 0)
            _out.Line("  modules: " + string.Join(", ", package.Modules) +
                      (package.Aliases.Count > 0 ? $" (also {string.Join(", ", package.Aliases)})" : ""));
        _out.Line($"  capabilities: {Capabilities(package)}   runs on: {Platforms(package)}   compiles to: {FletBundledTiers.Describe(package)}");
        _out.Line($"  license: {package.License}");
    }

    private static string HowToUse(FletBundledPackage package) => package switch
    {
        { Kind: not FletBundledPackageKind.Library } => "It is part of the language in every project.",
        { Modules: ["std"] } => "Its module std is included in every file.",
        _ => $"`include {package.Modules[0]}` works in every project.",
    };

    private static string Capabilities(FletBundledPackage package) =>
        package.Capabilities.Count == 0 ? "none" : string.Join(", ", package.Capabilities);

    private static string Platforms(FletBundledPackage package) =>
        package.Platforms.Count == 0 ? "every platform" : string.Join(", ", package.Platforms);
}
