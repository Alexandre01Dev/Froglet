using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Froglet.Hosting;

namespace Froglet.Extensions;

/// <summary>The result of reading one package JSON document.</summary>
public sealed record FletPackageReadResult(FletPackage? Package, IReadOnlyList<string> Errors)
{
    public bool IsSuccess => Package is not null && Errors.Count == 0;
}

/// <summary>
/// Reads and validates `froglet-package.json` documents into the immutable package model.
/// Parsing is manual over <see cref="JsonDocument"/>: it is deterministic, reflection-free, and
/// every schema violation produces a precise error path instead of a serializer exception.
/// The reader never executes anything from the document and rejects unknown top-level shapes.
/// </summary>
public static class FletPackageJsonReader
{
    public const int SupportedSchemaVersion = 1;

    public static FletPackageReadResult Read(string json, string sourcePath)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        List<string> errors = [];
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
        }
        catch (JsonException exception)
        {
            return new FletPackageReadResult(null, [$"invalid JSON: {exception.Message}"]);
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new FletPackageReadResult(null, ["the package document must be a JSON object"]);

            int schemaVersion = ReadInt(root, "schemaVersion", errors, required: true);
            if (errors.Count == 0 && schemaVersion != SupportedSchemaVersion)
                errors.Add($"schemaVersion {schemaVersion} is not supported; expected {SupportedSchemaVersion}");

            string? id = ReadString(root, "id", errors, required: true);
            if (id is not null && !FletFeatureNameFacts.IsQualifiedName(id))
                errors.Add($"id '{id}' is not a valid qualified package identifier");

            string? versionText = ReadString(root, "version", errors, required: true);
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
            List<FletPackageDependency> dependencies = ReadDependencies(root, errors);
            List<FletPackageFeature> features = ReadFeatures(root, errors);
            if (features.Count == 0)
                errors.Add("a package must declare at least one feature");

            if (errors.Count > 0 || id is null || version is null)
                return new FletPackageReadResult(null, errors);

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
                    documentation) { SemanticVersion = semanticVersion?.ToString() ?? versionText! },
                errors);
        }
    }

    private static Version ReadFrogletCompatibility(JsonElement root, List<string> errors)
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

    private static List<FletPackageDependency> ReadDependencies(JsonElement root, List<string> errors)
    {
        List<FletPackageDependency> dependencies = [];
        if (!root.TryGetProperty("dependencies", out JsonElement element))
            return dependencies;
        if (element.ValueKind != JsonValueKind.Array)
        {
            errors.Add("'dependencies' must be an array");
            return dependencies;
        }

        foreach (JsonElement entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                errors.Add("every dependency must be an object with 'id' and 'minimumVersion'");
                continue;
            }
            string? id = ReadString(entry, "id", errors, required: true, path: "dependencies");
            bool hasConstraint = entry.TryGetProperty("version", out _);
            bool hasMinimum = entry.TryGetProperty("minimumVersion", out _);
            if (hasConstraint && hasMinimum)
                errors.Add("dependencies must specify either 'version' or 'minimumVersion', not both");
            string? constraint = hasConstraint
                ? ReadString(entry, "version", errors, required: true, path: "dependencies") : null;
            if (constraint is not null && !FletVersionConstraint.TryParse(constraint, out _))
                errors.Add($"dependencies.version has invalid constraint '{constraint}'");
            Version? minimum = hasConstraint ? new Version(0, 0) :
                ReadVersion(entry, "minimumVersion", errors, required: true, path: "dependencies");
            if (id is null || minimum is null)
                continue;
            if (!FletFeatureNameFacts.IsQualifiedName(id))
            {
                errors.Add($"dependency id '{id}' is not a valid qualified identifier");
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

    private static List<FletPackageFeature> ReadFeatures(JsonElement root, List<string> errors)
    {
        List<FletPackageFeature> features = [];
        if (!root.TryGetProperty("features", out JsonElement element) ||
            element.ValueKind != JsonValueKind.Array)
        {
            if (element.ValueKind is not JsonValueKind.Undefined and not JsonValueKind.Array)
                errors.Add("'features' must be an array");
            return features;
        }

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

    private static FletPackageFeature? ReadFeature(JsonElement element, List<string> errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add("every feature must be a JSON object");
            return null;
        }
        string? name = ReadString(element, "name", errors, required: true, path: "features");
        if (name is null)
            return null;
        if (!FletFeatureNameFacts.IsQualifiedName(name) || !name.Contains('.'))
        {
            errors.Add($"feature name '{name}' must be a dotted qualified name such as 'vendor.feature'");
            return null;
        }

        string path = $"features['{name}']";
        FletFeaturePermission permissions = ReadPermissions(element, errors, path);
        List<string> requiredModules = ReadStringArray(element, "requiredModules", errors, path);
        List<string> incompatible = ReadStringArray(element, "incompatibleFeatures", errors, path);
        string? documentation = ReadString(element, "documentation", errors, required: false, path: path);
        List<FletSyntaxExtension> syntaxes = ReadSyntaxes(element, errors, path);
        List<FletAnnotationExtension> annotations = ReadAnnotations(element, errors, path);

        return new FletPackageFeature(
            name,
            permissions,
            requiredModules,
            incompatible,
            syntaxes,
            annotations,
            documentation);
    }

    private static FletFeaturePermission ReadPermissions(JsonElement element, List<string> errors, string path)
    {
        FletFeaturePermission permissions = FletFeaturePermission.Declarative;
        if (!element.TryGetProperty("permissions", out JsonElement permissionsElement))
            return permissions;
        if (permissionsElement.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.permissions must be an array of permission names");
            return permissions;
        }
        foreach (JsonElement entry in permissionsElement.EnumerateArray())
        {
            string? value = entry.ValueKind == JsonValueKind.String ? entry.GetString() : null;
            if (value is null || !FletFeaturePermissionFacts.TryParse(value, out FletFeaturePermission parsed))
            {
                errors.Add($"{path}.permissions contains an unknown permission '{entry}'");
                continue;
            }
            permissions |= parsed;
        }
        return permissions;
    }

    private static List<FletSyntaxExtension> ReadSyntaxes(JsonElement element, List<string> errors, string path)
    {
        List<FletSyntaxExtension> syntaxes = [];
        if (!element.TryGetProperty("syntaxes", out JsonElement syntaxesElement))
            return syntaxes;
        if (syntaxesElement.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.syntaxes must be an array");
            return syntaxes;
        }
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

    private static FletSyntaxExtension? ReadSyntax(JsonElement element, List<string> errors, string featurePath)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{featurePath}.syntaxes entries must be objects");
            return null;
        }
        string? id = ReadString(element, "id", errors, required: true, path: featurePath);
        string? categoryText = ReadString(element, "category", errors, required: true, path: featurePath);
        if (id is null || categoryText is null)
            return null;
        string path = $"{featurePath}.syntaxes['{id}']";
        if (!TryParseCategory(categoryText, out FletSyntaxCategory category))
        {
            errors.Add($"{path} has unknown category '{categoryText}'");
            return null;
        }

        FletSyntaxContexts contexts = ReadContexts(element, "contexts", errors, path);
        if (contexts == FletSyntaxContexts.None)
            contexts = DefaultContexts(category);

        List<FletPatternElement> pattern = ReadPatternElements(element, "pattern", errors, path);
        if (pattern.Count == 0)
        {
            errors.Add($"{path} must declare a non-empty pattern");
            return null;
        }
        if (pattern[0].Kind != FletPatternElementKind.Keyword || string.IsNullOrWhiteSpace(pattern[0].Text))
        {
            errors.Add($"{path} must start with a literal keyword element");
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

    private static List<FletPatternElement> ReadPatternElements(
        JsonElement parent,
        string propertyName,
        List<string> errors,
        string path)
    {
        List<FletPatternElement> elements = [];
        if (!parent.TryGetProperty(propertyName, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
        {
            if (array.ValueKind is not JsonValueKind.Undefined)
                errors.Add($"{path}.{propertyName} must be an array");
            return elements;
        }

        foreach (JsonElement entry in array.EnumerateArray())
        {
            FletPatternElement? element = ReadPatternElement(entry, errors, path);
            if (element is not null)
                elements.Add(element);
        }
        return elements;
    }

    private static FletPatternElement? ReadPatternElement(JsonElement element, List<string> errors, string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path} pattern elements must be objects");
            return null;
        }
        string? kindText = ReadString(element, "kind", errors, required: true, path: path);
        if (kindText is null)
            return null;
        if (!TryParsePatternKind(kindText, out FletPatternElementKind kind))
        {
            errors.Add($"{path} has unknown pattern element kind '{kindText}'");
            return null;
        }

        string? text = ReadString(element, "text", errors, required: false, path: path);
        string? capture = ReadString(element, "capture", errors, required: false, path: path);
        string? separator = ReadString(element, "separator", errors, required: false, path: path);
        int maxCount = ReadInt(element, "maxCount", errors, required: false);
        List<FletPatternElement> children = ReadPatternElements(element, "elements", errors, path);

        switch (kind)
        {
            case FletPatternElementKind.Keyword or FletPatternElementKind.Punctuation
                when string.IsNullOrWhiteSpace(text):
                errors.Add($"{path} '{kindText}' elements require a literal 'text'");
                return null;
            case FletPatternElementKind.Keyword when !IsIdentifierText(text!):
                errors.Add($"{path} keyword '{text}' must be an identifier");
                return null;
            case FletPatternElementKind.Identifier or FletPatternElementKind.QualifiedName or
                FletPatternElementKind.TypeReference or FletPatternElementKind.ParameterList or
                FletPatternElementKind.Expression or FletPatternElementKind.Statement or
                FletPatternElementKind.Block or FletPatternElementKind.ClassBody or
                FletPatternElementKind.MemberDeclaration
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
            case FletPatternElementKind.Repeat when maxCount is <= 0 or > 256:
                errors.Add($"{path} 'repeat' elements require a bounded 'maxCount' between 1 and 256");
                return null;
        }

        return new FletPatternElement(kind, text, capture, children.Count > 0 ? children : null, separator, maxCount);
    }

    private static FletLoweringTemplate? ReadLowering(JsonElement element, List<string> errors, string path)
    {
        if (!element.TryGetProperty("lowering", out JsonElement lowering) ||
            lowering.ValueKind != JsonValueKind.Object ||
            !lowering.TryGetProperty("declarations", out JsonElement declarations) ||
            declarations.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path} must declare 'lowering.declarations'");
            return null;
        }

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
        List<string> errors,
        string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path} lowering declarations must be objects");
            return null;
        }
        string? kind = ReadString(element, "kind", errors, required: true, path: path);
        if (kind is null)
            return null;
        if (kind is not ("class" or "struct" or "global" or "function" or "expressionStatement" or "passthrough"))
        {
            errors.Add($"{path} has unknown lowering declaration kind '{kind}'");
            return null;
        }

        List<FletHandlerReference>? handlers = ReadHandlerReferences(element, errors, path);
        return new FletDeclarationTemplate(
            kind,
            ReadTemplateValue(element, "name", errors, path),
            ReadTemplateValue(element, "type", errors, path),
            ReadTemplateValue(element, "body", errors, path),
            ReadTemplateValue(element, "initializer", errors, path),
            ReadTemplateValue(element, "parameters", errors, path),
            ReadStringArray(element, "interfaces", errors, path),
            ReadFieldTemplates(element, errors, path),
            handlers,
            ReadExpressionTemplate(element, "expression", errors, path),
            ReadString(element, "passthroughCapture", errors, required: false, path: path),
            ReadMetadata(element, errors, path));
    }

    private static List<FletHandlerReference>? ReadHandlerReferences(
        JsonElement element,
        List<string> errors,
        string path)
    {
        if (!element.TryGetProperty("handlers", out JsonElement handlers))
            return null;
        if (handlers.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.handlers must be an array");
            return null;
        }
        List<FletHandlerReference> references = [];
        foreach (JsonElement entry in handlers.EnumerateArray())
        {
            FletHandlerReference? reference = ReadHandlerReference(entry, errors, path);
            if (reference is not null)
                references.Add(reference);
        }
        return references;
    }

    private static FletHandlerReference? ReadHandlerReference(JsonElement element, List<string> errors, string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path} handler references must be objects with 'id' and 'version'");
            return null;
        }
        string? id = ReadString(element, "id", errors, required: true, path: path);
        Version? version = ReadVersion(element, "version", errors, required: true, path: path);
        if (id is null || version is null)
            return null;
        if (!FletFeatureNameFacts.IsQualifiedName(id))
        {
            errors.Add($"{path} handler id '{id}' is not a valid qualified identifier");
            return null;
        }
        return new FletHandlerReference(id, version);
    }

    private static List<FletFieldTemplate>? ReadFieldTemplates(JsonElement element, List<string> errors, string path)
    {
        if (!element.TryGetProperty("fields", out JsonElement fields))
            return null;
        if (fields.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.fields must be an array");
            return null;
        }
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
                ReadExpressionTemplate(entry, "default", errors, path)));
        }
        return templates;
    }

    private static FletTemplateValue? ReadTemplateValue(
        JsonElement parent,
        string propertyName,
        List<string> errors,
        string path)
    {
        if (!parent.TryGetProperty(propertyName, out JsonElement element))
            return null;
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path}.{propertyName} must be an object with 'capture' or 'template'");
            return null;
        }
        string? capture = ReadString(element, "capture", errors, required: false, path: path);
        string? template = ReadString(element, "template", errors, required: false, path: path);
        if (capture is null && template is null)
        {
            errors.Add($"{path}.{propertyName} requires either 'capture' or 'template'");
            return null;
        }
        return new FletTemplateValue(capture, template, ReadBool(element, "optional"));
    }

    private static FletExpressionTemplate? ReadExpressionTemplate(
        JsonElement parent,
        string propertyName,
        List<string> errors,
        string path)
    {
        if (!parent.TryGetProperty(propertyName, out JsonElement element))
            return null;
        return ReadExpressionTemplateElement(element, errors, path);
    }

    private static FletExpressionTemplate? ReadExpressionTemplateElement(
        JsonElement element,
        List<string> errors,
        string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path} expression templates must be objects");
            return null;
        }
        string? kind = ReadString(element, "kind", errors, required: true, path: path);
        if (kind is null)
            return null;
        switch (kind)
        {
            case "capture":
                string? capture = ReadString(element, "capture", errors, required: true, path: path);
                return capture is null ? null : new FletExpressionTemplate(kind, Capture: capture);
            case "intLiteral":
                return new FletExpressionTemplate(kind, IntegerValue: ReadLong(element, "value", errors, path));
            case "stringTemplate":
                string? template = ReadString(element, "template", errors, required: true, path: path);
                return template is null ? null : new FletExpressionTemplate(kind, StringTemplate: template);
            case "call":
                string? name = ReadString(element, "name", errors, required: true, path: path);
                if (name is null)
                    return null;
                List<FletExpressionTemplate> arguments = [];
                if (element.TryGetProperty("arguments", out JsonElement argumentArray) &&
                    argumentArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement argument in argumentArray.EnumerateArray())
                    {
                        FletExpressionTemplate? argumentTemplate =
                            ReadExpressionTemplateElement(argument, errors, path);
                        if (argumentTemplate is not null)
                            arguments.Add(argumentTemplate);
                    }
                }
                return new FletExpressionTemplate(kind, Name: name, Arguments: arguments);
            case "binary":
                string? operatorText = ReadString(element, "operator", errors, required: true, path: path);
                FletExpressionTemplate? left = ReadExpressionTemplate(element, "left", errors, path);
                FletExpressionTemplate? right = ReadExpressionTemplate(element, "right", errors, path);
                if (operatorText is null || left is null || right is null)
                {
                    errors.Add($"{path} binary expression templates require 'operator', 'left', and 'right'");
                    return null;
                }
                return new FletExpressionTemplate(kind, Operator: operatorText, Left: left, Right: right);
            default:
                errors.Add($"{path} has unknown expression template kind '{kind}'");
                return null;
        }
    }

    private static List<FletAnnotationExtension> ReadAnnotations(JsonElement element, List<string> errors, string path)
    {
        List<FletAnnotationExtension> annotations = [];
        if (!element.TryGetProperty("annotations", out JsonElement annotationsElement))
            return annotations;
        if (annotationsElement.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.annotations must be an array");
            return annotations;
        }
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

    private static FletAnnotationExtension? ReadAnnotation(JsonElement element, List<string> errors, string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path}.annotations entries must be objects");
            return null;
        }
        string? name = ReadString(element, "name", errors, required: true, path: path);
        if (name is null)
            return null;
        if (!IsIdentifierText(name))
        {
            errors.Add($"{path} annotation name '{name}' must be an identifier");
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
            else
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
        List<string> errors,
        string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path}.parameters entries must be objects");
            return null;
        }
        string? name = ReadString(element, "name", errors, required: true, path: path);
        string? typeName = ReadString(element, "type", errors, required: true, path: path);
        if (name is null || typeName is null)
            return null;
        if (typeName is not ("String" or "Int" or "Bool" or "Float"))
        {
            errors.Add($"{path} parameter '{name}' has unsupported type '{typeName}'");
            return null;
        }
        object? defaultValue = null;
        if (element.TryGetProperty("default", out JsonElement defaultElement))
        {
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
        List<string> errors,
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
                errors.Add($"{path}.targets contains an unknown target '{entry}'");
                continue;
            }
            targets |= parsed;
        }
        return targets;
    }

    private static FletSyntaxContexts ReadContexts(
        JsonElement element,
        string propertyName,
        List<string> errors,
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
                errors.Add($"{path}.{propertyName} contains an unknown context '{entry}'");
                continue;
            }
            contexts |= parsed;
        }
        return contexts;
    }

    private static IReadOnlyDictionary<string, string>? ReadMetadata(
        JsonElement element,
        List<string> errors,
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
            if (property.Value.ValueKind != JsonValueKind.String)
            {
                errors.Add($"{path}.metadata['{property.Name}'] must be a string");
                continue;
            }
            values[property.Name] = property.Value.GetString()!;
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
            _ => (FletPatternElementKind)(-1)
        };
        return Enum.IsDefined(kind);
    }

    private static string? ReadString(
        JsonElement element,
        string propertyName,
        List<string> errors,
        bool required,
        string? path = null)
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
        return value.GetString();
    }

    private static int ReadInt(JsonElement element, string propertyName, List<string> errors, bool required)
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

    private static long ReadLong(JsonElement element, string propertyName, List<string> errors, string path)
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
        List<string> errors,
        bool required,
        string? path = null)
    {
        string? text = ReadString(element, propertyName, errors, required, path);
        if (text is null)
            return null;
        if (!Version.TryParse(text.Contains('.') ? text : text + ".0", out Version? version))
        {
            errors.Add($"'{path ?? propertyName}' has invalid version '{text}'");
            return null;
        }
        return version;
    }

    private static List<string> ReadStringArray(
        JsonElement element,
        string propertyName,
        List<string> errors,
        string path)
    {
        List<string> values = [];
        if (!element.TryGetProperty(propertyName, out JsonElement array))
            return values;
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.{propertyName} must be an array of strings");
            return values;
        }
        foreach (JsonElement entry in array.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(entry.GetString()))
            {
                errors.Add($"{path}.{propertyName} must contain only non-empty strings");
                continue;
            }
            values.Add(entry.GetString()!);
        }
        return values;
    }

    private static bool IsIdentifierText(string value)
    {
        if (value.Length == 0 || !(char.IsLetter(value[0]) || value[0] == '_'))
            return false;
        return value.Skip(1).All(character => char.IsLetterOrDigit(character) || character == '_');
    }
}
