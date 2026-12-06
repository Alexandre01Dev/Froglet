using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Froglet.ProjectSystem;

/// <summary>Where a project keeps its library-package state, relative to the manifest directory.</summary>
public static class FletPackageLayout
{
    /// <summary>The lockfile written by <c>frog</c> next to <c>project.pad</c>.</summary>
    public const string LockFileName = "frog.lock";

    /// <summary>The project-local state folder; never committed.</summary>
    public const string StateDirectory = ".frog";

    /// <summary>Installed packages live in <c>.frog/packages/&lt;name&gt;/</c>, one folder per package.</summary>
    public const string PackagesDirectory = ".frog/packages";

    public static string LockPath(string projectDirectory) => Path.Combine(projectDirectory, LockFileName);

    public static string PackageDirectory(string projectDirectory, string name) =>
        Path.Combine(projectDirectory, ".frog", "packages", name);

    /// <summary>
    /// The folder a locked package is read from: its own folder for a <c>path</c> dependency (relative to the project),
    /// else <see cref="PackageDirectory"/>.
    /// </summary>
    public static string PackageRoot(string projectDirectory, FletLockedLibrary package) =>
        package.Path is { } folder
            ? Path.GetFullPath(Path.Combine(projectDirectory, folder))
            : PackageDirectory(projectDirectory, package.Name);
}

/// <summary>One package pinned by <c>frog.lock</c>.</summary>
/// <param name="Name">The package name.</param>
/// <param name="Version">The exact, normalized SemVer version.</param>
/// <param name="Integrity"><c>sha256:</c> followed by the lowercase hex SHA-256 of the package archive.</param>
/// <param name="Froglet">The minimum Froglet language version the package declared, if any.</param>
/// <param name="Dependencies">Each dependency's name and the exact version it resolved to.</param>
/// <param name="Capabilities">
/// What the project granted this package's code (<see cref="FletCapabilities"/> names): the capabilities its
/// manifest declared when it was added or last allowed. The compiler refuses the package's code beyond them.
/// </param>
public sealed record FletLockedLibrary(
    string Name,
    string Version,
    string Integrity,
    string? Froglet,
    IReadOnlyDictionary<string, string> Dependencies,
    IReadOnlyList<string>? Capabilities = null)
{
    /// <summary>The granted capabilities, never null, in documented order.</summary>
    public IReadOnlyList<string> GrantedCapabilities => FletCapabilities.Normalize(Capabilities);

    /// <summary>
    /// Every prebuilt native file the package downloads, for every platform it names — so the lock is the same on
    /// every machine — ordered by library then platform. <c>frog install --frozen</c> downloads nothing else.
    /// </summary>
    public IReadOnlyList<FletLockedNativeFile> NativeFiles { get; init; } = [];

    /// <summary>
    /// Whether the project allowed this package to build a Rust crate with cargo, which runs the crate's
    /// <c>build.rs</c>: granted when the user adds the package by name (<c>frog add</c>), never to a package
    /// brought in by another.
    /// </summary>
    public bool CargoAllowed { get; init; }

    /// <summary>
    /// The registry the package came from, by the name <c>registries { }</c> gives it (the lock's own <c>registries</c>
    /// records its address), or null for the default registry. Such a package is downloaded from there only.
    /// </summary>
    public string? Registry { get; init; }

    /// <summary>
    /// The folder the package is read from in place (a <c>path</c> dependency), relative to the project, with '/'
    /// separators; <see cref="Integrity"/> is then empty: nothing is downloaded, unpacked or hashed.
    /// </summary>
    public string? Path { get; init; }

    /// <summary>The Git source the package was taken from (<c>git+…@v1.2.0</c>), or null for a registry package.</summary>
    public string? Source { get; init; }

    /// <summary>The full commit hash <see cref="Source"/> resolved to; installs check that commit out.</summary>
    public string? Commit { get; init; }

    /// <summary>
    /// The key id (<c>ed25519:</c> + 40 hex digits) that signed this version in the registry, or null for an unsigned
    /// package. Pinned: frog refuses a later version signed by another key, or unsigned, unless told the signer
    /// changed (<c>--allow-signer-change</c>). Written only when present, so unsigned locks keep their bytes.
    /// </summary>
    public string? Signer { get; init; }

    /// <summary>
    /// The AI skills of this version the project accepted (Docs/PACKAGES.md, AI skills): skill name → <c>sha256:</c> of
    /// the skill's file in the archive. Off by default: a skill is exported to the agents only while its exact bytes are
    /// accepted here. A version whose skill changes is asked about again; <c>--frozen</c> refuses it. Written only when
    /// present (and then the lock is format 2), so a lock without accepted skills keeps its bytes.
    /// </summary>
    public IReadOnlyDictionary<string, string> AiSkills { get; init; } = Empty;

    private static readonly IReadOnlyDictionary<string, string> Empty = new SortedDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// <see cref="PackKind"/> for a pack (a package with no code whose dependencies are the packages it brings,
    /// Docs/DESIGN-PACKS.md), null for a library. Written only for a pack, so other locks keep their bytes; a frog
    /// older than packs ignores it.
    /// </summary>
    public string? Kind { get; init; }

    /// <summary>The <see cref="Kind"/> of a pack.</summary>
    public const string PackKind = "pack";

    /// <summary>Whether the entry is a pack's.</summary>
    public bool IsPack => Kind == PackKind;
}

/// <summary>One downloaded native file recorded in <c>frog.lock</c>.</summary>
/// <param name="Library">The logical library name.</param>
/// <param name="Platform">The .NET runtime identifier it is for.</param>
/// <param name="Url">Where it is downloaded from.</param>
/// <param name="Sha256">Its lowercase hex SHA-256.</param>
public sealed record FletLockedNativeFile(string Library, string Platform, string Url, string Sha256);

/// <summary>
/// The <c>frog.lock</c> file: the root ranges the lock was computed from, and every package of the
/// resolved graph with its exact version and archive hash. The bytes are a pure function of the
/// content — keys sorted ordinally, two-space indentation, LF, final newline — so the same
/// resolution always writes the same file on every machine. Packages of the default registry carry no
/// registry URL: they are content-addressed by <see cref="FletLockedLibrary.Integrity"/>, so any registry
/// that serves identical bytes satisfies it. A package of a named registry names it, and the lock's
/// <see cref="Registries"/> records that registry's address; a package read from a folder records the
/// folder and no hash. Format 2 is written only when one of those is present, so other locks keep the
/// bytes of format 1.
/// </summary>
public sealed class FletDependencyLock
{
    /// <summary>The format of a lock that uses nothing newer: its bytes are those of every earlier frog.</summary>
    public const int FormatVersion = 1;

    /// <summary>
    /// Format 2, shared with the other optional fields that came with it (a project's tools, a package's AI skills):
    /// each is optional, a reader takes a format 2 lock without any of them, and a lock that has none is written in
    /// format 1.
    /// </summary>
    public const int FormatVersionWithSources = 2;

    /// <summary>The newest format this frog reads; a higher one was written by a newer frog.</summary>
    public const int NewestFormatVersion = FormatVersionWithSources;

    /// <summary>What to run when a lock was written by a newer frog.</summary>
    public const string UpdateFrogHint = "Update frog: frog update --self";

    /// <summary>
    /// Whether <paramref name="bytes"/> are a lock whose <c>formatVersion</c> is above <see cref="NewestFormatVersion"/>:
    /// written by a newer frog, so the fix is to update frog, not to delete the lock.
    /// </summary>
    public static bool WrittenByNewerFrog(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("formatVersion", out JsonElement format) &&
                   format.ValueKind == JsonValueKind.Number && format.TryGetInt64(out long version) &&
                   version > NewestFormatVersion;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public FletDependencyLock(
        IReadOnlyDictionary<string, string> requires,
        IEnumerable<FletLockedLibrary> packages,
        IReadOnlyDictionary<string, string>? registries = null,
        IReadOnlyDictionary<string, string>? aliases = null)
    {
        ArgumentNullException.ThrowIfNull(requires);
        ArgumentNullException.ThrowIfNull(packages);
        Requires = new SortedDictionary<string, string>(requires.ToDictionary(), StringComparer.Ordinal);
        Packages = packages.OrderBy(package => package.Name, StringComparer.Ordinal).ToArray();
        Registries = new SortedDictionary<string, string>((registries ?? new Dictionary<string, string>()).ToDictionary(),
            StringComparer.Ordinal);
        if (Packages.Select(package => package.Name).Distinct(StringComparer.Ordinal).Count() != Packages.Count)
            throw new ArgumentException("A lock cannot pin the same package twice.", nameof(packages));
        if (Packages.FirstOrDefault(package => package.Registry is not null && !Registries.ContainsKey(package.Registry)) is { } unnamed)
            throw new ArgumentException($"'{unnamed.Name}' comes from the registry '{unnamed.Registry}', which the lock does not record.", nameof(packages));
        Aliases = new SortedDictionary<string, string>(
            (aliases ?? new Dictionary<string, string>()).ToDictionary(), StringComparer.Ordinal);
        foreach ((string alias, string target) in Aliases)
        {
            if (IsPinned(alias) || !IsPinned(target))
                throw new ArgumentException($"The alias '{alias}' must name a package the lock pins under another name.", nameof(aliases));
        }
    }

    /// <summary>The project's direct dependency ranges, by name, as written in the manifest.</summary>
    public IReadOnlyDictionary<string, string> Requires { get; }

    /// <summary>Every package of the graph, ordered by name: always its canonical name (<c>owner.name</c> once moved).</summary>
    public IReadOnlyList<FletLockedLibrary> Packages { get; }

    /// <summary>
    /// The old names this resolution met and the canonical package each stands for (<c>paged_map</c> →
    /// <c>frogengine.paged_map</c>): a manifest or a package that still says the old name gets the package the lock
    /// pins under the new one, and imports by the old name keep resolving, until <c>frog migrate</c> rewrites them.
    /// Written only when present, so locks without old names keep their bytes.
    /// </summary>
    public IReadOnlyDictionary<string, string> Aliases { get; }

    /// <summary>
    /// The project's tools (<c>tools { alice.fmt = "^1.4" }</c>), each locked in a graph of its own — a tool is a
    /// program of its own, so its dependencies never constrain the project's — that <c>frog x</c> runs at the locked
    /// version. Written only when present.
    /// </summary>
    public IReadOnlyDictionary<string, FletDependencyLock> Tools { get; init; } = new Dictionary<string, FletDependencyLock>();

    /// <summary>This lock with <paramref name="tools"/> as its tools.</summary>
    public FletDependencyLock WithTools(IReadOnlyDictionary<string, FletDependencyLock> tools) =>
        new(Requires, Packages, Registries, Aliases) { Tools = new SortedDictionary<string, FletDependencyLock>(tools.ToDictionary(), StringComparer.Ordinal) };

    /// <summary>Whether the locked tools are exactly those of <paramref name="tools"/>, at the same ranges.</summary>
    public bool MatchesTools(IReadOnlyList<FletProjectDependency> tools) =>
        tools.Count == Tools.Count &&
        tools.All(tool => Tools.TryGetValue(tool.Name, out FletDependencyLock? locked) &&
                          locked.Requires.TryGetValue(tool.Name, out string? range) &&
                          string.Equals(range, tool.Requirement, StringComparison.Ordinal));

    /// <summary>The name the lock pins <paramref name="name"/> under: its alias target, or the name itself.</summary>
    public string Canonical(string name) => Aliases.TryGetValue(name, out string? target) ? target : name;

    /// <summary>The named registries the packages come from: name → address (normalised URL, or folder as written).</summary>
    public IReadOnlyDictionary<string, string> Registries { get; }

    /// <summary>
    /// The format this lock is written in: 2 when it names a registry or a folder, holds tools, or holds accepted AI
    /// skills; else 1.
    /// </summary>
    public int Format =>
        Registries.Count > 0 || Tools.Count > 0 ||
        Packages.Any(package => package.Registry is not null || package.Path is not null || package.AiSkills.Count > 0)
            ? FormatVersionWithSources
            : FormatVersion;

    /// <summary>The same lock (requirements, registries, aliases and tools) over other packages.</summary>
    public FletDependencyLock WithPackages(IEnumerable<FletLockedLibrary> packages) => new(Requires, packages, Registries, Aliases) { Tools = Tools };

    /// <summary>
    /// The same lock without any accepted AI skill, its tools' included: what was installed, apart from what the
    /// project chose to show its agents. A tool's folder and its trust are checked against this.
    /// </summary>
    public FletDependencyLock WithoutAiSkills() =>
        new(Requires, Packages.Select(package => package.AiSkills.Count == 0 ? package : package with { AiSkills = Empty }), Registries, Aliases)
        {
            Tools = new SortedDictionary<string, FletDependencyLock>(Tools.ToDictionary(pair => pair.Key, pair => pair.Value.WithoutAiSkills()), StringComparer.Ordinal)
        };

    private static readonly IReadOnlyDictionary<string, string> Empty = new SortedDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The package pinned under <paramref name="name"/>, or under the name an alias gives it.</summary>
    public FletLockedLibrary? Find(string name) =>
        Packages.FirstOrDefault(package => string.Equals(package.Name, name, StringComparison.Ordinal)) ??
        (Aliases.TryGetValue(name, out string? target)
            ? Packages.FirstOrDefault(package => string.Equals(package.Name, target, StringComparison.Ordinal))
            : null);

    private bool IsPinned(string name) => Packages.Any(package => string.Equals(package.Name, name, StringComparison.Ordinal));

    /// <summary>Whether the lock was computed for exactly these manifest dependencies.</summary>
    public bool MatchesManifest(IReadOnlyList<FletProjectDependency> dependencies) =>
        dependencies.Count == Requires.Count &&
        dependencies.All(dependency => Requires.TryGetValue(dependency.Name, out string? range) &&
                                       string.Equals(range, dependency.Requirement, StringComparison.Ordinal));

    /// <summary>
    /// Whether the lock was computed for exactly this manifest: its dependencies, and every registry the lock names
    /// still at the address the manifest gives that name (a registry moved in <c>project.pad</c> outdates the lock).
    /// </summary>
    public bool MatchesManifest(FletPackageMetadata package)
    {
        ArgumentNullException.ThrowIfNull(package);
        return MatchesManifest(package.Dependencies) &&
               Registries.All(pair => package.Registries.TryGetValue(pair.Key, out string? address) &&
                                      string.Equals(RegistryAddress(address), pair.Value, StringComparison.Ordinal));
    }

    /// <summary>How the lock records a registry address: an HTTP URL normalised, a folder as written with '/'.</summary>
    public static string RegistryAddress(string address) =>
        FletRegistryAddress.IsHttp(address)
            ? FletRegistryAddress.Normalize(address, out _) ?? address
            : address.Replace('\\', '/');

    public byte[] ToBytes()
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions
               {
                   Indented = true,
                   Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
               }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", Format);
            if (Registries.Count > 0)
            {
                writer.WriteStartObject("registries");
                foreach ((string name, string address) in Registries)
                    writer.WriteString(name, address);
                writer.WriteEndObject();
            }
            writer.WriteStartObject("requires");
            foreach ((string name, string range) in Requires)
                writer.WriteString(name, range);
            writer.WriteEndObject();
            writer.WriteStartObject("packages");
            foreach (FletLockedLibrary package in Packages)
            {
                writer.WriteStartObject(package.Name);
                writer.WriteString("version", package.Version);
                if (package.Path is null)
                    writer.WriteString("integrity", package.Integrity);
                if (package.Froglet is not null)
                    writer.WriteString("froglet", package.Froglet);
                // Written only when granted, so the lock of pure packages keeps its exact earlier bytes.
                if (package.GrantedCapabilities.Count > 0)
                {
                    writer.WriteStartArray("capabilities");
                    foreach (string capability in package.GrantedCapabilities)
                        writer.WriteStringValue(capability);
                    writer.WriteEndArray();
                }
                writer.WriteStartObject("dependencies");
                foreach ((string name, string version) in package.Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    writer.WriteString(name, version);
                writer.WriteEndObject();
                // Both written only when present, so the lock of packages without native files keeps its bytes.
                if (package.NativeFiles.Count > 0)
                {
                    writer.WriteStartArray("natives");
                    foreach (FletLockedNativeFile file in package.NativeFiles
                                 .OrderBy(file => file.Library, StringComparer.Ordinal)
                                 .ThenBy(file => file.Platform, StringComparer.Ordinal))
                    {
                        writer.WriteStartObject();
                        writer.WriteString("library", file.Library);
                        writer.WriteString("platform", file.Platform);
                        writer.WriteString("sha256", file.Sha256);
                        writer.WriteString("url", file.Url);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }
                if (package.CargoAllowed)
                    writer.WriteBoolean("cargoAllowed", true);
                if (package.Source is not null)
                {
                    writer.WriteString("source", package.Source);
                    writer.WriteString("commit", package.Commit);
                }
                if (package.Signer is not null)
                    writer.WriteString("signer", package.Signer);
                if (package.Registry is not null)
                    writer.WriteString("registry", package.Registry);
                if (package.Path is not null)
                    writer.WriteString("path", package.Path);
                if (package.AiSkills.Count > 0)
                {
                    writer.WriteStartObject("aiSkills");
                    foreach ((string skill, string sha) in package.AiSkills.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                        writer.WriteString(skill, sha);
                    writer.WriteEndObject();
                }
                if (package.Kind is not null)
                    writer.WriteString("kind", package.Kind);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            // Written only when present, so a lock that met no old name keeps its exact earlier bytes.
            if (Aliases.Count > 0)
            {
                writer.WriteStartObject("aliases");
                foreach ((string alias, string target) in Aliases)
                    writer.WriteString(alias, target);
                writer.WriteEndObject();
            }
            // Written only when the project declares tools, so every other lock keeps its exact earlier bytes.
            if (Tools.Count > 0)
            {
                writer.WriteStartObject("tools");
                foreach ((string name, FletDependencyLock tool) in Tools.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(name);
                    using JsonDocument nested = JsonDocument.Parse(tool.ToBytes());
                    nested.RootElement.WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        string text = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal);
        return Encoding.UTF8.GetBytes(text + "\n");
    }

    /// <summary>Reads untrusted lock bytes; returns null with a reason when they are malformed.</summary>
    public static FletDependencyLock? Read(byte[] bytes, out string? error)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        error = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes);
            JsonElement root = document.RootElement;
            Expect(root.ValueKind == JsonValueKind.Object, "the lock must be a JSON object");
            Expect(root.TryGetProperty("formatVersion", out JsonElement format) && format.ValueKind == JsonValueKind.Number,
                "'formatVersion' is missing");
            Expect(format.TryGetInt64(out long writtenFormat), "'formatVersion' must be an integer");
            Expect(writtenFormat <= NewestFormatVersion,
                $"it is in format {writtenFormat}, written by a newer frog (this one reads up to format {NewestFormatVersion}); update frog");
            Expect(writtenFormat is FormatVersion or FormatVersionWithSources, $"unsupported format version {writtenFormat}");
            int formatVersion = (int)writtenFormat;
            bool sources = formatVersion == FormatVersionWithSources;
            Dictionary<string, string> registries = ReadRegistries(root, sources);

            Dictionary<string, string> requires = new(StringComparer.Ordinal);
            if (root.TryGetProperty("requires", out JsonElement requiresElement))
            {
                Expect(requiresElement.ValueKind == JsonValueKind.Object, "'requires' must be an object");
                foreach (JsonProperty property in requiresElement.EnumerateObject())
                {
                    Expect(FletPackageMetadataBuilder.IsValidPackageName(property.Name), $"invalid package name '{property.Name}'");
                    string range = property.Value.GetString() ?? "";
                    Expect(IsRequirement(range, sources ? registries : null), $"invalid range '{range}' for '{property.Name}'");
                    Expect(requires.TryAdd(property.Name, range), $"'{property.Name}' is required twice");
                }
            }

            List<FletLockedLibrary> packages = [];
            Expect(root.TryGetProperty("packages", out JsonElement packagesElement) &&
                   packagesElement.ValueKind == JsonValueKind.Object, "'packages' must be an object");
            HashSet<string> names = new(StringComparer.Ordinal);
            foreach (JsonProperty property in packagesElement.EnumerateObject())
            {
                string name = property.Name;
                Expect(FletPackageMetadataBuilder.IsValidPackageName(name), $"invalid package name '{name}'");
                Expect(names.Add(name), $"'{name}' is pinned twice");
                JsonElement entry = property.Value;
                Expect(entry.ValueKind == JsonValueKind.Object, $"'{name}' must be an object");
                string version = RequiredString(entry, "version", name);
                Expect(FletPackageMetadataBuilder.IsFullSemanticVersion(version, out _), $"invalid version '{version}' for '{name}'");
                string? path = ReadPath(entry, name, sources);
                string? registry = ReadRegistry(entry, name, sources, registries);
                Expect(path is null || registry is null, $"'{name}' cannot come from both a folder and a registry");
                string integrity = path is null ? RequiredString(entry, "integrity", name) : "";
                Expect(path is not null ? !entry.TryGetProperty("integrity", out _) : IsIntegrity(integrity),
                    path is not null ? $"'{name}' is read from a folder and has no integrity" : $"invalid integrity for '{name}'");
                string? froglet = entry.TryGetProperty("froglet", out JsonElement frogletElement)
                    ? frogletElement.GetString()
                    : null;
                List<string> capabilities = [];
                if (entry.TryGetProperty("capabilities", out JsonElement capabilitiesElement))
                {
                    Expect(capabilitiesElement.ValueKind == JsonValueKind.Array, $"capabilities of '{name}' must be an array");
                    foreach (JsonElement capability in capabilitiesElement.EnumerateArray())
                    {
                        string? text = capability.ValueKind == JsonValueKind.String ? capability.GetString() : null;
                        Expect(FletCapabilities.IsKnown(text), $"unknown capability '{text ?? capability.ToString()}' for '{name}'");
                        Expect(!capabilities.Contains(text!, StringComparer.Ordinal), $"'{name}' is granted '{text}' twice");
                        capabilities.Add(text!);
                    }
                }
                Dictionary<string, string> dependencies = new(StringComparer.Ordinal);
                if (entry.TryGetProperty("dependencies", out JsonElement dependenciesElement))
                {
                    Expect(dependenciesElement.ValueKind == JsonValueKind.Object, $"dependencies of '{name}' must be an object");
                    foreach (JsonProperty dependency in dependenciesElement.EnumerateObject())
                    {
                        string pinned = dependency.Value.GetString() ?? "";
                        Expect(FletPackageMetadataBuilder.IsFullSemanticVersion(pinned, out _),
                            $"invalid version '{pinned}' for dependency '{dependency.Name}' of '{name}'");
                        Expect(dependencies.TryAdd(dependency.Name, pinned), $"'{name}' depends twice on '{dependency.Name}'");
                    }
                }
                packages.Add(new FletLockedLibrary(name, version, integrity, froglet, dependencies,
                    capabilities.Count == 0 ? null : FletCapabilities.Normalize(capabilities))
                {
                    NativeFiles = ReadNativeFiles(entry, name),
                    CargoAllowed = ReadCargoAllowed(entry, name),
                    Source = ReadGitSource(entry, name, out string? commit),
                    Commit = commit,
                    Signer = ReadSigner(entry, name),
                    Registry = registry,
                    Path = path,
                    AiSkills = ReadAiSkills(entry, name, formatVersion),
                    Kind = ReadKind(entry, name)
                });
            }

            Dictionary<string, string> aliases = new(StringComparer.Ordinal);
            if (root.TryGetProperty("aliases", out JsonElement aliasesElement))
            {
                Expect(aliasesElement.ValueKind == JsonValueKind.Object, "'aliases' must be an object");
                foreach (JsonProperty property in aliasesElement.EnumerateObject())
                {
                    string alias = property.Name;
                    string? target = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
                    Expect(FletPackageNaming.IsValid(alias), $"invalid alias '{alias}'");
                    // An alias points one step, at a canonical owner.name the lock pins; never at another alias.
                    Expect(FletPackageNaming.IsQualified(target) && target != alias && names.Contains(target!),
                        $"the alias '{alias}' must point at an owner.name package the lock pins");
                    Expect(!names.Contains(alias), $"'{alias}' is both pinned and an alias");
                    Expect(aliases.TryAdd(alias, target!), $"the alias '{alias}' is given twice");
                }
            }

            foreach (FletLockedLibrary package in packages)
            {
                foreach ((string dependency, string version) in package.Dependencies)
                {
                    string pinnedAs = aliases.GetValueOrDefault(dependency, dependency);
                    Expect(packages.Any(other => other.Name == pinnedAs && other.Version == version),
                        $"'{package.Name}' depends on {dependency} {version}, which the lock does not pin");
                }
            }
            foreach (string required in requires.Keys)
                Expect(names.Contains(aliases.GetValueOrDefault(required, required)), $"required package '{required}' is not pinned");

            foreach (FletLockedLibrary package in packages.Where(package => package.Path is not null))
                Expect(package.Source is null && package.Signer is null && package.NativeFiles.Count == 0 && !package.CargoAllowed,
                    $"'{package.Name}' is read from a folder: it has no source, signer or native files");
            Dictionary<string, FletDependencyLock> tools = new(StringComparer.Ordinal);
            if (root.TryGetProperty("tools", out JsonElement toolsElement))
            {
                Expect(formatVersion == FormatVersionWithSources, $"'tools' needs format version {FormatVersionWithSources}");
                Expect(toolsElement.ValueKind == JsonValueKind.Object, "'tools' must be an object");
                foreach (JsonProperty property in toolsElement.EnumerateObject())
                {
                    Expect(FletPackageNaming.IsValid(property.Name), $"invalid tool name '{property.Name}'");
                    Expect(property.Value.ValueKind == JsonValueKind.Object && !property.Value.TryGetProperty("tools", out _),
                        $"the tool '{property.Name}' must be a lock of its own, without tools");
                    FletDependencyLock? tool = Read(Encoding.UTF8.GetBytes(property.Value.GetRawText()), out string? toolError);
                    Expect(tool is not null, $"the tool '{property.Name}': {toolError}");
                    Expect(tool!.Requires.Count == 1 && tool.Requires.ContainsKey(property.Name),
                        $"the tool '{property.Name}' must require itself and nothing else");
                    Expect(tools.TryAdd(property.Name, tool), $"the tool '{property.Name}' is locked twice");
                }
            }

            return new FletDependencyLock(requires, packages, registries, aliases) { Tools = tools };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            error = exception.Message;
            return null;
        }
    }

    /// <summary>A <c>requires</c> value: a range, a Git source, <c>path:&lt;folder&gt;</c> or <c>&lt;registry&gt;:&lt;range&gt;</c> (format 2).</summary>
    private static bool IsRequirement(string text, IReadOnlyDictionary<string, string>? registries)
    {
        if (FletGitSource.LooksLikeGit(text))
            return FletGitSource.TryParse(text, out _, out _);
        if (registries is not null && text.StartsWith("path:", StringComparison.Ordinal))
            return FletPackageMetadataBuilder.CheckDependencyPath(text[5..]) is null && !text.Contains('\\');
        int colon = text.IndexOf(':');
        if (colon >= 0)
            return registries is not null && registries.ContainsKey(text[..colon]) && FletVersionRange.TryParse(text[(colon + 1)..], out _);
        return FletVersionRange.TryParse(text, out _);
    }

    private static Dictionary<string, string> ReadRegistries(JsonElement root, bool sources)
    {
        Dictionary<string, string> registries = new(StringComparer.Ordinal);
        if (!root.TryGetProperty("registries", out JsonElement element))
            return registries;
        Expect(sources, "'registries' needs format version 2");
        Expect(element.ValueKind == JsonValueKind.Object, "'registries' must be an object");
        foreach (JsonProperty property in element.EnumerateObject())
        {
            Expect(FletRegistryAddress.IsValidName(property.Name), $"invalid registry name '{property.Name}'");
            string address = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString()! : "";
            Expect(FletRegistryAddress.IsHttp(address)
                    ? FletRegistryAddress.Normalize(address, out _) == address
                    : address.Length is > 0 and <= 1024 && !address.Contains("://", StringComparison.Ordinal) &&
                      !address.Contains('\\') && !address.Any(char.IsControl),
                $"invalid address for the registry '{property.Name}'");
            Expect(registries.TryAdd(property.Name, address), $"the registry '{property.Name}' is named twice");
        }
        return registries;
    }

    private static string? ReadPath(JsonElement entry, string name, bool sources)
    {
        if (!entry.TryGetProperty("path", out JsonElement path))
            return null;
        Expect(sources, $"'{name}' has a path, which needs format version 2");
        string text = path.ValueKind == JsonValueKind.String ? path.GetString()! : "";
        Expect(FletPackageMetadataBuilder.CheckDependencyPath(text) is null && !text.Contains('\\'), $"invalid path for '{name}'");
        return text;
    }

    private static string? ReadRegistry(JsonElement entry, string name, bool sources, IReadOnlyDictionary<string, string> registries)
    {
        if (!entry.TryGetProperty("registry", out JsonElement registry))
            return null;
        Expect(sources, $"'{name}' names a registry, which needs format version 2");
        string text = registry.ValueKind == JsonValueKind.String ? registry.GetString()! : "";
        Expect(registries.ContainsKey(text), $"'{name}' comes from the registry '{text}', which the lock does not record");
        return text;
    }

    private static string? ReadKind(JsonElement entry, string name)
    {
        if (!entry.TryGetProperty("kind", out JsonElement kind))
            return null;
        string? text = kind.ValueKind == JsonValueKind.String ? kind.GetString() : null;
        Expect(text == FletLockedLibrary.PackKind, $"invalid kind for '{name}'");
        return text;
    }

    private static string? ReadSigner(JsonElement entry, string name)
    {
        if (!entry.TryGetProperty("signer", out JsonElement signer))
            return null;
        string? text = signer.ValueKind == JsonValueKind.String ? signer.GetString() : null;
        Expect(text is { Length: 48 } && text.StartsWith("ed25519:", StringComparison.Ordinal) &&
               text[8..].All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f'),
            $"invalid signer for '{name}'");
        return text;
    }

    private static IReadOnlyDictionary<string, string> ReadAiSkills(JsonElement entry, string name, int formatVersion)
    {
        if (!entry.TryGetProperty("aiSkills", out JsonElement skills))
            return new SortedDictionary<string, string>(StringComparer.Ordinal);
        Expect(formatVersion >= FormatVersionWithSources, $"aiSkills of '{name}' needs lock format {FormatVersionWithSources}");
        Expect(skills.ValueKind == JsonValueKind.Object, $"aiSkills of '{name}' must be an object");
        SortedDictionary<string, string> accepted = new(StringComparer.Ordinal);
        foreach (JsonProperty skill in skills.EnumerateObject())
        {
            string? sha = skill.Value.ValueKind == JsonValueKind.String ? skill.Value.GetString() : null;
            Expect(skill.Name.Length is > 0 and <= 48 && skill.Name[0] is >= 'a' and <= 'z' &&
                   skill.Name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'), $"invalid AI skill name '{skill.Name}' for '{name}'");
            Expect(sha is not null && IsIntegrity(sha), $"invalid hash of the AI skill '{skill.Name}' of '{name}'");
            Expect(accepted.TryAdd(skill.Name, sha!), $"the AI skill '{skill.Name}' of '{name}' is given twice");
        }
        Expect(accepted.Count > 0, $"aiSkills of '{name}' is empty");
        return accepted;
    }

    private static string? ReadGitSource(JsonElement entry, string name, out string? commit)
    {
        commit = null;
        if (!entry.TryGetProperty("source", out JsonElement source))
            return null;
        string spec = source.ValueKind == JsonValueKind.String ? source.GetString()! : "";
        Expect(FletGitSource.TryParse(spec, out FletGitSource? git, out _) && git!.Spec == spec, $"invalid Git source for '{name}'");
        commit = RequiredString(entry, "commit", name);
        Expect(commit.Length == 40 && commit.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f'),
            $"invalid commit for '{name}'");
        return spec;
    }

    private static bool ReadCargoAllowed(JsonElement entry, string name)
    {
        if (!entry.TryGetProperty("cargoAllowed", out JsonElement cargo))
            return false;
        Expect(cargo.ValueKind is JsonValueKind.True or JsonValueKind.False, $"'cargoAllowed' of '{name}' must be true or false");
        return cargo.GetBoolean();
    }

    private static FletLockedNativeFile[] ReadNativeFiles(JsonElement entry, string name)
    {
        if (!entry.TryGetProperty("natives", out JsonElement natives))
            return [];
        Expect(natives.ValueKind == JsonValueKind.Array, $"natives of '{name}' must be an array");
        List<FletLockedNativeFile> files = [];
        foreach (JsonElement native in natives.EnumerateArray())
        {
            Expect(native.ValueKind == JsonValueKind.Object, $"each native file of '{name}' must be an object");
            string library = RequiredString(native, "library", name);
            string platform = RequiredString(native, "platform", name);
            string url = RequiredString(native, "url", name);
            string sha256 = RequiredString(native, "sha256", name);
            Expect(library.Length > 0 && library.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'),
                $"invalid native library name '{library}' for '{name}'");
            Expect(FletNativeLibrary.KnownPlatforms.Contains(platform, StringComparer.Ordinal),
                $"unknown platform '{platform}' for '{name}'");
            Expect(FletNativeFiles.IsDownloadUrl(url), $"native file URL '{url}' of '{name}' is not https");
            Expect(FletNativeFiles.TryParseSha256("sha256:" + sha256, out string hex) && hex == sha256,
                $"invalid sha256 for native library '{library}' of '{name}'");
            Expect(!files.Any(file => file.Library == library && file.Platform == platform),
                $"'{name}' locks native library '{library}' for {platform} twice");
            files.Add(new FletLockedNativeFile(library, platform, url, sha256));
        }
        return files
            .OrderBy(file => file.Library, StringComparer.Ordinal)
            .ThenBy(file => file.Platform, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Formats a SHA-256 digest the way the lock stores it.</summary>
    public static string FormatIntegrity(ReadOnlySpan<byte> sha256) =>
        "sha256:" + Convert.ToHexString(sha256).ToLowerInvariant();

    private static readonly SearchValues<char> LowerHexDigits = SearchValues.Create("0123456789abcdef");

    public static bool IsIntegrity(string text) =>
        text.Length == 7 + 64 && text.StartsWith("sha256:", StringComparison.Ordinal) &&
        !text.AsSpan(7).ContainsAnyExcept(LowerHexDigits);

    private static string RequiredString(JsonElement element, string property, string owner)
    {
        Expect(element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String,
            $"'{owner}' has no '{property}'");
        return value.GetString()!;
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new FormatException(message);
    }
}
