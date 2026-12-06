using System.Text;
using System.Text.Json;

namespace Froglet.Packages.Projects;

/// <summary>
/// The JSON the project window and scripts exchange with <c>frog config</c>: the schema with each setting's value
/// (<c>frog config list --json</c>), and the changes to apply (<c>frog config apply</c> on standard input). Written
/// and read by hand, without reflection, so the single-file <c>frog</c> needs nothing more; untrusted (it comes from
/// another process), so every size is bounded and an unknown field is refused.
/// </summary>
public static class FrogProjectJson
{
    /// <summary>The protocol's version, written in every answer; a window refuses an answer of another major.</summary>
    public const int Version = 1;

    /// <summary>The largest changes document read (64 KiB): far more than a window sends.</summary>
    public const int MaxChangesBytes = 64 << 10;

    /// <summary>The most changes in one document.</summary>
    public const int MaxChanges = 256;

    /// <summary>
    /// <c>{"version":1,"manifest":…,"directory":…,"settings":[{id, section, label, help, kind, storage, advanced,
    /// default, openChoices, choices:[{value,label,help}], value:{text|items|entries}}…]}</c>.
    /// </summary>
    public static string State(string manifestPath, string directory, IReadOnlyDictionary<string, FrogProjectValue> values,
        bool includeAdvanced = true) => Write(writer =>
    {
        writer.WriteStartObject();
        writer.WriteNumber("version", Version);
        writer.WriteString("manifest", manifestPath);
        writer.WriteString("directory", directory);
        writer.WriteStartArray("sections");
        foreach (FrogProjectSection section in Enum.GetValues<FrogProjectSection>().Where(section => section != FrogProjectSection.Extension))
            writer.WriteStringValue(Name(section));
        writer.WriteEndArray();
        WriteExtensionSections(writer);
        writer.WriteStartArray("settings");
        foreach (FrogProjectSetting setting in FrogProjectSchema.Every.Where(setting => includeAdvanced || !setting.Advanced))
            WriteSetting(writer, setting, values.GetValueOrDefault(setting.Id) ?? FrogProjectValue.Empty);
        writer.WriteEndArray();
        writer.WriteEndObject();
    });

    /// <summary>The schema alone, for a form that creates a project: the same settings, no values; and the kinds.</summary>
    public static string Schema() => Write(writer =>
    {
        writer.WriteStartObject();
        writer.WriteNumber("version", Version);
        WriteChoices(writer, "kinds", FrogProjectSchema.Kinds);
        WriteExtensionSections(writer);
        writer.WriteStartArray("settings");
        foreach (FrogProjectSetting setting in FrogProjectSchema.Every)
            WriteSetting(writer, setting, FrogProjectValue.Empty);
        writer.WriteEndArray();
        writer.WriteEndObject();
    });

    /// <summary>One value, as <c>frog config get --json</c> prints it.</summary>
    public static string Value(FrogProjectValue value) => Write(writer => WriteValue(writer, value));

    /// <summary>
    /// Reads <c>[{"id":"license","op":"set","value":{"text":"MIT"}}, {"id":"forbid","op":"add","item":"net"}, …]</c>
    /// or <c>{"changes":[…]}</c>.
    /// </summary>
    public static IReadOnlyList<FrogProjectChange> ReadChanges(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxChangesBytes)
            throw new FrogProjectException($"the changes are larger than {MaxChangesBytes >> 10} KiB.");
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        }
        catch (JsonException exception)
        {
            throw new FrogProjectException("the changes are not JSON: " + exception.Message);
        }
        using (document)
        {
            JsonElement list = document.RootElement;
            if (list.ValueKind == JsonValueKind.Object)
            {
                CheckFields(list, "changes document", "changes");
                if (!list.TryGetProperty("changes", out list))
                    throw new FrogProjectException("the changes document has no \"changes\".");
            }
            if (list.ValueKind != JsonValueKind.Array)
                throw new FrogProjectException("the changes are a list: [{\"id\": …, \"op\": …}].");
            if (list.GetArrayLength() > MaxChanges)
                throw new FrogProjectException($"more than {MaxChanges} changes at once.");
            List<FrogProjectChange> changes = [];
            foreach (JsonElement element in list.EnumerateArray())
                changes.Add(ReadChange(element));
            return changes;
        }
    }

    /// <summary>
    /// Reads a new project's form, as the window sends it to <c>frog new --from-json</c>:
    /// <c>{"name":"pond","kind":"game","targets":["vm"],"ui":true,"platforms":[],"forbid":["net"],"license":"MIT",
    /// "description":"…","dependencies":["json@^1.2.0"],"extension":".toy"}</c>; every field but the name may be left
    /// out (its default), <c>"license": null</c> writes none.
    /// </summary>
    public static FrogProjectSpec ReadSpec(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxChangesBytes)
            throw new FrogProjectException($"the project's form is larger than {MaxChangesBytes >> 10} KiB.");
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 });
        }
        catch (JsonException exception)
        {
            throw new FrogProjectException("the project's form is not JSON: " + exception.Message);
        }
        using (document)
        {
            JsonElement form = document.RootElement;
            if (form.ValueKind != JsonValueKind.Object)
                throw new FrogProjectException("the project's form is an object: {\"name\": …}.");
            CheckFields(form, "project's form", "name", "kind", "template", "location", "targets", "ui", "platforms", "forbid",
                "license", "description", "dependencies", "extension", "answers", "trustGenerator");
            FrogProjectSpec spec = new() { Name = RequiredString(form, "name") };
            string? templateId = OptionalString(form, "template");
            if (templateId is not null)
            {
                if (FrogProjectCatalog.TryParseCoreTemplateId(templateId, out string coreKind))
                {
                    spec = spec with { TemplateId = templateId, Kind = coreKind, Targets = coreKind == "site" ? ["web"] : spec.Targets };
                }
                else if (FrogProjectCatalog.FindBuiltInExample(templateId) is { } builtIn)
                {
                    spec = spec with
                    {
                        TemplateId = "example:" + builtIn.Id,
                        Kind = builtIn.Kind,
                        Ui = builtIn.Ui,
                        Targets = builtIn.Kind == "site" ? ["web"] : spec.Targets
                    };
                }
                else if (FrogProjectCatalog.FindExtensionItem(templateId) is { } extItem)
                {
                    string extKind = extItem.Template?.Kind ?? "app";
                    bool extUi = extItem.Template?.Ui ?? false;
                    spec = spec with
                    {
                        TemplateId = templateId,
                        Kind = extKind,
                        Ui = extUi,
                        Targets = extKind == "site" ? ["web"] : spec.Targets
                    };
                }
                else
                {
                    throw new FrogProjectException($"unknown template '{templateId}'.");
                }
            }
            if (form.TryGetProperty("kind", out JsonElement kind))
            {
                string text = kind.ValueKind == JsonValueKind.String ? kind.GetString()! : throw new FrogProjectException("\"kind\" is a string.");
                if (!FrogProjectCreator.TryParseKind(text, out string parsed))
                    throw new FrogProjectException($"unknown kind '{text}'.");
                spec = spec with { Kind = parsed, Targets = parsed == "site" ? ["web"] : spec.Targets };
            }
            if (form.TryGetProperty("ui", out JsonElement ui))
            {
                spec = spec with
                {
                    Ui = ui.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        _ => throw new FrogProjectException("\"ui\" is true or false.")
                    }
                };
            }
            if (form.TryGetProperty("trustGenerator", out JsonElement trustGenerator))
            {
                spec = spec with
                {
                    TrustGenerator = trustGenerator.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        _ => throw new FrogProjectException("\"trustGenerator\" is true or false.")
                    }
                };
            }
            if (form.TryGetProperty("license", out JsonElement license))
            {
                spec = spec with
                {
                    License = license.ValueKind switch
                    {
                        JsonValueKind.Null => null,
                        JsonValueKind.String => license.GetString(),
                        _ => throw new FrogProjectException("\"license\" is a string or null.")
                    }
                };
            }
            spec = spec with
            {
                Targets = Strings(form, "targets") ?? spec.Targets,
                Platforms = Strings(form, "platforms") ?? spec.Platforms,
                Forbid = Strings(form, "forbid") ?? spec.Forbid,
                Dependencies = Strings(form, "dependencies") ?? spec.Dependencies,
                Description = OptionalString(form, "description"),
                LanguageExtension = OptionalString(form, "extension"),
                Location = OptionalString(form, "location"),
                Answers = ReadAnswers(form)
            };
            return spec;
        }
    }

    private static IReadOnlyDictionary<string, string>? ReadAnswers(JsonElement form)
    {
        if (!form.TryGetProperty("answers", out JsonElement answers) || answers.ValueKind == JsonValueKind.Null)
            return null;
        if (answers.ValueKind != JsonValueKind.Object)
            throw new FrogProjectException("\"answers\" is an object.");
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        foreach (JsonProperty entry in answers.EnumerateObject())
        {
            if (map.Count >= MaxChanges)
                throw new FrogProjectException($"more than {MaxChanges} answers at once.");
            string value = entry.Value.ValueKind switch
            {
                JsonValueKind.String => entry.Value.GetString()!,
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Number when entry.Value.TryGetInt64(out long number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => throw new FrogProjectException($"answer '{entry.Name}' must be a string, number, or boolean.")
            };
            map[entry.Name] = value;
        }
        return map;
    }

    private static IReadOnlyList<string>? Strings(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement list))
            return null;
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > MaxChanges ||
            list.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
            throw new FrogProjectException($"\"{name}\" is a list of strings.");
        return list.EnumerateArray().Select(item => item.GetString()!).ToList();
    }

    private static string? OptionalString(JsonElement element, string name) =>
        !element.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind == JsonValueKind.String ? value.GetString() : throw new FrogProjectException($"\"{name}\" is a string.");

    private static FrogProjectChange ReadChange(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new FrogProjectException("a change is an object: {\"id\": …, \"op\": …}.");
        CheckFields(element, "change", "id", "op", "value", "item");
        string id = RequiredString(element, "id");
        FrogProjectSettings.Require(id);
        FrogProjectOperation operation = RequiredString(element, "op") switch
        {
            "set" => FrogProjectOperation.Set,
            "unset" => FrogProjectOperation.Unset,
            "add" => FrogProjectOperation.Add,
            "remove" => FrogProjectOperation.Remove,
            string other => throw new FrogProjectException($"unknown operation '{other}': set, unset, add or remove.")
        };
        FrogProjectValue? value = element.TryGetProperty("value", out JsonElement valueElement) ? ReadValue(valueElement) : null;
        string? item = element.TryGetProperty("item", out JsonElement itemElement)
            ? itemElement.ValueKind == JsonValueKind.String ? itemElement.GetString() : throw new FrogProjectException("\"item\" is a string.")
            : null;
        if (operation == FrogProjectOperation.Set && value is null)
            throw new FrogProjectException($"set {id} needs a \"value\".");
        if (operation is FrogProjectOperation.Add or FrogProjectOperation.Remove && item is null)
            throw new FrogProjectException($"{(operation == FrogProjectOperation.Add ? "add" : "remove")} {id} needs an \"item\".");
        return new FrogProjectChange(id, operation, value, item);
    }

    private static FrogProjectValue ReadValue(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new FrogProjectException("a value is an object: {\"text\": …}, {\"items\": […]} or {\"entries\": {…}}.");
        CheckFields(element, "value", "text", "items", "entries");
        if (element.TryGetProperty("text", out JsonElement text))
        {
            return text.ValueKind == JsonValueKind.String
                ? FrogProjectValue.OfText(text.GetString()!)
                : throw new FrogProjectException("\"text\" is a string.");
        }
        if (element.TryGetProperty("items", out JsonElement items))
        {
            if (items.ValueKind != JsonValueKind.Array || items.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
                throw new FrogProjectException("\"items\" is a list of strings.");
            return FrogProjectValue.OfItems(items.EnumerateArray().Select(item => item.GetString()!));
        }
        if (element.TryGetProperty("entries", out JsonElement entries))
        {
            if (entries.ValueKind != JsonValueKind.Object || entries.EnumerateObject().Any(entry => entry.Value.ValueKind != JsonValueKind.String))
                throw new FrogProjectException("\"entries\" maps names to strings.");
            return FrogProjectValue.OfEntries(entries.EnumerateObject().Select(entry => new KeyValuePair<string, string>(entry.Name, entry.Value.GetString()!)));
        }
        return FrogProjectValue.Empty;
    }

    private static void CheckFields(JsonElement element, string what, params string[] known)
    {
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!known.Contains(property.Name, StringComparer.Ordinal))
                throw new FrogProjectException($"unknown field \"{property.Name}\" in a {what}.");
        }
    }

    private static string RequiredString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new FrogProjectException($"\"{name}\" is required, a string.");

    // ───────────────────────────── writing ─────────────────────────────

    private static void WriteSetting(Utf8JsonWriter writer, FrogProjectSetting setting, FrogProjectValue value)
    {
        writer.WriteStartObject();
        writer.WriteString("id", setting.Id);
        writer.WriteString("section", SectionOf(setting));
        if (setting.Extension is { } extension)
            writer.WriteString("extension", extension);
        writer.WriteString("label", setting.Label);
        writer.WriteString("help", setting.Help);
        writer.WriteString("kind", setting.Kind.ToString().ToLowerInvariant());
        writer.WriteString("storage", setting.Storage.ToString().ToLowerInvariant());
        writer.WriteBoolean("advanced", setting.Advanced);
        writer.WriteBoolean("available", setting.IsAvailable);
        writer.WriteBoolean("openChoices", setting.OpenChoices);
        if (setting.Default is { } defaultText)
            writer.WriteString("default", defaultText);
        if (setting.Choices is { } choices)
            WriteChoices(writer, "choices", choices);
        writer.WritePropertyName("value");
        WriteValue(writer, value);
        writer.WriteEndObject();
    }

    private static void WriteChoices(Utf8JsonWriter writer, string name, IReadOnlyList<FrogProjectChoice> choices)
    {
        writer.WriteStartArray(name);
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

    private static void WriteValue(Utf8JsonWriter writer, FrogProjectValue value)
    {
        writer.WriteStartObject();
        if (value.Text is { } text)
            writer.WriteString("text", text);
        if (value.Items.Count > 0)
        {
            writer.WriteStartArray("items");
            foreach (string item in value.Items)
                writer.WriteStringValue(item);
            writer.WriteEndArray();
        }
        if (value.Entries.Count > 0)
        {
            writer.WriteStartObject("entries");
            foreach ((string key, string entry) in value.Entries)
                writer.WriteString(key, entry);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }

    /// <summary>A setting's section in JSON: its core section's name, or <c>ext.&lt;id&gt;</c> for an extension's.</summary>
    public static string SectionOf(FrogProjectSetting setting) =>
        setting.Extension is { } extension ? FrogExtensionManifest.SettingsBlock(extension) : Name(setting.Section);

    /// <summary><c>"extensionSections": [{"id": "ext.lilyframe", "extension": "lilyframe", "label": "LilyFrame"}]</c>, in order.</summary>
    private static void WriteExtensionSections(Utf8JsonWriter writer)
    {
        writer.WriteStartArray("extensionSections");
        foreach (IGrouping<string?, FrogProjectSetting> group in FrogProjectSchema.Contributed.GroupBy(setting => setting.Extension))
        {
            writer.WriteStartObject();
            writer.WriteString("id", FrogExtensionManifest.SettingsBlock(group.Key!));
            writer.WriteString("extension", group.Key);
            writer.WriteString("label", group.First().SectionLabel ?? group.Key);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    /// <summary>A section's name in JSON and on the command line: <c>general</c>, <c>advanced</c>.</summary>
    public static string Name(FrogProjectSection section) => section.ToString().ToLowerInvariant();

    private static string Write(Action<Utf8JsonWriter> write)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true }))
            write(writer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
