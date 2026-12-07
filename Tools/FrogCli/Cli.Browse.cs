using System.Text.Json;
using Froglet.Packages;
using Froglet.Packages.Projects;
using Froglet.ProjectSystem;
using Froglet.ProjectSystem.Bundled;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    /// <summary>What a package of the registry is, for browsing: an extension (.frogpkg), a pack, or a library.</summary>
    private static string KindOf(FrogSearchHit hit) =>
        IsExtensionHit(hit) ? "extension" : hit.Kind == FrogPublishedVersion.PackKind ? "pack" : "library";

    private static bool IsExtensionHit(FrogSearchHit hit) =>
        hit.Keywords?.Any(keyword => keyword.Contains("extension", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(keyword, "frogpkg", StringComparison.OrdinalIgnoreCase)) == true ||
        hit.Name.Contains("extension", StringComparison.OrdinalIgnoreCase) ||
        (hit.Description?.Contains("frog-extension", StringComparison.OrdinalIgnoreCase) ?? false);

    /// <summary>
    /// <c>frog search --json [text] [--kind libraries|extensions|bundled]</c>: what <c>frog search</c> lists, as JSON, for
    /// the project window's browser: the bundled packages, then the registry's, each with its kind.
    /// </summary>
    private async Task<int> SearchJson(string query)
    {
        string kind = (_args.Value("kind") ?? "all").ToLowerInvariant();
        if (kind is not ("all" or "libraries" or "library" or "extensions" or "extension" or "bundled" or "packs" or "pack"))
            throw new CliUsageException("--kind is all, libraries, extensions, packs or bundled.");
        string? projectRoot = FrogProject.FindRoot(Environment.CurrentDirectory);
        FrogProject? project = projectRoot is null ? null : TryLoad(projectRoot);
        HashSet<string> inProject = project?.Manifest.Dependencies.Select(dependency => dependency.Name).ToHashSet(StringComparer.Ordinal) ?? [];
        HashSet<string> extensions = FrogExtensions.LoadAll(out _).Select(entry => entry.Record.Id).ToHashSet(StringComparer.Ordinal);

        IReadOnlyList<FletBundledPackage> bundled = kind is "all" or "bundled" or "libraries" or "library" ? BundledCatalog.Search(query) : [];
        IReadOnlyList<FrogSearchHit> hits = [];
        string registry = "";
        string? problem = null;
        if (kind != "bundled")
        {
            try
            {
                using RegistryScope scope = new(OpenRegistry(project));
                registry = scope.Registry.Location;
                hits = await scope.Registry.SearchAsync(query);
            }
            catch (FrogPackageException exception)
            {
                problem = exception.Message;
            }
        }
        IEnumerable<FrogSearchHit> shown = hits.Where(hit => kind switch
        {
            "extensions" or "extension" => IsExtensionHit(hit),
            "libraries" or "library" => KindOf(hit) == "library",
            "packs" or "pack" => KindOf(hit) == "pack",
            _ => true,
        });

        _out.Line(FormatJson(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", FrogProjectJson.Version);
            writer.WriteString("registry", registry);
            writer.WriteString("query", query);
            if (problem is not null)
                writer.WriteString("problem", problem);
            writer.WriteStartArray("results");
            foreach (FletBundledPackage package in bundled)
            {
                writer.WriteStartObject();
                writer.WriteString("name", package.Name);
                writer.WriteString("version", FrogVersion.Text);
                writer.WriteString("description", package.Description);
                writer.WriteString("kind", "bundled");
                writer.WriteString("license", package.License);
                writer.WriteBoolean("installed", true);
                writer.WriteBoolean("inProject", false);
                writer.WriteStartArray("modules");
                foreach (string module in package.Modules)
                    writer.WriteStringValue(module);
                writer.WriteEndArray();
                writer.WriteStartArray("capabilities");
                foreach (string capability in package.Capabilities)
                    writer.WriteStringValue(capability);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            foreach (FrogSearchHit hit in shown)
            {
                string packageKind = KindOf(hit);
                writer.WriteStartObject();
                writer.WriteString("name", hit.Name);
                writer.WriteString("version", hit.Version);
                writer.WriteString("description", hit.Description ?? "");
                writer.WriteString("kind", packageKind);
                writer.WriteNumber("versions", hit.VersionCount);
                writer.WriteBoolean("installed", packageKind == "extension" && (extensions.Contains(hit.Name) || extensions.Contains(FletPackageNaming.ShortName(hit.Name))));
                writer.WriteBoolean("inProject", inProject.Contains(hit.Name));
                writer.WriteStartArray("keywords");
                foreach (string keyword in hit.Keywords ?? [])
                    writer.WriteStringValue(keyword);
                writer.WriteEndArray();
                writer.WriteStartArray("capabilities");
                foreach (string capability in hit.Capabilities ?? [])
                    writer.WriteStringValue(capability);
                writer.WriteEndArray();
                writer.WriteStartArray("commands");
                foreach (string command in hit.Commands ?? [])
                    writer.WriteStringValue(command);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }));
        return 0;
    }

    /// <summary>
    /// <c>frog info &lt;package&gt; [--json]</c>: what the registry (or the toolchain, for a bundled package) says of one
    /// package: its versions, license, publisher, size, dependencies, capabilities and commands. Read-only.
    /// </summary>
    private async Task<int> Info()
    {
        string name = Single(_args.Positionals.ToArray(), "frog info <package> [--json]").Split('@')[0];
        bool json = _args.Flag("json");
        if (IsBundledName(name) && BundledCatalog.Find(name) is { } bundled)
        {
            if (json)
            {
                _out.Line(FormatJson(writer =>
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("version", FrogProjectJson.Version);
                    writer.WriteString("name", bundled.Name);
                    writer.WriteString("kind", "bundled");
                    writer.WriteString("latest", FrogVersion.Text);
                    writer.WriteString("description", bundled.Description);
                    writer.WriteString("license", bundled.License);
                    writer.WriteStartArray("modules");
                    foreach (string module in bundled.Modules)
                        writer.WriteStringValue(module);
                    writer.WriteEndArray();
                    writer.WriteStartArray("capabilities");
                    foreach (string capability in bundled.Capabilities)
                        writer.WriteStringValue(capability);
                    writer.WriteEndArray();
                    writer.WriteStartArray("platforms");
                    foreach (string platform in bundled.Platforms)
                        writer.WriteStringValue(platform);
                    writer.WriteEndArray();
                    writer.WriteString("readme", BundledCatalog.ReadFile(bundled.Name, "README.md") ?? "");
                    writer.WriteStartArray("dependencyList");
                    writer.WriteEndArray();
                    writer.WriteStartArray("versions");
                    writer.WriteEndArray();
                    writer.WriteStartObject("dependencies");
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }));
                return 0;
            }
            PrintCard(bundled);
            return 0;
        }

        string? projectRoot = FrogProject.FindRoot(Environment.CurrentDirectory);
        FrogProject? project = projectRoot is null ? null : TryLoad(projectRoot);
        using RegistryScope scope = new(OpenRegistry(project));
        FrogPackageIndex index = await scope.Registry.GetIndexAsync(name)
            ?? throw new FrogPackageException($"The registry {DisplayRegistry(scope.Registry)} has no package '{name}'.",
                "frog search <text> lists what it has.");
        FrogPublishedVersion latest = index.Latest ?? throw new FrogPackageException($"'{name}' has no version.");
        FrogSearchHit asHit = new(index.Name, latest.Version, latest.Description, latest.Keywords, index.Versions.Count,
            latest.Capabilities, latest.Commands?.Select(command => command.Name).ToArray(), latest.Kind);
        string kind = KindOf(asHit);
        if (json)
        {
            _out.Line(FormatJson(writer =>
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", FrogProjectJson.Version);
                writer.WriteString("name", index.Name);
                writer.WriteString("kind", kind);
                writer.WriteString("registry", scope.Registry.Location);
                writer.WriteString("latest", latest.Version);
                writer.WriteString("description", latest.Description ?? "");
                writer.WriteString("license", latest.License ?? "");
                writer.WriteString("publisher", latest.Publisher ?? "");
                if (latest.PublishedAt is { } published)
                    writer.WriteString("publishedAt", published.ToString("O"));
                writer.WriteNumber("size", latest.Size);
                if (index.MovedTo is not null)
                    writer.WriteString("movedTo", index.MovedTo);
                writer.WriteStartArray("keywords");
                foreach (string keyword in latest.Keywords ?? [])
                    writer.WriteStringValue(keyword);
                writer.WriteEndArray();
                writer.WriteStartArray("capabilities");
                foreach (string capability in latest.DeclaredCapabilities)
                    writer.WriteStringValue(capability);
                writer.WriteEndArray();
                writer.WriteStartArray("commands");
                foreach (FrogPublishedCommand command in latest.Commands ?? [])
                    writer.WriteStringValue(command.Name);
                writer.WriteEndArray();
                writer.WriteStartArray("platforms");
                foreach (string platform in latest.NativePlatforms ?? [])
                    writer.WriteStringValue(platform);
                writer.WriteEndArray();
                writer.WriteStartObject("dependencies");
                foreach ((string dependency, string range) in latest.Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    writer.WriteString(dependency, range);
                writer.WriteEndObject();
                writer.WriteStartArray("dependencyList");
                foreach ((string dependency, string range) in latest.Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    writer.WriteStringValue($"{dependency} {range}");
                writer.WriteEndArray();
                writer.WriteStartArray("versions");
                foreach (FrogPublishedVersion version in index.Versions.OrderByDescending(item => item.SemanticVersion).Take(20))
                {
                    writer.WriteStartObject();
                    writer.WriteString("version", version.Version);
                    writer.WriteBoolean("yanked", version.Yanked);
                    if (version.PublishedAt is { } at)
                        writer.WriteString("publishedAt", at.ToString("O"));
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }));
            return 0;
        }

        _out.Line($"{_out.Bold(_out.Green(index.Name))} {latest.Version}  {_out.Dim("[" + kind + "]")}  {latest.Description}");
        _out.Line($"  license: {latest.License ?? "none"}   publisher: {latest.Publisher ?? "unknown"}   size: {latest.Size / 1024} KiB");
        if (latest.Dependencies.Count > 0)
            _out.Line("  dependencies: " + string.Join(", ", latest.Dependencies.Select(pair => $"{pair.Key} {pair.Value}")));
        if (latest.DeclaredCapabilities.Count > 0)
            _out.Line("  capabilities: " + string.Join(", ", latest.DeclaredCapabilities));
        _out.Line($"  {FrogFormat.Count(index.Versions.Count, "version", "versions")}: " +
                  string.Join(", ", index.Versions.OrderByDescending(item => item.SemanticVersion).Take(8).Select(item => item.Version)));
        _out.Line(_out.Dim(kind == "extension" ? "  Install it: frog install " + index.Name : "  Add it to a project: frog add " + index.Name));
        return 0;
    }

    /// <summary>
    /// <c>frog install</c>: with a name or a .frogpkg file, installs that extension (<c>frog extension install</c>); with
    /// <c>--gui</c>, opens the project window on its browser; alone, installs the project's dependencies as before.
    /// </summary>
    private async Task<int> InstallCommand()
    {
        if (_args.Flag("gui"))
        {
            if (_args.Positionals.Count > 0)
                throw new CliUsageException("--gui opens the browser: it takes no package; frog install <owner.name> installs one.");
            return await ProjectWindow("browse");
        }
        if (_args.Positionals.Count > 0)
            return await ExtensionInstall(_args.Positionals.ToArray());
        return await Install(update: null, verb: "install");
    }
}
