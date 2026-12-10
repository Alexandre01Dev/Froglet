namespace Froglet.Hosting;

[Flags]
public enum FletFeaturePermission
{
    None = 0,
    Declarative = 1 << 0,
    Runtime = 1 << 1,
    Compiler = 1 << 2,
    Native = 1 << 3,
    /// <summary>
    /// The feature's package may run Froglet code of its own while the compiler lowers its syntax (a <c>froglet</c>
    /// lowering), in a virtual machine without any capability. Only a project's explicit grant
    /// (<c>features { lily.app = [lowering-code] }</c>) gives it, never a host that authorizes registered features.
    /// </summary>
    LoweringCode = 1 << 4
}

/// <summary>Describes one installed, independently activatable Froglet feature bundle.</summary>
public sealed class FletFeatureManifest
{
    public FletFeatureManifest(
        string name,
        Version version,
        FletApiVersion apiVersion,
        FletFeaturePermission permissions = FletFeaturePermission.Declarative,
        IReadOnlyList<string>? requiredModules = null,
        IReadOnlyList<string>? incompatibleFeatures = null,
        string? documentation = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(version);
        if (!Enum.IsDefined(apiVersion))
            throw new ArgumentOutOfRangeException(nameof(apiVersion));
        if (!FletFeaturePermissionFacts.IsValid(permissions) || permissions == FletFeaturePermission.None)
            throw new ArgumentOutOfRangeException(nameof(permissions));
        if (!FletFeatureNameFacts.IsQualifiedName(name))
            throw new ArgumentException($"Invalid Froglet feature name '{name}'.", nameof(name));

        Name = name;
        Version = version;
        ApiVersion = apiVersion;
        Permissions = permissions;
        RequiredModules = NormalizeNames(requiredModules, nameof(requiredModules));
        IncompatibleFeatures = NormalizeNames(incompatibleFeatures, nameof(incompatibleFeatures));
        if (IncompatibleFeatures.Contains(name, StringComparer.Ordinal))
            throw new ArgumentException("A feature cannot be incompatible with itself.", nameof(incompatibleFeatures));
        Documentation = documentation;
    }

    public string Name { get; }

    public Version Version { get; }

    public FletApiVersion ApiVersion { get; }

    public FletFeaturePermission Permissions { get; }

    public IReadOnlyList<string> RequiredModules { get; }

    public IReadOnlyList<string> IncompatibleFeatures { get; }

    public string? Documentation { get; }

    private static string[] NormalizeNames(IReadOnlyList<string>? names, string parameterName)
    {
        if (names is null || names.Count == 0)
            return Array.Empty<string>();

        HashSet<string> uniqueNames = new(StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (!FletFeatureNameFacts.IsQualifiedName(name))
                throw new ArgumentException($"Invalid qualified name '{name}'.", parameterName);
            if (!uniqueNames.Add(name))
                throw new ArgumentException($"Qualified name '{name}' is declared more than once.", parameterName);
        }
        return uniqueNames.OrderBy(name => name, StringComparer.Ordinal).ToArray();
    }
}

internal static class FletFeaturePermissionFacts
{
    private const FletFeaturePermission All = FletFeaturePermission.Declarative |
        FletFeaturePermission.Runtime |
        FletFeaturePermission.Compiler |
        FletFeaturePermission.Native |
        FletFeaturePermission.LoweringCode;

    public static bool IsValid(FletFeaturePermission permissions) => (permissions & ~All) == 0;

    public static bool TryParse(string value, out FletFeaturePermission permission)
    {
        permission = value switch
        {
            "declarative" => FletFeaturePermission.Declarative,
            "runtime" => FletFeaturePermission.Runtime,
            "compiler" => FletFeaturePermission.Compiler,
            "native" => FletFeaturePermission.Native,
            "lowering-code" => FletFeaturePermission.LoweringCode,
            _ => FletFeaturePermission.None
        };
        return permission != FletFeaturePermission.None;
    }

    public static string Format(FletFeaturePermission permissions)
    {
        FletFeaturePermission[] knownPermissions =
        [
            FletFeaturePermission.Declarative,
            FletFeaturePermission.Runtime,
            FletFeaturePermission.Compiler,
            FletFeaturePermission.Native,
            FletFeaturePermission.LoweringCode
        ];
        return string.Join(
            ", ",
            knownPermissions
                .Where(permission => permissions.HasFlag(permission))
                .Select(permission => permission == FletFeaturePermission.LoweringCode
                    ? "lowering-code"
                    : permission.ToString().ToLowerInvariant()));
    }
}

internal static class FletFeatureNameFacts
{
    public static bool IsQualifiedName(string value)
    {
        string[] segments = value.Split('.');
        return segments.Length > 0 && segments.All(IsIdentifier);
    }

    private static bool IsIdentifier(string value)
    {
        if (value.Length == 0 || !(char.IsLetter(value[0]) || value[0] == '_'))
            return false;

        return value.Skip(1).All(character => char.IsLetterOrDigit(character) || character == '_');
    }
}
