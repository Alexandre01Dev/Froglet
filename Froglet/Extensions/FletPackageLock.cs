using System.Text;
using System.Text.Json;
using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.Extensions;

/// <summary>One pinned dependency edge.</summary>
public sealed record FletLockedDependency(string Id, string Version);

/// <summary>One pinned JSON document. Hash covers its exact bytes, including any UTF-8 BOM.</summary>
public sealed record FletLockedPackage(string Id, string Version, string Source, string Sha256,
    IReadOnlyList<FletLockedDependency> Dependencies);

/// <summary>Versioned, deterministic lock data. Creation and saving are always explicit host operations.</summary>
public sealed record FletPackageLock(IReadOnlyList<FletPackageRequirement> Roots, IReadOnlyList<FletLockedPackage> Packages)
{
    public const int FormatVersion = 1;

    public static FletPackageLock Create(IReadOnlyList<FletPackageRequirement> roots, FletPackageSet set)
    {
        Dictionary<string, FletPackage> byId = set.Packages.ToDictionary(p => p.Id, StringComparer.Ordinal);
        return new FletPackageLock(roots.OrderBy(r => r.Id, StringComparer.Ordinal).ToArray(),
            set.Packages.OrderBy(p => p.Id, StringComparer.Ordinal).Select(p => new FletLockedPackage(
                p.Id, p.SemanticVersion, p.SourcePath, p.ContentHash,
                p.Dependencies.OrderBy(d => d.Id, StringComparer.Ordinal)
                    .Select(d => new FletLockedDependency(d.Id, byId[d.Id].SemanticVersion)).ToArray())).ToArray());
    }

    /// <summary>Serializes in stable order as UTF-8 JSON with LF and a final newline.</summary>
    public byte[] ToBytes()
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", FormatVersion);
            writer.WriteStartArray("roots");
            foreach (FletPackageRequirement root in Roots.OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", root.Id);
                writer.WriteString("constraint", root.Constraint);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("packages");
            foreach (FletLockedPackage package in Packages.OrderBy(p => p.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", package.Id);
                writer.WriteString("version", package.Version);
                writer.WriteString("source", package.Source);
                writer.WriteString("sha256", package.Sha256);
                writer.WriteStartArray("dependencies");
                foreach (FletLockedDependency dependency in package.Dependencies.OrderBy(d => d.Id, StringComparer.Ordinal))
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", dependency.Id);
                    writer.WriteString("version", dependency.Version);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n");
    }

    /// <summary>Reads untrusted lock bytes; malformed or unsupported data reports FLET1719.</summary>
    public static FletPackageLock? Read(byte[] bytes, DiagnosticBag diagnostics, SourceText source, TextSpan span)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes);
            JsonElement root = document.RootElement;
            CheckFields(root, "formatVersion", "roots", "packages");
            if (root.GetProperty("formatVersion").GetInt32() != FormatVersion)
                throw new FormatException("Unsupported lock format version.");
            List<FletPackageRequirement> roots = [];
            foreach (JsonElement entry in root.GetProperty("roots").EnumerateArray())
            {
                CheckFields(entry, "id", "constraint");
                string id = Required(entry, "id");
                string constraint = Required(entry, "constraint");
                if (!FletVersionConstraint.TryParse(constraint, out _)) throw new FormatException("Invalid root constraint.");
                roots.Add(new FletPackageRequirement(id, constraint));
            }
            List<FletLockedPackage> packages = [];
            foreach (JsonElement entry in root.GetProperty("packages").EnumerateArray())
            {
                CheckFields(entry, "id", "version", "source", "sha256", "dependencies");
                string version = Required(entry, "version");
                string hash = Required(entry, "sha256");
                if (!FletSemanticVersion.TryParse(version, out _) || hash.Length != 64 ||
                    hash.Any(c => !Uri.IsHexDigit(c))) throw new FormatException("Invalid version or SHA-256 hash.");
                List<FletLockedDependency> dependencies = [];
                foreach (JsonElement dep in entry.GetProperty("dependencies").EnumerateArray())
                {
                    CheckFields(dep, "id", "version");
                    string depVersion = Required(dep, "version");
                    if (!FletSemanticVersion.TryParse(depVersion, out _)) throw new FormatException("Invalid dependency version.");
                    dependencies.Add(new FletLockedDependency(Required(dep, "id"), depVersion));
                }
                if (dependencies.Select(d => d.Id).Distinct(StringComparer.Ordinal).Count() != dependencies.Count)
                    throw new FormatException("Duplicate dependency id.");
                packages.Add(new FletLockedPackage(Required(entry, "id"), version, Required(entry, "source"),
                    hash.ToUpperInvariant(), dependencies));
            }
            if (roots.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count() != roots.Count ||
                packages.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != packages.Count)
                throw new FormatException("Duplicate package id.");
            return new FletPackageLock(roots, packages);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException or KeyNotFoundException or OverflowException)
        {
            diagnostics.Report("FLET1719", $"Invalid froglet.lock: {exception.Message}", source, span);
            return null;
        }
    }

    /// <summary>Loads pinned bytes from supplied sources and verifies roots, hashes and the entire dependency graph.</summary>
    public FletPackageSet? Load(IReadOnlyList<FletPackageRequirement> roots, IReadOnlyList<IFletPackageSource> sources,
        DiagnosticBag diagnostics, SourceText source, TextSpan span)
    {
        int initialErrors = diagnostics.Count;
        if (Roots.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count() != Roots.Count ||
            roots.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count() != roots.Count)
            return Mismatch("duplicate root id");
        if (!Roots.OrderBy(r => r.Id, StringComparer.Ordinal).SequenceEqual(roots.OrderBy(r => r.Id, StringComparer.Ordinal)))
            return Mismatch("root requirements changed");
        if (Packages.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != Packages.Count)
            return Mismatch("duplicate package id");
        List<FletPackage> loaded = [];
        foreach (FletLockedPackage entry in Packages.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            IReadOnlyList<FletPackage> candidates = FletPackageSourceResolver.ReadCandidates(entry.Id, sources, diagnostics, source, span);
            FletPackage? match = candidates.FirstOrDefault(p => p.SourcePath == entry.Source &&
                p.SemanticVersion == entry.Version && p.ContentHash == entry.Sha256);
            if (match is null) return Mismatch($"'{entry.Id}' at '{entry.Source}' is missing or its version or SHA-256 changed");
            loaded.Add(match);
        }
        if (diagnostics.Count != initialErrors) return null;
        FletPackageSet set = FletPackageResolver.Resolve(loaded, diagnostics, source, span);
        if (diagnostics.Count != initialErrors) return null;
        Dictionary<string, FletPackage> byId = loaded.ToDictionary(p => p.Id, StringComparer.Ordinal);
        HashSet<string> reachable = new(StringComparer.Ordinal);
        Stack<string> pending = new(roots.Select(r => r.Id));
        foreach (FletPackageRequirement root in roots)
        {
            if (!byId.TryGetValue(root.Id, out FletPackage? package) ||
                !FletVersionConstraint.TryParse(root.Constraint, out FletVersionConstraint constraint) ||
                !FletSemanticVersion.TryParse(package.SemanticVersion, out FletSemanticVersion version) || !constraint.Matches(version))
                return Mismatch($"root '{root.Id}' does not match");
        }
        while (pending.TryPop(out string? id))
        {
            if (!reachable.Add(id)) continue;
            foreach (FletPackageDependency dep in byId[id].Dependencies) pending.Push(dep.Id);
        }
        if (reachable.Count != loaded.Count) return Mismatch("lock contains unreachable packages");
        FletPackageLock actual = Create(roots, set);
        if (!ToBytes().AsSpan().SequenceEqual(actual.ToBytes())) return Mismatch("dependency graph changed");
        return set;

        FletPackageSet? Mismatch(string reason)
        {
            diagnostics.Report("FLET1720", $"froglet.lock does not match: {reason}; update the lock explicitly.", source, span);
            return null;
        }
    }

    private static string Required(JsonElement element, string property)
    {
        string? value = element.GetProperty(property).GetString();
        return !string.IsNullOrWhiteSpace(value) ? value : throw new FormatException($"'{property}' is required.");
    }

    private static void CheckFields(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new FormatException("Expected an object.");
        string[] fields = element.EnumerateObject().Select(p => p.Name).ToArray();
        if (fields.Length != names.Length || fields.Distinct(StringComparer.Ordinal).Count() != names.Length ||
            fields.Any(field => !names.Contains(field, StringComparer.Ordinal)))
            throw new FormatException("Missing, duplicate or unknown lock fields.");
    }
}
