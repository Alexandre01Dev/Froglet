using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Froglet.Hosting;

namespace Froglet.Extensions;

/// <summary>One problem found in a package document, with the diagnostic code it is reported under.</summary>
public sealed record FletPackageReadIssue(string Code, string Message);

/// <summary>The result of reading one package JSON document.</summary>
public sealed record FletPackageReadResult(FletPackage? Package, IReadOnlyList<string> Errors)
{
    public bool IsSuccess => Package is not null && Errors.Count == 0;

    /// <summary>
    /// The same problems as <see cref="Errors"/>, each with its code: FLET1701 for a schema violation, FLET1740–FLET1744
    /// for the hard limits and the strict rules of <see cref="FletPackageLimits"/>.
    /// </summary>
    public IReadOnlyList<FletPackageReadIssue> Issues { get; init; } =
        Errors.Select(error => new FletPackageReadIssue("FLET1701", error)).ToArray();

    internal static FletPackageReadResult Failure(string code, string message) =>
        new(null, [message]) { Issues = [new FletPackageReadIssue(code, message)] };
}

/// <summary>
/// Reads and validates `froglet-package.json` documents into the immutable package model.
/// Parsing is manual over <see cref="JsonDocument"/>: it is deterministic, reflection-free, and
/// every schema violation produces a precise error path instead of a serializer exception.
/// The reader never executes anything from the document. Every list, string and nesting level is
/// bounded (<see cref="FletPackageLimits"/>), ids and identifiers use strict ASCII alphabets
/// (<see cref="FletPackageNames"/>), and a package may not redefine a core keyword
/// (<see cref="FletCoreKeywords"/>): reading a hostile document costs time proportional to its size.
/// </summary>
public static class FletPackageJsonReader
{
    public const int SupportedSchemaVersion = 1;

    private const string Schema = "FLET1701";

    public static FletPackageReadResult Read(string json, string sourcePath)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        // Measured before anything else looks at the text: a document over the limit is never parsed.
        if (json.Length > FletPackageLimits.MaxFileBytes || Encoding.UTF8.GetByteCount(json) > FletPackageLimits.MaxFileBytes)
        {
            return FletPackageReadResult.Failure(FletPackageCodes.FileTooLarge,
                $"the package document is larger than {FletPackageLimits.MaxFileBytes / 1024} KB");
        }
        if (JsonNestingDepth(json) > FletPackageLimits.MaxJsonDepth)
        {
            return FletPackageReadResult.Failure(FletPackageCodes.TooDeep,
                $"the package document nests objects and arrays deeper than {FletPackageLimits.MaxJsonDepth} levels");
        }

        Issues errors = new();
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                MaxDepth = FletPackageLimits.MaxJsonDepth + 1
            });
        }
        catch (JsonException exception)
        {
            return FletPackageReadResult.Failure(Schema, $"invalid JSON: {exception.Message}");
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return FletPackageReadResult.Failure(Schema, "the package document must be a JSON object");

            int schemaVersion = ReadInt(root, "schemaVersion", errors, required: true);
            if (errors.Count == 0 && schemaVersion != SupportedSchemaVersion)
                errors.Add($"schemaVersion {schemaVersion} is not supported; expected {SupportedSchemaVersion}");

            string? id = ReadString(root, "id", errors, required: true, maxLength: FletPackageLimits.MaxNameLength);
            if (id is not null && !FletPackageNames.IsStrictName(id))
                errors.Add(FletPackageCodes.InvalidIdentifier, $"id '{id}' is not a valid package id; ids use [a-z0-9._-]");

            string? versionText = ReadString(root, "version", errors, required: true, maxLength: FletPackageLimits.MaxNameLength);
            FletSemanticVersion? semanticVersion = null;
            Version? version = null;
            if (versionText is not null)
            {
                if (FletSemanticVersion.TryParse(versionText, out semanticVersion))
                    version = Version.TryParse(versionText.Contains('.') ? versionText : versionText + ".0", out Version? legacy)
                        ? legacy : semanticVersion.SystemVersion;
                else if (Version.TryParse(versionText, out Version? legacyVersion))
                    version = legacyVersion; // Preserve pre-A20 System.Version packages in the explicit installation API.
                else
                    errors.Add($"'version' has invalid SemVer version '{versionText}'");
            }
            Version minimumFroglet = ReadFrogletCompatibility(root, errors);
            string? documentation = ReadString(root, "documentation", errors, required: false);
            FletSyntaxLevel syntaxLevel = ReadSyntaxLevel(root, errors);
            List<FletPackageDependency> dependencies = ReadDependencies(root, errors);
            List<FletPackageFeature> features = ReadFeatures(root, errors);
            if (features.Count == 0 && !errors.HasLimitIssue)
                errors.Add("a package must declare at least one feature");
            int syntaxCount = features.Sum(feature => feature.Syntaxes.Count);
            if (syntaxCount > FletPackageLimits.MaxSyntaxes)
            {
                errors.Add(FletPackageCodes.TooMany,
                    $"the package declares {syntaxCount} syntaxes; at most {FletPackageLimits.MaxSyntaxes} are allowed");
            }
            int annotationCount = features.Sum(feature => feature.Annotations.Count);
            if (annotationCount > FletPackageLimits.MaxAnnotations)
            {
                errors.Add(FletPackageCodes.TooMany,
                    $"the package declares {annotationCount} annotations; at most {FletPackageLimits.MaxAnnotations} are allowed");
            }

            if (errors.Count > 0 || id is null || version is null)
                return errors.ToResult();

            string contentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
            return new FletPackageReadResult(
                new FletPackage(
                    id,
                    version,
                    minimumFroglet,
                    dependencies,
                    features,
                    sourcePath,
                    contentHash,
                    documentation)
                {
                    SemanticVersion = semanticVersion?.ToString() ?? versionText!,
                    SyntaxLevel = syntaxLevel
                },
                []) { Issues = [] };
        }
    }

    /// <summary>The words of <c>"syntaxLevel"</c>, as <see cref="FletSyntaxLevel"/> spells them in lower case.</summary>
    public static string SyntaxLevelName(FletSyntaxLevel level) => level switch
    {
        FletSyntaxLevel.Recommended => "recommended",
        FletSyntaxLevel.Required => "required",
        _ => "optional"
    };

    private static FletSyntaxLevel ReadSyntaxLevel(JsonElement root, Issues errors)
    {
        string? text = ReadString(root, "syntaxLevel", errors, required: false, maxLength: FletPackageLimits.MaxIdentifierLength);
        switch (text)
        {
            case null or "optional":
                return FletSyntaxLevel.Optional;
            case "recommended":
                return FletSyntaxLevel.Recommended;
            case "required":
                return FletSyntaxLevel.Required;
            default:
                errors.Add($"'syntaxLevel' is '{text}'; expected 'optional', 'recommended' or 'required'");
                return FletSyntaxLevel.Optional;
        }
    }

    /// <summary>
    /// The deepest nesting of objects and arrays in <paramref name="json"/>, found without parsing: strings and comments
    /// are skipped, so brackets inside them do not count. Linear in the text, no allocation.
    /// </summary>
    internal static int JsonNestingDepth(string json)
    {
        int depth = 0;
        int deepest = 0;
        for (int index = 0; index < json.Length; index++)
        {
            char character = json[index];
            switch (character)
            {
                case '"':
                    for (index++; index < json.Length && json[index] != '"'; index++)
                    {
                        if (json[index] == '\\')
                            index++;
                    }
                    break;
                case '/' when index + 1 < json.Length && json[index + 1] == '/':
                    while (index < json.Length && json[index] != '\n')
                        index++;
                    break;
                case '/' when index + 1 < json.Length && json[index + 1] == '*':
                    int end = json.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    index = end < 0 ? json.Length : end + 1;
                    break;
                case '{' or '[':
                    depth++;
                    deepest = Math.Max(deepest, depth);
                    break;
                case '}' or ']':
                    depth = Math.Max(0, depth - 1);
                    break;
            }
        }
        return deepest;
    }

    private static Version ReadFrogletCompatibility(JsonElement root, Issues errors)
    {
        if (!root.TryGetProperty("froglet", out JsonElement froglet))
            return FletLanguageVersion.Current;
        if (froglet.ValueKind != JsonValueKind.Object)
        {
            errors.Add("'froglet' must be an object");
            return FletLanguageVersion.Current;
        }
        return ReadVersion(froglet, "minimumVersion", errors, required: false) ?? FletLanguageVersion.Current;
    }

    private static List<FletPackageDependency> ReadDependencies(JsonElement root, Issues errors)
    {
        List<FletPackageDependency> dependencies = [];
        if (!root.TryGetProperty("dependencies", out JsonElement element))
            return dependencies;
        if (element.ValueKind != JsonValueKind.Array)
        {
            errors.Add("'dependencies' must be an array");
            return dependencies;
        }
        if (!WithinCount(element, FletPackageLimits.MaxDependencies, "dependencies", errors))
            return dependencies;

        foreach (JsonElement entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                errors.Add("every dependency must be an object with 'id' and 'minimumVersion'");
                continue;
            }
            string? id = ReadString(entry, "id", errors, required: true, path: "dependencies", maxLength: FletPackageLimits.MaxNameLength);
            bool hasConstraint = entry.TryGetProperty("version", out _);
            bool hasMinimum = entry.TryGetProperty("minimumVersion", out _);
            if (hasConstraint && hasMinimum)
                errors.Add("dependencies must specify either 'version' or 'minimumVersion', not both");
            string? constraint = hasConstraint
                ? ReadString(entry, "version", errors, required: true, path: "dependencies", maxLength: FletPackageLimits.MaxNameLength)
                : null;
            if (constraint is not null && !FletVersionConstraint.TryParse(constraint, out _))
                errors.Add($"dependencies.version has invalid constraint '{constraint}'");
            Version? minimum = hasConstraint ? new Version(0, 0) :
                ReadVersion(entry, "minimumVersion", errors, required: true, path: "dependencies");
            if (id is null || minimum is null)
                continue;
            if (!FletPackageNames.IsStrictName(id))
            {
                errors.Add(FletPackageCodes.InvalidIdentifier,
                    $"dependency id '{id}' is not a valid package id; ids use [a-z0-9._-]");
                continue;
            }
            if (dependencies.Any(existing => string.Equals(existing.Id, id, StringComparison.Ordinal)))
            {
                errors.Add($"dependency '{id}' is declared more than once");
                continue;
            }
            dependencies.Add(new FletPackageDependency(id, minimum) { Constraint = constraint });
        }
        return dependencies;
    }

    private static List<FletPackageFeature> ReadFeatures(JsonElement root, Issues errors)
    {
        List<FletPackageFeature> features = [];
        if (!root.TryGetProperty("features", out JsonElement element) ||
            element.ValueKind != JsonValueKind.Array)
        {
            if (element.ValueKind is not JsonValueKind.Undefined and not JsonValueKind.Array)
                errors.Add("'features' must be an array");
            return features;
        }
        if (!WithinCount(element, FletPackageLimits.MaxFeatures, "features", errors))
            return features;

        foreach (JsonElement entry in element.EnumerateArray())
        {
            FletPackageFeature? feature = ReadFeature(entry, errors);
            if (feature is null)
                continue;
            if (features.Any(existing => string.Equals(existing.Name, feature.Name, StringComparison.Ordinal)))
            {
                errors.Add($"feature '{feature.Name}' is declared more than once");
                continue;
            }
            features.Add(feature);
        }
        return features;
    }

    private static FletPackageFeature? ReadFeature(JsonElement element, Issues errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add("every feature must be a JSON object");
            return null;
        }
        string? name = ReadString(element, "name", errors, required: true, path: "features", maxLength: FletPackageLimits.MaxNameLength);
        if (name is null)
            return null;
        if (!FletPackageNames.IsFeatureName(name))
        {
            errors.Add(FletPackageCodes.InvalidIdentifier,
                $"feature name '{name}' must be a dotted lower-case name such as 'vendor.feature' ([a-z0-9_] segments)");
            return null;
        }

        string path = $"features['{name}']";
        FletFeaturePermission permissions = ReadPermissions(element, errors, path);
        List<string> requiredModules = ReadNameArray(element, "requiredModules", errors, path, FletPackageNames.IsModuleName,
            "a module name (dotted lower-case identifiers)");
        List<string> incompatible = ReadNameArray(element, "incompatibleFeatures", errors, path, FletPackageNames.IsFeatureName,
            "a feature name such as 'vendor.feature'");
        string? documentation = ReadString(element, "documentation", errors, required: false, path: path);
        List<FletSyntaxExtension> syntaxes = ReadSyntaxes(element, errors, path);
        List<FletAnnotationExtension> annotations = ReadAnnotations(element, errors, path);
        // A feature that runs its own Froglet while lowering says so: the project's grant then names what it allows.
        if ((permissions & FletFeaturePermission.LoweringCode) == 0 &&
            syntaxes.Any(syntax => syntax.Lowering.Declarations.Any(template => template.Kind == "froglet")))
        {
            errors.Add($"{path} lowers a syntax with 'froglet' declarations: list \"lowering-code\" in its 'permissions'");
        }
        List<string> validationRules = ReadNameArray(element, "validationRules", errors, path,
            FletValidationPolicy.IsRule, "a supported validation rule");
        List<string> forbiddenSyntax = ReadNameArray(element, "forbiddenSyntax", errors, path,
            FletValidationPolicy.IsSyntax, "a supported syntax restriction");
        if (validationRules.Count != validationRules.Distinct(StringComparer.Ordinal).Count() ||
            forbiddenSyntax.Count != forbiddenSyntax.Distinct(StringComparer.Ordinal).Count())
            errors.Add($"{path}: validation rules and syntax restrictions must not contain duplicates");
        if ((validationRules.Count > 0 || forbiddenSyntax.Count > 0) &&
            (syntaxes.Count > 0 || annotations.Count > 0))
            errors.Add($"{path}: validation features must be separate from syntax and annotation features");

        return new FletPackageFeature(
            name,
            permissions,
            requiredModules,
            incompatible,
            syntaxes,
            annotations,
            documentation)
        {
            ValidationRules = validationRules,
            ForbiddenSyntax = forbiddenSyntax,
        };
    }

    private static FletFeaturePermission ReadPermissions(JsonElement element, Issues errors, string path)
    {
        FletFeaturePermission permissions = FletFeaturePermission.Declarative;
        if (!element.TryGetProperty("permissions", out JsonElement permissionsElement))
            return permissions;
        if (permissionsElement.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.permissions must be an array of permission names");
            return permissions;
        }
        if (!WithinCount(permissionsElement, FletPackageLimits.MaxNameListEntries, $"{path}.permissions", errors))
            return permissions;
        foreach (JsonElement entry in permissionsElement.EnumerateArray())
        {
            string? value = entry.ValueKind == JsonValueKind.String ? entry.GetString() : null;
            if (value is null || !FletFeaturePermissionFacts.TryParse(value, out FletFeaturePermission parsed))
            {
                errors.Add($"{path}.permissions contains an unknown permission '{Shorten(entry.ToString())}'");
                continue;
            }
            permissions |= parsed;
        }
        return permissions;
    }

    private static List<FletSyntaxExtension> ReadSyntaxes(JsonElement element, Issues errors, string path)
    {
        List<FletSyntaxExtension> syntaxes = [];
        if (!element.TryGetProperty("syntaxes", out JsonElement syntaxesElement))
            return syntaxes;
        if (syntaxesElement.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.syntaxes must be an array");
            return syntaxes;
        }
        if (!WithinCount(syntaxesElement, FletPackageLimits.MaxSyntaxes, $"{path}.syntaxes", errors))
            return syntaxes;
        foreach (JsonElement entry in syntaxesElement.EnumerateArray())
        {
            FletSyntaxExtension? syntax = ReadSyntax(entry, errors, path);
            if (syntax is null)
                continue;
            if (syntaxes.Any(existing => string.Equals(existing.Id, syntax.Id, StringComparison.Ordinal)))
            {
                errors.Add($"{path} declares syntax id '{syntax.Id}' more than once");
                continue;
            }
            syntaxes.Add(syntax);
        }
        return syntaxes;
    }

    private static FletSyntaxExtension? ReadSyntax(JsonElement element, Issues errors, string featurePath)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{featurePath}.syntaxes entries must be objects");
            return null;
        }
        string? id = ReadString(element, "id", errors, required: true, path: featurePath, maxLength: FletPackageLimits.MaxNameLength);
        string? categoryText = ReadString(element, "category", errors, required: true, path: featurePath,
            maxLength: FletPackageLimits.MaxIdentifierLength);
        if (id is null || categoryText is null)
            return null;
        if (!FletPackageNames.IsStrictName(id))
        {
            errors.Add(FletPackageCodes.InvalidIdentifier,
                $"{featurePath} syntax id '{id}' is not valid; syntax ids use [a-z0-9._-]");
            return null;
        }
        string path = $"{featurePath}.syntaxes['{id}']";
        if (!TryParseCategory(categoryText, out FletSyntaxCategory category))
        {
            errors.Add($"{path} has unknown category '{categoryText}'");
            return null;
        }

        FletSyntaxContexts contexts = ReadContexts(element, "contexts", errors, path);
        if (contexts == FletSyntaxContexts.None)
            contexts = DefaultContexts(category);

        int issuesBefore = errors.Count;
        List<FletPatternElement> pattern = ReadPatternElements(element, "pattern", errors, path, nesting: 0);
        if (errors.Count > issuesBefore)
            return null;
        if (pattern.Count == 0)
        {
            errors.Add($"{path} must declare a non-empty pattern");
            return null;
        }
        int elementCount = CountPatternElements(pattern);
        if (elementCount > FletPackageLimits.MaxPatternElements)
        {
            errors.Add(FletPackageCodes.TooMany,
                $"{path} has {elementCount} pattern elements; at most {FletPackageLimits.MaxPatternElements} are allowed");
            return null;
        }
        if (pattern[0].Kind != FletPatternElementKind.Keyword || string.IsNullOrWhiteSpace(pattern[0].Text))
        {
            errors.Add($"{path} must start with a literal keyword element");
            return null;
        }
        if (FletCoreKeywords.IsKeyword(pattern[0].Text!))
        {
            errors.Add(FletPackageCodes.CoreKeyword,
                $"{path} starts with '{pattern[0].Text}', a core Froglet keyword; a package may not redefine or shadow it");
            return null;
        }

        FletLoweringTemplate? lowering = ReadLowering(element, errors, path);
        if (lowering is null)
            return null;

        return new FletSyntaxExtension(
            id,
            category,
            contexts,
            pattern,
            lowering,
            ReadString(element, "documentation", errors, required: false, path: path),
            ReadString(element, "snippet", errors, required: false, path: path));
    }

    private static int CountPatternElements(IReadOnlyList<FletPatternElement> elements) =>
        elements.Sum(element => 1 + (element.Elements is null ? 0 : CountPatternElements(element.Elements)));

    private static List<FletPatternElement> ReadPatternElements(
        JsonElement parent,
        string propertyName,
        Issues errors,
        string path,
        int nesting)
    {
        List<FletPatternElement> elements = [];
        if (!parent.TryGetProperty(propertyName, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
        {
            if (array.ValueKind is not JsonValueKind.Undefined)
                errors.Add($"{path}.{propertyName} must be an array");
            return elements;
        }
        if (!WithinCount(array, FletPackageLimits.MaxPatternElements, $"{path}.{propertyName}", errors))
            return elements;

        foreach (JsonElement entry in array.EnumerateArray())
        {
            FletPatternElement? element = ReadPatternElement(entry, errors, path, nesting);
            if (element is not null)
                elements.Add(element);
        }
        return elements;
    }

    private static FletPatternElement? ReadPatternElement(JsonElement element, Issues errors, string path, int nesting)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path} pattern elements must be objects");
            return null;
        }
        string? kindText = ReadString(element, "kind", errors, required: true, path: path, maxLength: FletPackageLimits.MaxIdentifierLength);
        if (kindText is null)
            return null;
        if (!TryParsePatternKind(kindText, out FletPatternElementKind kind))
        {
            errors.Add($"{path} has unknown pattern element kind '{kindText}'");
            return null;
        }

        string? text = ReadString(element, "text", errors, required: false, path: path, maxLength: FletPackageLimits.MaxIdentifierLength);
        string? capture = ReadString(element, "capture", errors, required: false, path: path, maxLength: FletPackageLimits.MaxIdentifierLength);
        string? separator = ReadString(element, "separator", errors, required: false, path: path, maxLength: FletPackageLimits.MaxIdentifierLength);
        int maxCount = ReadInt(element, "maxCount", errors, required: false);
        if (kind == FletPatternElementKind.Parentheses)
        {
            // The words that must follow ')', kept in Text: "for together".
            List<string> followedBy = ReadNameArray(element, "followedBy", errors, path, FletPackageNames.IsIdentifier,
                "ASCII identifiers");
            text = followedBy.Count > 0 ? string.Join(' ', followedBy) : null;
        }
        bool composite = kind is FletPatternElementKind.Optional or FletPatternElementKind.Repeat or FletPatternElementKind.Choice;
        if (composite && nesting + 1 > FletPackageLimits.MaxPatternNesting)
        {
            errors.Add(FletPackageCodes.TooDeep,
                $"{path} nests optional, repeat and choice elements deeper than {FletPackageLimits.MaxPatternNesting} levels");
            return null;
        }
        List<FletPatternElement> children = ReadPatternElements(element, "elements", errors, path, nesting + 1);

        if (capture is not null && !FletPackageNames.IsIdentifier(capture))
        {
            errors.Add(FletPackageCodes.InvalidIdentifier, $"{path} capture '{capture}' must be an ASCII identifier");
            return null;
        }
        if (separator is not null && !FletPackageNames.IsPunctuation(separator))
        {
            errors.Add(FletPackageCodes.InvalidIdentifier,
                $"{path} separator '{separator}' must be one to three ASCII punctuation characters");
            return null;
        }

        switch (kind)
        {
            case FletPatternElementKind.Keyword or FletPatternElementKind.Punctuation
                when string.IsNullOrWhiteSpace(text):
                errors.Add($"{path} '{kindText}' elements require a literal 'text'");
                return null;
            case FletPatternElementKind.Keyword when !FletPackageNames.IsIdentifier(text!):
                errors.Add(FletPackageCodes.InvalidIdentifier, $"{path} keyword '{text}' must be an ASCII identifier");
                return null;
            case FletPatternElementKind.Punctuation when !FletPackageNames.IsPunctuation(text!):
                errors.Add(FletPackageCodes.InvalidIdentifier,
                    $"{path} punctuation '{text}' must be one to three ASCII punctuation characters");
                return null;
            case FletPatternElementKind.Identifier or FletPatternElementKind.QualifiedName or
                FletPatternElementKind.TypeReference or FletPatternElementKind.ParameterList or
                FletPatternElementKind.Expression or FletPatternElementKind.Statement or
                FletPatternElementKind.Block or FletPatternElementKind.ClassBody or
                FletPatternElementKind.MemberDeclaration or FletPatternElementKind.Tokens or
                FletPatternElementKind.Parentheses
                when string.IsNullOrWhiteSpace(capture):
                errors.Add($"{path} '{kindText}' elements require a 'capture' name");
                return null;
            case FletPatternElementKind.Optional or FletPatternElementKind.Choice
                when children.Count == 0:
                errors.Add($"{path} '{kindText}' elements require child 'elements'");
                return null;
            case FletPatternElementKind.Repeat when children.Count == 0:
                errors.Add($"{path} 'repeat' elements require child 'elements'");
                return null;
            case FletPatternElementKind.Repeat when maxCount <= 0:
                errors.Add($"{path} 'repeat' elements require a bounded 'maxCount' between 1 and {FletPackageLimits.MaxRepeatCount}");
                return null;
            case FletPatternElementKind.Repeat when maxCount > FletPackageLimits.MaxRepeatCount:
                errors.Add(FletPackageCodes.TooMany,
                    $"{path} 'repeat' maxCount {maxCount} is over the limit of {FletPackageLimits.MaxRepeatCount}");
                return null;
        }

        return new FletPatternElement(kind, text, capture, children.Count > 0 ? children : null, separator, maxCount);
    }

    private static FletLoweringTemplate? ReadLowering(JsonElement element, Issues errors, string path)
    {
        if (!element.TryGetProperty("lowering", out JsonElement lowering) ||
            lowering.ValueKind != JsonValueKind.Object ||
            !lowering.TryGetProperty("declarations", out JsonElement declarations) ||
            declarations.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path} must declare 'lowering.declarations'");
            return null;
        }
        if (!WithinCount(declarations, FletPackageLimits.MaxLoweringDeclarations, $"{path}.lowering.declarations", errors))
            return null;

        List<FletDeclarationTemplate> templates = [];
        foreach (JsonElement entry in declarations.EnumerateArray())
        {
            FletDeclarationTemplate? template = ReadDeclarationTemplate(entry, errors, path);
            if (template is not null)
                templates.Add(template);
        }
        if (templates.Count == 0)
        {
            errors.Add($"{path} lowering must produce at least one declaration");
            return null;
        }
        return new FletLoweringTemplate(templates);
    }

    private static FletDeclarationTemplate? ReadDeclarationTemplate(
        JsonElement element,
        Issues errors,
        string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path} lowering declarations must be objects");
            return null;
        }
        string? kind = ReadString(element, "kind", errors, required: true, path: path, maxLength: FletPackageLimits.MaxIdentifierLength);
        if (kind is null)
            return null;
        if (kind is not ("class" or "struct" or "enum" or "global" or "function" or "expressionStatement" or "passthrough" or "froglet" or "grammar"))
        {
            errors.Add($"{path} has unknown lowering declaration kind '{kind}'");
            return null;
        }
        // A froglet lowering: a .flet file of the package (a relative path without '.' or '..') and an exported function.
        string? module = ReadString(element, "module", errors, required: kind is "froglet" or "grammar", path: path,
            maxLength: FletPackageLimits.MaxIdentifierLength * 4);
        string? function = ReadString(element, "function", errors, required: kind == "froglet", path: path,
            maxLength: FletPackageLimits.MaxIdentifierLength);
        string suffix = kind == "grammar" ? ".fgram" : ".flet";
        if (module is not null && (Path.IsPathRooted(module) || module.Contains(':') || !module.EndsWith(suffix, StringComparison.Ordinal) ||
            module.Split('/', '\\').Any(segment => segment is "" or "." or "..")))
        {
            errors.Add($"{path} module '{module}' must be a {suffix} file of the package: a relative path without '.' or '..'");
            module = null;
        }
        if (function is not null && !FletPackageNames.IsIdentifier(function))
        {
            errors.Add(FletPackageCodes.InvalidIdentifier, $"{path} function '{function}' must be an ASCII identifier");
            function = null;
        }
        if (kind == "froglet" && (module is null || function is null) || kind == "grammar" && module is null)
            return null;

        List<FletHandlerReference>? handlers = ReadHandlerReferences(element, errors, path);
        string? passthrough = ReadString(element, "passthroughCapture", errors, required: false, path: path,
            maxLength: FletPackageLimits.MaxIdentifierLength);
        if (passthrough is not null && !FletPackageNames.IsIdentifier(passthrough))
        {
            errors.Add(FletPackageCodes.InvalidIdentifier, $"{path} passthroughCapture '{passthrough}' must be an ASCII identifier");
            passthrough = null;
        }
        return new FletDeclarationTemplate(
            kind,
            ReadTemplateValue(element, "name", errors, path),
            ReadTemplateValue(element, "type", errors, path),
            ReadTemplateValue(element, "body", errors, path),
            ReadTemplateValue(element, "initializer", errors, path),
            ReadTemplateValue(element, "parameters", errors, path),
            ReadNameArray(element, "interfaces", errors, path, FletPackageNames.IsIdentifier, "an ASCII type name"),
            ReadFieldTemplates(element, errors, path),
            handlers,
            ReadExpressionTemplate(element, "expression", errors, path, nesting: 0),
            passthrough,
            ReadMetadata(element, errors, path),
            ReadCaptureName(element, "forEach", errors, path),
            ReadTemplateValue(element, "cases", errors, path),
            ReadExpressionTemplate(element, "value", errors, path, nesting: 0),
            module,
            function);
    }

    /// <summary>A property naming a capture (<c>"forEach": "member"</c>), or null when absent or invalid.</summary>
    private static string? ReadCaptureName(JsonElement element, string propertyName, Issues errors, string path)
    {
        string? name = ReadString(element, propertyName, errors, required: false, path: path,
            maxLength: FletPackageLimits.MaxIdentifierLength);
        if (name is not null && !FletPackageNames.IsIdentifier(name))
        {
            errors.Add(FletPackageCodes.InvalidIdentifier, $"{path} {propertyName} '{name}' must be an ASCII identifier");
            return null;
        }
        return name;
    }

    private static List<FletHandlerReference>? ReadHandlerReferences(
        JsonElement element,
        Issues errors,
        string path)
    {
        if (!element.TryGetProperty("handlers", out JsonElement handlers))
            return null;
        if (handlers.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.handlers must be an array");
            return null;
        }
        if (!WithinCount(handlers, FletPackageLimits.MaxHandlers, $"{path}.handlers", errors))
            return null;
        List<FletHandlerReference> references = [];
        foreach (JsonElement entry in handlers.EnumerateArray())
        {
            FletHandlerReference? reference = ReadHandlerReference(entry, errors, path);
            if (reference is not null)
                references.Add(reference);
        }
        return references;
    }

    private static FletHandlerReference? ReadHandlerReference(JsonElement element, Issues errors, string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path} handler references must be objects with 'id' and 'version'");
            return null;
        }
        string? id = ReadString(element, "id", errors, required: true, path: path, maxLength: FletPackageLimits.MaxNameLength);
        Version? version = ReadVersion(element, "version", errors, required: true, path: path);
        if (id is null || version is null)
            return null;
        if (!FletPackageNames.IsHandlerId(id))
        {
            errors.Add(FletPackageCodes.InvalidIdentifier,
                $"{path} handler id '{id}' is not valid; handler ids use ASCII letters, digits, '.', '_' and '-'");
            return null;
        }
        return new FletHandlerReference(id, version);
    }

    private static List<FletFieldTemplate>? ReadFieldTemplates(JsonElement element, Issues errors, string path)
    {
        if (!element.TryGetProperty("fields", out JsonElement fields))
            return null;
        if (fields.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.fields must be an array");
            return null;
        }
        if (!WithinCount(fields, FletPackageLimits.MaxFields, $"{path}.fields", errors))
            return null;
        List<FletFieldTemplate> templates = [];
        foreach (JsonElement entry in fields.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"{path}.fields entries must be objects");
                continue;
            }
            FletTemplateValue? type = ReadTemplateValue(entry, "type", errors, path);
            FletTemplateValue? name = ReadTemplateValue(entry, "name", errors, path);
            if (type is null || name is null)
            {
                errors.Add($"{path}.fields entries require 'type' and 'name'");
                continue;
            }
            templates.Add(new FletFieldTemplate(
                type,
                name,
                ReadBool(entry, "static"),
                ReadBool(entry, "private"),
                ReadExpressionTemplate(entry, "default", errors, path, nesting: 0),
                ReadCaptureName(entry, "forEach", errors, path)));
        }
        return templates;
    }

    private static FletTemplateValue? ReadTemplateValue(
        JsonElement parent,
        string propertyName,
        Issues errors,
        string path)
    {
        if (!parent.TryGetProperty(propertyName, out JsonElement element))
            return null;
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path}.{propertyName} must be an object with 'capture' or 'template'");
            return null;
        }
        string? capture = ReadString(element, "capture", errors, required: false, path: path,
            maxLength: FletPackageLimits.MaxIdentifierLength);
        string? template = ReadString(element, "template", errors, required: false, path: path,
            maxLength: FletPackageLimits.MaxTemplateLength);
        if (capture is null && template is null)
        {
            errors.Add($"{path}.{propertyName} requires either 'capture' or 'template'");
            return null;
        }
        if (capture is not null && !FletPackageNames.IsIdentifier(capture))
        {
            errors.Add(FletPackageCodes.InvalidIdentifier, $"{path}.{propertyName} capture '{capture}' must be an ASCII identifier");
            return null;
        }
        if (template is not null && !FletPackageNames.IsNameTemplate(template))
        {
            errors.Add(FletPackageCodes.InvalidIdentifier,
                $"{path}.{propertyName} template '{template}' may only contain identifier characters, '?', '.', '<', '>', ',' and {{capture}} placeholders");
            return null;
        }
        return new FletTemplateValue(capture, template, ReadBool(element, "optional"));
    }

    private static FletExpressionTemplate? ReadExpressionTemplate(
        JsonElement parent,
        string propertyName,
        Issues errors,
        string path,
        int nesting)
    {
        if (!parent.TryGetProperty(propertyName, out JsonElement element))
            return null;
        return ReadExpressionTemplateElement(element, errors, path, nesting);
    }

    private static FletExpressionTemplate? ReadExpressionTemplateElement(
        JsonElement element,
        Issues errors,
        string path,
        int nesting)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path} expression templates must be objects");
            return null;
        }
        if (nesting >= FletPackageLimits.MaxExpressionNesting)
        {
            errors.Add(FletPackageCodes.TooDeep,
                $"{path} nests expression templates deeper than {FletPackageLimits.MaxExpressionNesting} levels");
            return null;
        }
        string? kind = ReadString(element, "kind", errors, required: true, path: path, maxLength: FletPackageLimits.MaxIdentifierLength);
        if (kind is null)
            return null;
        switch (kind)
        {
            case "capture":
                string? capture = ReadString(element, "capture", errors, required: true, path: path,
                    maxLength: FletPackageLimits.MaxIdentifierLength);
                if (capture is not null && !FletPackageNames.IsIdentifier(capture))
                {
                    errors.Add(FletPackageCodes.InvalidIdentifier, $"{path} capture '{capture}' must be an ASCII identifier");
                    return null;
                }
                return capture is null ? null : new FletExpressionTemplate(kind, Capture: capture);
            case "intLiteral":
                return new FletExpressionTemplate(kind, IntegerValue: ReadLong(element, "value", errors, path));
            case "name":
            {
                string? referenced = ReadString(element, "name", errors, required: true, path: path,
                    maxLength: FletPackageLimits.MaxIdentifierLength);
                if (referenced is not null && !FletPackageNames.IsIdentifier(referenced))
                {
                    errors.Add(FletPackageCodes.InvalidIdentifier, $"{path} name '{referenced}' must be an ASCII identifier");
                    return null;
                }
                return referenced is null ? null : new FletExpressionTemplate(kind, Name: referenced);
            }
            case "stringTemplate":
                string? template = ReadString(element, "template", errors, required: true, path: path,
                    maxLength: FletPackageLimits.MaxTemplateLength);
                return template is null ? null : new FletExpressionTemplate(kind, StringTemplate: template);
            case "call":
                string? name = ReadString(element, "name", errors, required: true, path: path,
                    maxLength: FletPackageLimits.MaxIdentifierLength);
                if (name is null)
                    return null;
                if (!FletPackageNames.IsIdentifier(name))
                {
                    errors.Add(FletPackageCodes.InvalidIdentifier, $"{path} call name '{name}' must be an ASCII identifier");
                    return null;
                }
                List<FletExpressionTemplate> arguments = [];
                if (element.TryGetProperty("arguments", out JsonElement argumentArray) &&
                    argumentArray.ValueKind == JsonValueKind.Array)
                {
                    if (!WithinCount(argumentArray, FletPackageLimits.MaxParameters, $"{path}.arguments", errors))
                        return null;
                    foreach (JsonElement argument in argumentArray.EnumerateArray())
                    {
                        FletExpressionTemplate? argumentTemplate =
                            ReadExpressionTemplateElement(argument, errors, path, nesting + 1);
                        if (argumentTemplate is not null)
                            arguments.Add(argumentTemplate);
                    }
                }
                return new FletExpressionTemplate(kind, Name: name, Arguments: arguments);
            case "binary":
                string? operatorText = ReadString(element, "operator", errors, required: true, path: path,
                    maxLength: FletPackageLimits.MaxIdentifierLength);
                if (!element.TryGetProperty("left", out JsonElement leftElement) ||
                    !element.TryGetProperty("right", out JsonElement rightElement) || operatorText is null)
                {
                    errors.Add($"{path} binary expression templates require 'operator', 'left', and 'right'");
                    return null;
                }
                FletExpressionTemplate? left = ReadExpressionTemplateElement(leftElement, errors, path, nesting + 1);
                FletExpressionTemplate? right = ReadExpressionTemplateElement(rightElement, errors, path, nesting + 1);
                if (left is null || right is null)
                    return null;
                return new FletExpressionTemplate(kind, Operator: operatorText, Left: left, Right: right);
            default:
                errors.Add($"{path} has unknown expression template kind '{kind}'");
                return null;
        }
    }

    private static List<FletAnnotationExtension> ReadAnnotations(JsonElement element, Issues errors, string path)
    {
        List<FletAnnotationExtension> annotations = [];
        if (!element.TryGetProperty("annotations", out JsonElement annotationsElement))
            return annotations;
        if (annotationsElement.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.annotations must be an array");
            return annotations;
        }
        if (!WithinCount(annotationsElement, FletPackageLimits.MaxAnnotations, $"{path}.annotations", errors))
            return annotations;
        foreach (JsonElement entry in annotationsElement.EnumerateArray())
        {
            FletAnnotationExtension? annotation = ReadAnnotation(entry, errors, path);
            if (annotation is null)
                continue;
            if (annotations.Any(existing => string.Equals(existing.Name, annotation.Name, StringComparison.Ordinal)))
            {
                errors.Add($"{path} declares annotation '{annotation.Name}' more than once");
                continue;
            }
            annotations.Add(annotation);
        }
        return annotations;
    }

    private static FletAnnotationExtension? ReadAnnotation(JsonElement element, Issues errors, string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path}.annotations entries must be objects");
            return null;
        }
        string? name = ReadString(element, "name", errors, required: true, path: path, maxLength: FletPackageLimits.MaxIdentifierLength);
        if (name is null)
            return null;
        if (!FletPackageNames.IsIdentifier(name))
        {
            errors.Add(FletPackageCodes.InvalidIdentifier, $"{path} annotation name '{name}' must be an ASCII identifier");
            return null;
        }
        if (FletCoreKeywords.IsReservedAnnotation(name))
        {
            errors.Add(FletPackageCodes.CoreKeyword,
                $"{path} annotation '@{name}' would shadow a core Froglet keyword or built-in annotation");
            return null;
        }
        string annotationPath = $"{path}.annotations['{name}']";

        FletAnnotationTargets targets = ReadAnnotationTargets(element, errors, annotationPath);
        if (targets == FletAnnotationTargets.None)
        {
            errors.Add($"{annotationPath} must declare at least one valid target");
            return null;
        }

        List<FletAnnotationParameter> parameters = [];
        if (element.TryGetProperty("parameters", out JsonElement parametersElement))
        {
            if (parametersElement.ValueKind != JsonValueKind.Array)
            {
                errors.Add($"{annotationPath}.parameters must be an array");
            }
            else if (WithinCount(parametersElement, FletPackageLimits.MaxParameters, $"{annotationPath}.parameters", errors))
            {
                foreach (JsonElement entry in parametersElement.EnumerateArray())
                {
                    FletAnnotationParameter? parameter = ReadAnnotationParameter(entry, errors, annotationPath);
                    if (parameter is null)
                        continue;
                    if (parameters.Any(existing =>
                            string.Equals(existing.Name, parameter.Name, StringComparison.Ordinal)))
                    {
                        errors.Add($"{annotationPath} declares parameter '{parameter.Name}' more than once");
                        continue;
                    }
                    parameters.Add(parameter);
                }
            }
        }

        return new FletAnnotationExtension(
            name,
            targets,
            parameters,
            ReadBool(element, "repeatable"),
            element.TryGetProperty("handler", out JsonElement handler)
                ? ReadHandlerReference(handler, errors, annotationPath)
                : null,
            ReadMetadata(element, errors, annotationPath),
            ReadString(element, "documentation", errors, required: false, path: annotationPath));
    }

    private static FletAnnotationParameter? ReadAnnotationParameter(
        JsonElement element,
        Issues errors,
        string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path}.parameters entries must be objects");
            return null;
        }
        string? name = ReadString(element, "name", errors, required: true, path: path, maxLength: FletPackageLimits.MaxIdentifierLength);
        string? typeName = ReadString(element, "type", errors, required: true, path: path, maxLength: FletPackageLimits.MaxIdentifierLength);
        if (name is null || typeName is null)
            return null;
        if (!FletPackageNames.IsIdentifier(name))
        {
            errors.Add(FletPackageCodes.InvalidIdentifier, $"{path} parameter name '{name}' must be an ASCII identifier");
            return null;
        }
        if (typeName is not ("String" or "Int" or "Bool" or "Float"))
        {
            errors.Add($"{path} parameter '{name}' has unsupported type '{typeName}'");
            return null;
        }
        object? defaultValue = null;
        if (element.TryGetProperty("default", out JsonElement defaultElement))
        {
            if (defaultElement.ValueKind == JsonValueKind.String &&
                defaultElement.GetString()!.Length > FletPackageLimits.MaxTextLength)
            {
                errors.Add(FletPackageCodes.TooMany,
                    $"{path} parameter '{name}' has a default longer than {FletPackageLimits.MaxTextLength} characters");
                return null;
            }
            defaultValue = defaultElement.ValueKind switch
            {
                JsonValueKind.String => defaultElement.GetString(),
                JsonValueKind.Number => defaultElement.TryGetInt64(out long integer)
                    ? integer
                    : defaultElement.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null
            };
        }
        return new FletAnnotationParameter(name, typeName, ReadBool(element, "required"), defaultValue);
    }

    private static FletAnnotationTargets ReadAnnotationTargets(
        JsonElement element,
        Issues errors,
        string path)
    {
        FletAnnotationTargets targets = FletAnnotationTargets.None;
        if (!element.TryGetProperty("targets", out JsonElement targetsElement))
            return targets;
        if (targetsElement.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.targets must be an array");
            return targets;
        }
        if (!WithinCount(targetsElement, FletPackageLimits.MaxNameListEntries, $"{path}.targets", errors))
            return targets;
        foreach (JsonElement entry in targetsElement.EnumerateArray())
        {
            string? value = entry.ValueKind == JsonValueKind.String ? entry.GetString() : null;
            FletAnnotationTargets parsed = value switch
            {
                "class" => FletAnnotationTargets.Class,
                "struct" => FletAnnotationTargets.Struct,
                "global" => FletAnnotationTargets.Global,
                "function" => FletAnnotationTargets.Function,
                _ => FletAnnotationTargets.None
            };
            if (parsed == FletAnnotationTargets.None)
            {
                errors.Add($"{path}.targets contains an unknown target '{Shorten(entry.ToString())}'");
                continue;
            }
            targets |= parsed;
        }
        return targets;
    }

    private static FletSyntaxContexts ReadContexts(
        JsonElement element,
        string propertyName,
        Issues errors,
        string path)
    {
        FletSyntaxContexts contexts = FletSyntaxContexts.None;
        if (!element.TryGetProperty(propertyName, out JsonElement contextsElement))
            return contexts;
        if (contextsElement.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.{propertyName} must be an array");
            return contexts;
        }
        if (!WithinCount(contextsElement, FletPackageLimits.MaxNameListEntries, $"{path}.{propertyName}", errors))
            return contexts;
        foreach (JsonElement entry in contextsElement.EnumerateArray())
        {
            string? value = entry.ValueKind == JsonValueKind.String ? entry.GetString() : null;
            FletSyntaxContexts parsed = value switch
            {
                "topLevel" or "class" => value == "topLevel"
                    ? FletSyntaxContexts.TopLevel
                    : FletSyntaxContexts.ClassBody,
                "struct" => FletSyntaxContexts.ClassBody,
                "classBody" => FletSyntaxContexts.ClassBody,
                "block" => FletSyntaxContexts.Block,
                "expression" => FletSyntaxContexts.Expression,
                "global" => FletSyntaxContexts.TopLevel,
                _ => FletSyntaxContexts.None
            };
            if (parsed == FletSyntaxContexts.None)
            {
                errors.Add($"{path}.{propertyName} contains an unknown context '{Shorten(entry.ToString())}'");
                continue;
            }
            contexts |= parsed;
        }
        return contexts;
    }

    private static SortedDictionary<string, string>? ReadMetadata(
        JsonElement element,
        Issues errors,
        string path)
    {
        if (!element.TryGetProperty("metadata", out JsonElement metadata))
            return null;
        if (metadata.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path}.metadata must be an object of string values");
            return null;
        }
        SortedDictionary<string, string> values = new(StringComparer.Ordinal);
        foreach (JsonProperty property in metadata.EnumerateObject())
        {
            if (values.Count >= FletPackageLimits.MaxMetadataEntries)
            {
                errors.Add(FletPackageCodes.TooMany,
                    $"{path}.metadata has more than {FletPackageLimits.MaxMetadataEntries} entries");
                return null;
            }
            if (!FletPackageNames.IsMetadataKey(property.Name))
            {
                errors.Add(FletPackageCodes.InvalidIdentifier,
                    $"{path}.metadata key '{Shorten(property.Name)}' must use ASCII letters, digits, '.', '_' and '-'");
                continue;
            }
            if (property.Value.ValueKind != JsonValueKind.String)
            {
                errors.Add($"{path}.metadata['{property.Name}'] must be a string");
                continue;
            }
            string value = property.Value.GetString()!;
            if (value.Length > FletPackageLimits.MaxTextLength)
            {
                errors.Add(FletPackageCodes.TooMany,
                    $"{path}.metadata['{property.Name}'] is longer than {FletPackageLimits.MaxTextLength} characters");
                continue;
            }
            values[property.Name] = value;
        }
        return values;
    }

    private static FletSyntaxContexts DefaultContexts(FletSyntaxCategory category) => category switch
    {
        FletSyntaxCategory.TopLevelDeclaration or FletSyntaxCategory.TypeDeclaration => FletSyntaxContexts.TopLevel,
        FletSyntaxCategory.MemberDeclaration => FletSyntaxContexts.ClassBody,
        FletSyntaxCategory.Modifier => FletSyntaxContexts.TopLevel | FletSyntaxContexts.ClassBody,
        FletSyntaxCategory.Statement => FletSyntaxContexts.Block | FletSyntaxContexts.TopLevel,
        FletSyntaxCategory.ExpressionHead => FletSyntaxContexts.Expression,
        _ => FletSyntaxContexts.TopLevel
    };

    private static bool TryParseCategory(string text, out FletSyntaxCategory category)
    {
        category = text switch
        {
            "topLevelDeclaration" => FletSyntaxCategory.TopLevelDeclaration,
            "typeDeclaration" => FletSyntaxCategory.TypeDeclaration,
            "memberDeclaration" => FletSyntaxCategory.MemberDeclaration,
            "modifier" => FletSyntaxCategory.Modifier,
            "statement" => FletSyntaxCategory.Statement,
            "expressionHead" => FletSyntaxCategory.ExpressionHead,
            "annotation" => FletSyntaxCategory.Annotation,
            _ => (FletSyntaxCategory)(-1)
        };
        return Enum.IsDefined(category);
    }

    private static bool TryParsePatternKind(string text, out FletPatternElementKind kind)
    {
        kind = text switch
        {
            "keyword" => FletPatternElementKind.Keyword,
            "punctuation" => FletPatternElementKind.Punctuation,
            "identifier" => FletPatternElementKind.Identifier,
            "qualifiedName" => FletPatternElementKind.QualifiedName,
            "typeReference" => FletPatternElementKind.TypeReference,
            "parameterList" => FletPatternElementKind.ParameterList,
            "expression" => FletPatternElementKind.Expression,
            "statement" => FletPatternElementKind.Statement,
            "block" => FletPatternElementKind.Block,
            "classBody" => FletPatternElementKind.ClassBody,
            "memberDeclaration" => FletPatternElementKind.MemberDeclaration,
            "optional" => FletPatternElementKind.Optional,
            "repeat" => FletPatternElementKind.Repeat,
            "choice" => FletPatternElementKind.Choice,
            "tokens" => FletPatternElementKind.Tokens,
            "parentheses" => FletPatternElementKind.Parentheses,
            _ => (FletPatternElementKind)(-1)
        };
        return Enum.IsDefined(kind);
    }

    /// <summary>True when <paramref name="array"/> has at most <paramref name="limit"/> entries; reports FLET1742 otherwise.</summary>
    private static bool WithinCount(JsonElement array, int limit, string path, Issues errors)
    {
        int count = array.GetArrayLength();
        if (count <= limit)
            return true;
        errors.Add(FletPackageCodes.TooMany, $"{path} has {count} entries; at most {limit} are allowed");
        return false;
    }

    private static string? ReadString(
        JsonElement element,
        string propertyName,
        Issues errors,
        bool required,
        string? path = null,
        int maxLength = FletPackageLimits.MaxTextLength)
    {
        string prefix = path is null ? propertyName : $"{path}.{propertyName}";
        if (!element.TryGetProperty(propertyName, out JsonElement value))
        {
            if (required)
                errors.Add($"'{prefix}' is required");
            return null;
        }
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
        {
            errors.Add($"'{prefix}' must be a non-empty string");
            return null;
        }
        string text = value.GetString()!;
        if (text.Length > maxLength)
        {
            errors.Add(FletPackageCodes.TooMany, $"'{prefix}' is longer than {maxLength} characters");
            return null;
        }
        return text;
    }

    private static int ReadInt(JsonElement element, string propertyName, Issues errors, bool required)
    {
        if (!element.TryGetProperty(propertyName, out JsonElement value))
        {
            if (required)
                errors.Add($"'{propertyName}' is required");
            return 0;
        }
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int result))
        {
            errors.Add($"'{propertyName}' must be an integer");
            return 0;
        }
        return result;
    }

    private static long ReadLong(JsonElement element, string propertyName, Issues errors, string path)
    {
        if (!element.TryGetProperty(propertyName, out JsonElement value) ||
            value.ValueKind != JsonValueKind.Number ||
            !value.TryGetInt64(out long result))
        {
            errors.Add($"{path}.{propertyName} must be an integer");
            return 0;
        }
        return result;
    }

    private static bool ReadBool(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    private static Version? ReadVersion(
        JsonElement element,
        string propertyName,
        Issues errors,
        bool required,
        string? path = null)
    {
        string? text = ReadString(element, propertyName, errors, required, path, FletPackageLimits.MaxNameLength);
        if (text is null)
            return null;
        if (!Version.TryParse(text.Contains('.') ? text : text + ".0", out Version? version))
        {
            errors.Add($"'{path ?? propertyName}' has invalid version '{text}'");
            return null;
        }
        return version;
    }

    /// <summary>A list of names, each checked by <paramref name="isValid"/> (FLET1743 otherwise) and bounded (FLET1742).</summary>
    private static List<string> ReadNameArray(
        JsonElement element,
        string propertyName,
        Issues errors,
        string path,
        Func<string, bool> isValid,
        string expected)
    {
        List<string> values = [];
        if (!element.TryGetProperty(propertyName, out JsonElement array))
            return values;
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.{propertyName} must be an array of strings");
            return values;
        }
        if (!WithinCount(array, FletPackageLimits.MaxNameListEntries, $"{path}.{propertyName}", errors))
            return values;
        foreach (JsonElement entry in array.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(entry.GetString()))
            {
                errors.Add($"{path}.{propertyName} must contain only non-empty strings");
                continue;
            }
            string value = entry.GetString()!;
            if (!isValid(value))
            {
                errors.Add(FletPackageCodes.InvalidIdentifier, $"{path}.{propertyName} entry '{Shorten(value)}' is not {expected}");
                continue;
            }
            values.Add(value);
        }
        return values;
    }

    /// <summary>Quotes at most 64 characters of a value in a message, so a huge value never makes a huge diagnostic.</summary>
    private static string Shorten(string value) => value.Length <= 64 ? value : value[..64] + "…";

    /// <summary>The problems of one document, in the order found, each with its code.</summary>
    private sealed class Issues
    {
        private readonly List<FletPackageReadIssue> _items = [];

        public int Count => _items.Count;

        /// <summary>True when a limit rule (rather than a plain schema violation) has already been reported.</summary>
        public bool HasLimitIssue => _items.Any(issue => issue.Code != Schema);

        public void Add(string message) => _items.Add(new FletPackageReadIssue(Schema, message));

        public void Add(string code, string message) => _items.Add(new FletPackageReadIssue(code, message));

        public FletPackageReadResult ToResult() =>
            new(null, _items.Select(issue => issue.Message).ToArray()) { Issues = _items.ToArray() };
    }
}
