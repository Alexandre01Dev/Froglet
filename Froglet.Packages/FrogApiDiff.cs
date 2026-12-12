using System.Text.Json;
using Froglet.Extensions;

namespace Froglet.Packages;

/// <summary>What changed in one symbol or module of a package's public API between two versions.</summary>
public enum FrogApiChangeKind
{
    /// <summary>A module, a declaration or a member the old API had and the new one has not: breaking.</summary>
    Removed,

    /// <summary>The same symbol with another signature or kind: breaking (a caller or an implementation may no longer fit).</summary>
    Changed,

    /// <summary>A member added to an exported interface: breaking, since a class that implemented it no longer does.</summary>
    AddedToInterface,

    /// <summary>A new module or declaration: compatible.</summary>
    Added
}

/// <param name="Kind">What happened.</param>
/// <param name="Name">The symbol's qualified name (<c>weather.model.Forecast.temperature</c>) or a module's name.</param>
/// <param name="Before">The old signature, or null when it was added.</param>
/// <param name="After">The new signature, or null when it was removed.</param>
public sealed record FrogApiChange(FrogApiChangeKind Kind, string Name, string? Before, string? After)
{
    public bool IsBreaking => Kind != FrogApiChangeKind.Added;
}

/// <summary>The version bump a set of API changes needs, SemVer's rule with Cargo's and npm's reading of 0.x.</summary>
public enum FrogApiBump
{
    None,
    Patch,
    Minor,
    Major
}

/// <summary>
/// The comparison of two public APIs, each the <c>api.json</c> of a package (FrogDocModel, <c>frog doc --json</c>,
/// what <c>frog publish</c> puts in the archive): the exported declarations of the modules its dependents may import,
/// without its internal ones. Signatures are compared as the parser writes them.
/// </summary>
public sealed class FrogApiDiff
{
    private FrogApiDiff(string package, string? oldVersion, string? newVersion, IReadOnlyList<FrogApiChange> changes)
    {
        Package = package;
        OldVersion = oldVersion;
        NewVersion = newVersion;
        Changes = changes;
    }

    public string Package { get; }

    public string? OldVersion { get; }

    public string? NewVersion { get; }

    /// <summary>Breaking changes first, then additions, each group by name.</summary>
    public IReadOnlyList<FrogApiChange> Changes { get; }

    public bool IsBreaking => Changes.Any(change => change.IsBreaking);

    /// <summary>
    /// The smallest bump the changes need: breaking ones the major version (the minor one below 1.0.0), additions the
    /// minor version (the patch one below 1.0.0), none at all a patch.
    /// </summary>
    public FrogApiBump Required
    {
        get
        {
            bool unstable = FletSemanticVersion.TryParse(OldVersion, out FletSemanticVersion old) && old.Major == 0;
            if (IsBreaking)
                return unstable ? FrogApiBump.Minor : FrogApiBump.Major;
            if (Changes.Count > 0)
                return unstable ? FrogApiBump.Patch : FrogApiBump.Minor;
            return FrogApiBump.Patch;
        }
    }

    /// <summary>The bump from the old version to the new one, or null when either is missing or unreadable.</summary>
    public FrogApiBump? Actual
    {
        get
        {
            if (!FletSemanticVersion.TryParse(OldVersion, out FletSemanticVersion old) ||
                !FletSemanticVersion.TryParse(NewVersion, out FletSemanticVersion current))
                return null;
            if (current.Major != old.Major)
                return current.Major > old.Major ? FrogApiBump.Major : FrogApiBump.None;
            if (current.Minor != old.Minor)
                return current.Minor > old.Minor ? FrogApiBump.Minor : FrogApiBump.None;
            if (current.Patch != old.Patch)
                return current.Patch > old.Patch ? FrogApiBump.Patch : FrogApiBump.None;
            return FrogApiBump.None;
        }
    }

    /// <summary>Whether the new version's number says at least what the changes need; true without versions to compare.</summary>
    public bool VersionFits => Actual is not { } actual || actual >= Required;

    /// <summary>Compares two <c>api.json</c> documents (<see cref="FrogDocModel.ToJson"/>).</summary>
    public static FrogApiDiff Compare(ReadOnlySpan<byte> before, ReadOnlySpan<byte> after)
    {
        Api old = Api.Read(before);
        Api current = Api.Read(after);
        List<FrogApiChange> changes = [];

        foreach (string module in old.Modules.Where(module => !current.Modules.Contains(module)))
            changes.Add(new FrogApiChange(FrogApiChangeKind.Removed, module, "module " + module, null));
        foreach (string module in current.Modules.Where(module => !old.Modules.Contains(module)))
            changes.Add(new FrogApiChange(FrogApiChangeKind.Added, module, null, "module " + module));

        foreach ((string id, Symbol symbol) in old.Symbols)
        {
            // A member of a removed declaration is said once, with its declaration.
            if (!current.Symbols.TryGetValue(id, out Symbol? now))
            {
                if (symbol.Parent is null || current.Symbols.ContainsKey(symbol.Parent))
                    changes.Add(new FrogApiChange(FrogApiChangeKind.Removed, symbol.Name, symbol.Signature, null));
                continue;
            }
            if (symbol.Kind != now.Kind || symbol.Signature != now.Signature)
                changes.Add(new FrogApiChange(FrogApiChangeKind.Changed, symbol.Name, symbol.Signature, now.Signature));
        }
        foreach ((string id, Symbol symbol) in current.Symbols)
        {
            if (old.Symbols.ContainsKey(id) || symbol.Parent is { } parent && !old.Symbols.ContainsKey(parent))
                continue;
            bool toInterface = symbol.Parent is { } owner && old.Symbols.TryGetValue(owner, out Symbol? declaration) &&
                               declaration.Kind == "interface" && symbol.Kind == "method";
            changes.Add(new FrogApiChange(toInterface ? FrogApiChangeKind.AddedToInterface : FrogApiChangeKind.Added,
                symbol.Name, null, symbol.Signature));
        }

        List<FrogApiChange> ordered = [.. changes
            .OrderBy(change => change.IsBreaking ? 0 : 1)
            .ThenBy(change => change.Name, StringComparer.Ordinal)
            .ThenBy(change => change.Kind)];
        return new FrogApiDiff(current.Package ?? old.Package ?? "", old.Version, current.Version, ordered);
    }

    private sealed record Symbol(string Name, string Kind, string Signature, string? Parent);

    private sealed record Api(string? Package, string? Version, HashSet<string> Modules, Dictionary<string, Symbol> Symbols)
    {
        public static Api Read(ReadOnlySpan<byte> json)
        {
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json.ToArray(), new JsonDocumentOptions { MaxDepth = 16 });
            }
            catch (JsonException exception)
            {
                throw new FrogPackageException("An API description is not valid JSON: " + exception.Message,
                    "Give a package folder, its api.json (frog doc --json) or a published version.");
            }
            using (document)
            {
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("items", out JsonElement items) ||
                    items.ValueKind != JsonValueKind.Array)
                {
                    throw new FrogPackageException("An API description has no 'items': it is not a package's api.json.",
                        "Give a package folder, its api.json (frog doc --json) or a published version.");
                }
                string? package = null;
                string? version = null;
                if (root.TryGetProperty("package", out JsonElement header) && header.ValueKind == JsonValueKind.Object)
                {
                    package = Text(header, "name");
                    version = Text(header, "version");
                }
                HashSet<string> modules = new(StringComparer.Ordinal);
                if (root.TryGetProperty("modules", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement module in list.EnumerateArray())
                    {
                        if (module.ValueKind == JsonValueKind.Object && Text(module, "name") is { } name)
                            modules.Add(name);
                    }
                }
                Dictionary<string, Symbol> symbols = new(StringComparer.Ordinal);
                foreach (JsonElement item in items.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object || Text(item, "id") is not { } id)
                        continue;
                    symbols[id] = new Symbol(Text(item, "qualified_name") ?? Text(item, "name") ?? id,
                        Text(item, "kind") ?? "", Text(item, "signature") ?? "", Text(item, "parent"));
                }
                return new Api(package, version, modules, symbols);
            }
        }

        private static string? Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}
