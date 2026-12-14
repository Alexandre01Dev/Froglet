using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.ProjectSystem.Bundled;

/// <summary>
/// Reads the <c>project.pad</c> of a bundled package (Docs/DESIGN-BUNDLED-PACKAGES.md §3): the project block of any
/// package, read by <see cref="FletManifestSyntax"/>, with the keys only <c>std</c> and <c>froglet</c> may use
/// (<c>bundled</c>, <c>kind</c>, <c>modules</c>, <c>internal</c>, <c>aliases</c>, <c>implementation</c>) and without
/// the ones a toolchain package cannot have (<c>version</c>, <c>froglet</c>: both are the toolchain's; dependencies,
/// natives, startup code). These manifests ship inside the toolchain, so an error is a bug of the build: every one is
/// reported, with its line, and none is skipped.
/// </summary>
public static class FletBundledManifestReader
{
    /// <summary>The owners of bundled packages, and only of them.</summary>
    public static IReadOnlyList<string> Owners { get; } = ["std", "froglet"];

    /// <summary>The longest segment of a package or module name.</summary>
    public const int MaxSegmentLength = 64;

    /// <summary>The longest C# type name an <c>implementation</c> entry may hold.</summary>
    public const int MaxTypeNameLength = 512;

    private const string BundledKey = "bundled";
    private const string KindKey = "kind";
    private const string DescriptionKey = "description";
    private const string LicenseKey = "license";
    private const string KeywordsKey = "keywords";
    private const string CapabilitiesKey = "capabilities";
    private const string PlatformsKey = "platforms";
    private const string TiersKey = "tiers";
    private const string ModulesKey = "modules";
    private const string InternalKey = "internal";
    private const string AliasesKey = "aliases";
    private const string ImplementationKey = "implementation";
    private const string ExtensionKey = "extension";

    /// <summary>Keys of an ordinary manifest that a bundled package must not have, with the reason.</summary>
    private static readonly IReadOnlyDictionary<string, string> RefusedKeys = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["version"] = "a bundled package's version is the toolchain's",
        ["froglet"] = "a bundled package always matches the toolchain that ships it",
        ["dependencies"] = "a bundled package depends on nothing it does not ship with",
        ["native"] = "a bundled package's native code is the toolchain's (name it in implementation)",
        ["startup"] = "a bundled package runs no startup code",
        ["upstream"] = "a bundled package has no upstream",
        ["registry"] = "a bundled package comes from no registry",
        ["include"] = "a bundled package's modules are listed with modules",
        ["features"] = "a bundled package declares no language feature",
        ["forbid"] = "forbid belongs to the project that uses packages",
    };

    /// <summary>
    /// Reads one manifest. <paramref name="folderName"/> is the package's folder under <c>Bundled/</c>, which must be
    /// its name; <paramref name="files"/> are the folder's files. Returns null when <paramref name="errors"/> got any.
    /// </summary>
    public static FletBundledPackage? Read(string folderName, string text, IReadOnlyList<string> files, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(folderName);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(errors);

        string path = folderName + "/" + FletProjectManifest.DefaultFileName;
        int before = errors.Count;
        SourceText source = SourceText.From(text, path);

        if (!FletManifestSyntax.IsBlock(text))
        {
            errors.Add($"{path}: a bundled manifest is a project block: project std.name {{ … }}.");
            return null;
        }

        DiagnosticBag diagnostics = new();
        FletManifestDocument? document = FletManifestSyntax.Parse(source, diagnostics);
        foreach (Diagnostic diagnostic in diagnostics)
            errors.Add($"{path}:{diagnostic.Position.Line}: {diagnostic.Code} {diagnostic.Message}");
        if (document is null || errors.Count > before)
            return null;

        Context context = new(source, path, errors);
        string name = document.Name?.Text ?? string.Empty;
        if (document.Name is null)
            context.Error(document.ProjectKeyword, "a bundled package has a name: project std.name { … }.");
        else if (NameRefusal(name) is { } refusal)
            context.Error(document.Name.Span, refusal);
        else if (!string.Equals(name, folderName, StringComparison.Ordinal))
            context.Error(document.Name.Span, $"the package '{name}' must live in the folder Bundled/{name}, not Bundled/{folderName}.");

        bool bundled = false;
        FletBundledPackageKind kind = FletBundledPackageKind.Library;
        string? description = null;
        string? license = null;
        List<string> keywords = [];
        List<string> capabilities = [];
        List<string> platforms = [];
        List<string> tiers = [];
        List<string> modules = [];
        List<string> internalModules = [];
        List<string> aliases = [];
        Dictionary<string, IReadOnlyList<string>> implementation = new(StringComparer.Ordinal);
        string? extension = null;
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (FletManifestEntrySyntax entry in document.Entries)
        {
            string key = entry.Key.Text;
            if (!seen.Add(key))
            {
                context.Error(entry.Key.Span, $"'{key}' is written twice.");
                continue;
            }

            if (RefusedKeys.TryGetValue(key, out string? reason))
            {
                context.Error(entry.Key.Span, $"'{key}' is refused here: {reason}.");
                continue;
            }

            switch (key)
            {
                case BundledKey:
                    if (context.Statement(entry, allowEmpty: true) is { Count: > 0 } extra)
                        context.Error(extra[0].Span, "bundled takes nothing after it.");
                    bundled = true;
                    break;
                case KindKey:
                    kind = ReadKind(context, entry);
                    break;
                case DescriptionKey:
                    description = context.Text(entry);
                    break;
                case LicenseKey:
                    license = context.Text(entry);
                    break;
                case KeywordsKey:
                    keywords = context.Names(entry, IsKeyword, "a keyword is lowercase letters, digits and -");
                    break;
                case CapabilitiesKey:
                    capabilities = context.Names(entry, FletCapabilities.IsKnown,
                        "not a capability (" + string.Join(", ", FletCapabilities.All) + ")");
                    break;
                case PlatformsKey:
                    platforms = context.Names(entry, IsSegment, "a platform is a lowercase word");
                    break;
                case TiersKey:
                    tiers = context.Names(entry, FletBundledTiers.IsKnown,
                        "not a tier (" + string.Join(", ", FletBundledTiers.All) + ")");
                    break;
                case ModulesKey:
                    modules = context.Names(entry, IsModuleName, "a module path is lowercase words joined by '.'");
                    break;
                case InternalKey:
                    internalModules = context.Names(entry, IsModuleName, "a module path is lowercase words joined by '.'");
                    break;
                case AliasesKey:
                    aliases = context.Names(entry, IsModuleName, "a module path is lowercase words joined by '.'");
                    break;
                case ImplementationKey:
                    implementation = ReadImplementation(context, entry);
                    break;
                case ExtensionKey:
                    extension = context.Text(entry);
                    if (extension is not null && !files.Contains(extension, StringComparer.Ordinal))
                        context.Error(entry.Value!.Span, $"extension names a file of the folder; there is no '{extension}'.");
                    break;
                default:
                    context.Error(entry.Key.Span, $"'{key}' is not a key of a bundled manifest.");
                    break;
            }
        }

        if (!bundled)
            context.Error(document.ProjectKeyword, "a package under Bundled/ says so: add the line 'bundled'.");
        if (description is null)
            context.Error(document.ProjectKeyword, "a bundled package has a description.");
        if (license is null)
            context.Error(document.ProjectKeyword, "a bundled package has a license.");
        if (kind == FletBundledPackageKind.Library && modules.Count == 0)
            context.Error(document.ProjectKeyword, "a library lists the modules it provides: modules std.name.");
        // A package that only brings syntax may have no C# type at all: its lowering is declarative or written in Froglet.
        if (implementation.Count == 0 && extension is null)
            context.Error(document.ProjectKeyword, "a bundled package names the C# types behind it in implementation { … }.");
        if (aliases.Count > 0 && modules.Count != 1)
            context.Error(document.ProjectKeyword, "aliases are older paths of the package's one module: list exactly one module.");

        HashSet<string> claimed = new(StringComparer.Ordinal);
        foreach (string module in modules.Concat(internalModules).Concat(aliases))
        {
            if (!claimed.Add(module))
                context.Error(document.ProjectKeyword, $"the module '{module}' is listed twice.");
        }

        if (errors.Count > before)
            return null;

        return new FletBundledPackage(
            name,
            kind,
            description!,
            license!,
            keywords,
            FletCapabilities.Normalize(capabilities),
            platforms,
            FletBundledTiers.Normalize(tiers),
            modules,
            internalModules,
            aliases,
            implementation,
            files.Order(StringComparer.Ordinal).ToArray())
        {
            Extension = extension
        };
    }

    /// <summary>Why a name cannot be a bundled package's, or null: <c>owner.name</c>, a standard owner or the JVM target bridge.</summary>
    public static string? NameRefusal(string name)
    {
        string[] segments = name.Split('.');
        if (segments.Length != 2 || !IsSegment(segments[0]) || !IsSegment(segments[1]))
            return $"'{name}' is not a package name: owner.name, two lowercase words.";
        if (name != "interop.jvm" && !Owners.Contains(segments[0], StringComparer.Ordinal))
            return $"'{name}' cannot be bundled: only std and froglet own bundled packages apart from interop.jvm.";
        return null;
    }

    /// <summary>A lowercase word: a letter, then letters, digits and <c>_</c>, at most <see cref="MaxSegmentLength"/>.</summary>
    public static bool IsSegment(string text)
    {
        if (text.Length is 0 or > MaxSegmentLength || text[0] is < 'a' or > 'z')
            return false;
        foreach (char c in text)
        {
            if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))
                return false;
        }

        return true;
    }

    /// <summary>A module path: one or more segments joined by <c>.</c> (<c>std</c>, <c>std.dom</c>, <c>nativeplatform</c>).</summary>
    public static bool IsModuleName(string text) =>
        text.Split('.').All(IsSegment);

    /// <summary>A C# type's full name: identifiers joined by <c>.</c>, at most <see cref="MaxTypeNameLength"/>.</summary>
    public static bool IsTypeName(string text)
    {
        if (text.Length is 0 or > MaxTypeNameLength)
            return false;
        foreach (string part in text.Split('.'))
        {
            if (part.Length == 0 || !(char.IsAsciiLetter(part[0]) || part[0] == '_'))
                return false;
            foreach (char c in part)
            {
                if (!(char.IsAsciiLetterOrDigit(c) || c == '_'))
                    return false;
            }
        }

        return true;
    }

    private static bool IsKeyword(string text) =>
        text.Length is > 0 and <= MaxSegmentLength
        && text[0] is >= 'a' and <= 'z'
        && text.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    private static FletBundledPackageKind ReadKind(Context context, FletManifestEntrySyntax entry)
    {
        IReadOnlyList<FletManifestValue>? values = context.Statement(entry, allowEmpty: false);
        if (values is null)
            return FletBundledPackageKind.Library;
        if (values.Count != 1)
        {
            context.Error(entry.Key.Span, "kind takes one word: library, syntax or feature.");
            return FletBundledPackageKind.Library;
        }

        switch (values[0].Text)
        {
            case "library":
                return FletBundledPackageKind.Library;
            case "syntax":
                return FletBundledPackageKind.Syntax;
            case "feature":
                return FletBundledPackageKind.Feature;
            default:
                context.Error(values[0].Span, $"'{values[0].Text}' is not a kind: library, syntax or feature.");
                return FletBundledPackageKind.Library;
        }
    }

    private static Dictionary<string, IReadOnlyList<string>> ReadImplementation(Context context, FletManifestEntrySyntax entry)
    {
        Dictionary<string, IReadOnlyList<string>> roles = new(StringComparer.Ordinal);
        if (entry.Shape != FletManifestEntryShape.Block || entry.Arguments.Count > 0)
        {
            context.Error(entry.Key.Span, "implementation is a block: implementation { module = \"Namespace.Type\" }.");
            return roles;
        }

        foreach (FletManifestEntrySyntax role in entry.Entries)
        {
            string key = role.Key.Text;
            if (!FletBundledRoles.All.Contains(key, StringComparer.Ordinal))
            {
                context.Error(role.Key.Span, $"'{key}' is not a role: {string.Join(", ", FletBundledRoles.All)}.");
                continue;
            }

            if (roles.ContainsKey(key))
            {
                context.Error(role.Key.Span, $"the role '{key}' is written twice: give a list.");
                continue;
            }

            if (role.Shape != FletManifestEntryShape.Property || role.Value is null)
            {
                context.Error(role.Key.Span, $"{key} = \"Namespace.Type\", or a list of them.");
                continue;
            }

            IReadOnlyList<FletManifestValue> values = role.Value.Kind == FletManifestValueKind.List
                ? role.Value.Items
                : [role.Value];
            List<string> types = [];
            foreach (FletManifestValue value in values)
            {
                if (value.Kind != FletManifestValueKind.String || !IsTypeName(value.Text))
                    context.Error(value.Span, $"{key} names a C# type in quotes: \"Namespace.Type\".");
                else if (types.Contains(value.Text, StringComparer.Ordinal))
                    context.Error(value.Span, $"'{value.Text}' is listed twice.");
                else
                    types.Add(value.Text);
            }

            if (values.Count == 0)
                context.Error(role.Value.Span, $"{key} names at least one type.");
            roles[key] = types;
        }

        return roles;
    }

    private sealed class Context(SourceText source, string path, List<string> errors)
    {
        public void Error(TextSpan span, string message) =>
            errors.Add($"{path}:{source.GetPosition(span.Start).Line}: {message}");

        /// <summary>A statement's words (<c>key a, b</c>), or null after an error when it has another shape.</summary>
        public IReadOnlyList<FletManifestValue>? Statement(FletManifestEntrySyntax entry, bool allowEmpty)
        {
            if (entry.Shape != FletManifestEntryShape.Statement)
            {
                Error(entry.Key.Span, $"{entry.Key.Text} is written as a statement: {entry.Key.Text} a, b.");
                return null;
            }

            if (!allowEmpty && entry.Arguments.Count == 0)
            {
                Error(entry.Key.Span, $"{entry.Key.Text} needs at least one word.");
                return null;
            }

            return entry.Arguments;
        }

        /// <summary>A property's non-empty string (<c>key = "text"</c>), or null after an error.</summary>
        public string? Text(FletManifestEntrySyntax entry)
        {
            if (entry.Shape != FletManifestEntryShape.Property || entry.Value is not { Kind: FletManifestValueKind.String } value)
            {
                Error(entry.Key.Span, $"{entry.Key.Text} = \"text\".");
                return null;
            }

            if (string.IsNullOrWhiteSpace(value.Text))
            {
                Error(value.Span, $"{entry.Key.Text} is not empty.");
                return null;
            }

            return value.Text;
        }

        /// <summary>
        /// The words of a statement (<c>key a, b</c>) or of a list property (<c>key = ["a", "b"]</c>), each checked,
        /// none twice.
        /// </summary>
        public List<string> Names(FletManifestEntrySyntax entry, Func<string, bool> valid, string rule)
        {
            IReadOnlyList<FletManifestValue>? values = entry.Shape switch
            {
                FletManifestEntryShape.Statement => Statement(entry, allowEmpty: false),
                FletManifestEntryShape.Property when entry.Value is { Kind: FletManifestValueKind.List } list => list.Items,
                _ => null,
            };
            if (values is null)
            {
                if (entry.Shape != FletManifestEntryShape.Statement)
                    Error(entry.Key.Span, $"{entry.Key.Text} a, b (or {entry.Key.Text} = [\"a\", \"b\"]).");
                return [];
            }

            List<string> names = [];
            foreach (FletManifestValue value in values)
            {
                if (value.Kind is not (FletManifestValueKind.Name or FletManifestValueKind.String) || !valid(value.Text))
                    Error(value.Span, $"'{value.Text}': {rule}.");
                else if (names.Contains(value.Text, StringComparer.Ordinal))
                    Error(value.Span, $"'{value.Text}' is listed twice.");
                else
                    names.Add(value.Text);
            }

            return names;
        }
    }
}
