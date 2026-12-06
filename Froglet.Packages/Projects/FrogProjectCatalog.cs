using System.Text;
using System.Text.Json;
using Froglet.Extensions;
using Froglet.ProjectSystem;

namespace Froglet.Packages.Projects;

/// <summary>A category in the project browser (left sidebar).</summary>
public sealed record FrogCatalogCategory(string Id, string Label, string? ExtensionId = null);

/// <summary>An item in the project browser catalog (core type, built-in example, or extension template/example).</summary>
public sealed record FrogCatalogItem(
    string Id,
    string Kind,
    string Category,
    string Name,
    string Description,
    string Source,
    string? ExtensionId,
    bool Ui,
    string DefaultTargets,
    bool HasGenerator,
    bool GeneratorTrusted,
    string? Logo,
    string? Banner,
    string? ReadMore,
    IReadOnlyList<FrogExtensionField> Questions);

/// <summary>A built-in starter example (<c>example:&lt;id&gt;</c>).</summary>
public sealed record BuiltInExample(
    string Id,
    string Name,
    string Description,
    string Category,
    string Kind,
    bool Ui,
    string? ReadMore,
    Func<string, IReadOnlyList<FrogTemplateFile>> Files);

/// <summary>
/// The unified project catalog shown by the project window and <c>frog new --from-json</c>: core project types
/// (<c>core:application</c>, …), built-in examples (<c>example:&lt;id&gt;</c>), and templates/examples contributed
/// by enabled <c>.frogpkg</c> extensions (<c>ext:&lt;id&gt;/&lt;template&gt;</c>).
/// </summary>
public static class FrogProjectCatalog
{
    private static readonly IReadOnlyList<FrogCatalogCategory> BuiltInCategories =
    [
        new("all", "All"),
        new("core", "Project types"),
        new("examples", "Examples"),
        new("apps", "Apps"),
        new("learning", "Learning")
    ];

    private static readonly IReadOnlyList<BuiltInExample> BuiltInExamples =
    [
        new("hello", "Hello Froglet", "A minimal Froglet program with a reusable function and one test.", "learning", "app", false, null,
            name => FrogTemplates.Files(FrogTemplateKind.App, name)),
        new("fletx-counter", "FLETX Counter App", "An interactive Froglet UI window written in .fletx components and MOSS styles.", "apps", "app", true, null,
            name => FrogProjectCreator.Files(new FrogProjectSpec { Name = name, Kind = "app", Ui = true })),
        new("pond-crossing", "Pond Crossing", "A terminal game loop separating pure rules from rendering, with tests.", "examples", "game", false, null,
            name => FrogTemplates.Files(FrogTemplateKind.Game, name)),
        new("web-site", "Froglet Web Site", "A web site served by the standard http module.", "examples", "site", false, null,
            name => FrogTemplates.Files(FrogTemplateKind.Web, name))
    ];

    /// <summary>All categories (built-in plus distinct categories contributed by enabled extensions).</summary>
    public static IReadOnlyList<FrogCatalogCategory> Categories()
    {
        List<FrogCatalogCategory> list = [.. BuiltInCategories];
        HashSet<string> seen = new(list.Select(category => category.Id), StringComparer.Ordinal);
        foreach (FrogExtensionManifest extension in FrogExtensions.EnabledManifests())
        {
            foreach (FrogExtensionCategory category in extension.Categories)
            {
                if (seen.Add(category.Id))
                    list.Add(new FrogCatalogCategory(category.Id, category.Label, extension.Id));
            }
        }
        return list;
    }

    /// <summary>All catalog items (core types, built-in examples, and enabled extension templates/examples).</summary>
    public static IReadOnlyList<FrogCatalogItem> Items()
    {
        IReadOnlyList<FrogExtensionEntry> enabledEntries = FrogExtensions.LoadAll(out _)
            .Where(entry => entry.Record.Enabled && entry.Manifest is not null)
            .ToList();
        IReadOnlyList<FrogExtensionField> allFields = enabledEntries
            .SelectMany(entry => entry.Manifest!.Fields)
            .ToList();

        List<FrogCatalogItem> items = [];

        foreach (FrogProjectChoice kind in FrogProjectSchema.Kinds)
        {
            string id = CoreIdOfKind(kind.Value);
            string category = kind.Value == "app" ? "core" : "core";
            items.Add(new FrogCatalogItem(
                id,
                kind.Value,
                category,
                kind.Label,
                Capitalize(kind.Help),
                "Core",
                null,
                Ui: false,
                DefaultTargets: kind.Value == "site" ? "web" : "vm",
                HasGenerator: false,
                GeneratorTrusted: true,
                Logo: null,
                Banner: null,
                ReadMore: null,
                Questions: allFields.Where(field => field.AskedFor(id) || field.AskedFor($"core:{kind.Value}")).ToList()));
        }

        foreach (BuiltInExample example in BuiltInExamples)
        {
            string id = "example:" + example.Id;
            items.Add(new FrogCatalogItem(
                id,
                example.Kind,
                example.Category,
                example.Name,
                example.Description,
                "Example",
                null,
                example.Ui,
                DefaultTargets: example.Kind == "site" ? "web" : "vm",
                HasGenerator: false,
                GeneratorTrusted: true,
                Logo: null,
                Banner: null,
                ReadMore: example.ReadMore,
                Questions: allFields.Where(field => field.AskedFor(id)).ToList()));
        }

        foreach (FrogExtensionEntry entry in enabledEntries)
        {
            FrogExtensionManifest manifest = entry.Manifest!;
            bool hasGenerator = manifest.Generator is not null;
            bool generatorTrusted = entry.Record.GeneratorTrusted;
            string? fallbackLogo = FrogExtensions.PngDataUri(manifest, manifest.Logo);

            foreach (FrogExtensionTemplate template in manifest.Templates)
            {
                string id = $"ext:{manifest.Id}/{template.Id}";
                items.Add(new FrogCatalogItem(
                    id,
                    template.Kind,
                    template.Category,
                    template.Name,
                    template.Description,
                    manifest.Name,
                    manifest.Id,
                    template.Ui,
                    DefaultTargets: template.Kind == "site" ? "web" : "vm",
                    HasGenerator: hasGenerator,
                    GeneratorTrusted: generatorTrusted,
                    Logo: FrogExtensions.PngDataUri(manifest, template.Logo) ?? fallbackLogo,
                    Banner: FrogExtensions.PngDataUri(manifest, template.Banner),
                    ReadMore: template.ReadMore ?? manifest.Homepage,
                    Questions: manifest.Fields.Where(field => field.AskedFor(id)).ToList()));
            }

            foreach (FrogExtensionExample example in manifest.Examples)
            {
                string id = $"ext:{manifest.Id}/{example.Id}";
                items.Add(new FrogCatalogItem(
                    id,
                    "app",
                    example.Category,
                    example.Name,
                    example.Description,
                    manifest.Name,
                    manifest.Id,
                    Ui: false,
                    DefaultTargets: "vm",
                    HasGenerator: hasGenerator,
                    GeneratorTrusted: generatorTrusted,
                    Logo: FrogExtensions.PngDataUri(manifest, example.Logo) ?? fallbackLogo,
                    Banner: FrogExtensions.PngDataUri(manifest, example.Banner),
                    ReadMore: example.ReadMore ?? manifest.Homepage,
                    Questions: manifest.Fields.Where(field => field.AskedFor(id)).ToList()));
            }
        }

        return items;
    }

    /// <summary>Canonical core template id for a kind (<c>app</c> -> <c>core:application</c>, etc.).</summary>
    public static string CoreIdOfKind(string kind) => kind switch
    {
        "app" => "core:application",
        "lib" => "core:library",
        "game" => "core:game",
        "site" => "core:site",
        "pack" => "core:pack",
        "language" => "core:language",
        _ => "core:" + kind
    };

    /// <summary>Tries to parse a <c>core:*</c> template id into a project kind.</summary>
    public static bool TryParseCoreTemplateId(string templateId, out string kind)
    {
        kind = "";
        if (!templateId.StartsWith("core:", StringComparison.OrdinalIgnoreCase))
            return false;
        return FrogProjectCreator.TryParseKind(templateId["core:".Length..], out kind);
    }

    /// <summary>Tries to find a built-in <c>example:&lt;id&gt;</c>.</summary>
    public static BuiltInExample? FindBuiltInExample(string templateId)
    {
        if (!templateId.StartsWith("example:", StringComparison.OrdinalIgnoreCase))
            return null;
        string id = templateId["example:".Length..];
        return BuiltInExamples.FirstOrDefault(example => string.Equals(example.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Tries to find an extension template or example (<c>ext:&lt;extId&gt;/&lt;itemId&gt;</c>).</summary>
    public static (FrogExtensionEntry Entry, FrogExtensionTemplate? Template, FrogExtensionExample? Example)? FindExtensionItem(string templateId)
    {
        if (!templateId.StartsWith("ext:", StringComparison.Ordinal))
            return null;
        string rest = templateId["ext:".Length..];
        int slash = rest.IndexOf('/');
        if (slash <= 0 || slash == rest.Length - 1)
            return null;
        string extId = rest[..slash];
        string itemId = rest[(slash + 1)..];
        FrogExtensionEntry? entry = FrogExtensions.FindEnabled(extId);
        if (entry?.Manifest is null)
            return null;
        if (entry.Manifest.Templates.FirstOrDefault(template => template.Id == itemId) is { } template)
            return (entry, template, null);
        if (entry.Manifest.Examples.FirstOrDefault(example => example.Id == itemId) is { } example)
            return (entry, null, example);
        return null;
    }

    /// <summary>Validates that <paramref name="templateId"/> refers to a known core type, example, or enabled extension item.</summary>
    public static bool IsKnownTemplateId(string templateId) =>
        TryParseCoreTemplateId(templateId, out _) ||
        FindBuiltInExample(templateId) is not null ||
        FindExtensionItem(templateId) is not null;

    /// <summary>Builds the JSON payload returned by <c>frog new --catalog --json</c> and <c>std.project.catalog()</c>.</summary>
    public static string ToJson(IReadOnlyList<FrogDetectedIde> ides)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", FrogProjectJson.Version);

            writer.WriteStartArray("categories");
            foreach (FrogCatalogCategory category in Categories())
            {
                writer.WriteStartObject();
                writer.WriteString("id", category.Id);
                writer.WriteString("label", category.Label);
                if (category.ExtensionId is { } extensionId)
                    writer.WriteString("extensionId", extensionId);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteStartArray("items");
            foreach (FrogCatalogItem item in Items())
            {
                writer.WriteStartObject();
                writer.WriteString("id", item.Id);
                writer.WriteString("kind", item.Kind);
                writer.WriteString("category", item.Category);
                writer.WriteString("name", item.Name);
                writer.WriteString("description", item.Description);
                writer.WriteString("source", item.Source);
                if (item.ExtensionId is { } extensionId)
                    writer.WriteString("extensionId", extensionId);
                writer.WriteBoolean("ui", item.Ui);
                writer.WriteString("defaultTargets", item.DefaultTargets);
                writer.WriteBoolean("hasGenerator", item.HasGenerator);
                writer.WriteBoolean("generatorTrusted", item.GeneratorTrusted);
                if (item.Logo is { } logo)
                    writer.WriteString("logo", logo);
                if (item.Banner is { } banner)
                    writer.WriteString("banner", banner);
                if (item.ReadMore is { } readMore)
                    writer.WriteString("readMore", readMore);
                writer.WriteStartArray("questions");
                foreach (FrogExtensionField field in item.Questions)
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", field.Id);
                    writer.WriteString("label", field.Label);
                    writer.WriteString("help", field.Help);
                    writer.WriteString("type", field.Type);
                    writer.WriteBoolean("required", field.Required);
                    writer.WriteBoolean("stored", field.Stored);
                    if (field.Default is { } fallback)
                        writer.WriteString("default", fallback);
                    if (field.Choices is { } choices)
                    {
                        writer.WriteStartArray("choices");
                        foreach (FrogProjectChoice choice in choices)
                        {
                            writer.WriteStartObject();
                            writer.WriteString("value", choice.Value);
                            writer.WriteString("label", choice.Label);
                            writer.WriteString("help", choice.Help);
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            WriteIdesArray(writer, ides);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    public static string IdesJson(IReadOnlyList<FrogDetectedIde> ides)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", FrogProjectJson.Version);
            WriteIdesArray(writer, ides);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteIdesArray(Utf8JsonWriter writer, IReadOnlyList<FrogDetectedIde> ides)
    {
        writer.WriteStartArray("ides");
        foreach (FrogDetectedIde ide in ides)
        {
            writer.WriteStartObject();
            writer.WriteString("id", ide.Id);
            writer.WriteString("name", ide.Name);
            writer.WriteBoolean("available", ide.Available);
            if (ide.Executable is { } exe)
                writer.WriteString("executable", exe);
            writer.WriteString("commandHint", ide.CommandHint);
            writer.WriteString("source", ide.Source);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
