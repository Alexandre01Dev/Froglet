using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Froglet.Packages.Projects;

/// <summary>A field an extension adds to <c>frog new</c> (a question) or to <c>frog config</c> (a stored setting).</summary>
/// <param name="Id">Its id inside the extension (<c>theme</c>); the setting is <c>ext.&lt;extension&gt;.&lt;id&gt;</c>.</param>
/// <param name="Label">Displayed field name.</param>
/// <param name="Help">Description shown in the wizard.</param>
/// <param name="Choices">Allowed choices, when enumerated.</param>
/// <param name="Default">Initial value, when specified.</param>
/// <param name="Pattern">Validation rule for text.</param>
/// <param name="Required">Whether the field requires a value.</param>
/// <param name="Min">Optional lower bound.</param>
/// <param name="Max">Optional upper bound.</param>
/// <param name="Type"><c>text</c>, <c>number</c>, <c>bool</c>, <c>choice</c> or <c>choices</c>.</param>
/// <param name="Stored">Kept in the project's <c>ext.&lt;extension&gt; { … }</c> block, so <c>frog config</c> shows it.</param>
/// <param name="Ask">Asked by <c>frog new</c> for these templates (<c>core:app</c>, <c>ext:lilyframe/app</c>, <c>*</c>).</param>
public sealed record FrogExtensionField(
    string Id,
    string Label,
    string Help,
    string Type,
    IReadOnlyList<FrogProjectChoice>? Choices,
    string? Default,
    Regex? Pattern,
    bool Required,
    bool Stored,
    IReadOnlyList<string> Ask,
    long? Min = null,
    long? Max = null)
{
    /// <summary>Why <paramref name="text"/> is not a value of this field, or null.</summary>
    public string? Check(string text)
    {
        if (text.Length == 0)
            return Required ? $"{Label} is required." : null;
        if (text.Length > FrogProjectSettings.MaxTextLength)
            return $"{Label} is longer than {FrogProjectSettings.MaxTextLength} characters.";
        switch (Type)
        {
            case "bool":
                return text is "true" or "false" ? null : $"{Label} is true or false.";
            case "number":
                if (!long.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out long number))
                    return $"{Label} is a whole number.";
                if (Min is { } min && number < min)
                    return $"{Label} is at least {min}.";
                if (Max is { } max && number > max)
                    return $"{Label} is at most {max}.";
                return null;
            case "choice":
                return Choices!.Any(choice => choice.Value == text) ? null
                    : $"'{text}' is not a choice of {Label}: {string.Join(", ", Choices!.Select(choice => choice.Value))}.";
            case "choices":
                foreach (string word in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (Choices!.All(choice => choice.Value != word))
                        return $"'{word}' is not a choice of {Label}: {string.Join(", ", Choices!.Select(choice => choice.Value))}.";
                }
                return null;
            default:
                if (text.Contains('\n') || text.Contains('\r'))
                    return $"{Label} is one line.";
                if (Pattern is { } pattern)
                {
                    try
                    {
                        if (!pattern.IsMatch(text))
                            return $"'{text}' is not a valid {Label.ToLowerInvariant()}.";
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        return $"'{text}' could not be checked as a {Label.ToLowerInvariant()}: the extension's pattern took too long.";
                    }
                }
                return null;
        }
    }

    /// <summary>Whether frog new asks it when the project is made from <paramref name="templateId"/>.</summary>
    public bool AskedFor(string templateId) => Ask.Any(pattern => pattern == "*" || pattern == templateId ||
        (pattern.EndsWith("/*", StringComparison.Ordinal) && templateId.StartsWith(pattern[..^1], StringComparison.Ordinal)));
}

/// <summary>A category of the catalogue an extension adds (or names: <c>examples</c>, <c>apps</c>…).</summary>
public sealed record FrogExtensionCategory(string Id, string Label);

/// <summary>
/// A project type an extension provides: the core kind it starts from, then its own files copied over it (with
/// <c>{{name}}</c> and <c>{{answer.&lt;field&gt;}}</c> filled in).
/// </summary>
public sealed record FrogExtensionTemplate(
    string Id,
    string Name,
    string Description,
    string Category,
    string Kind,
    bool Ui,
    string? Files,
    string? Logo,
    string? Banner,
    string? ReadMore);

/// <summary>A ready-made project an extension ships (an example or an app): a folder copied into the new project.</summary>
public sealed record FrogExtensionExample(
    string Id,
    string Name,
    string Description,
    string Category,
    string Folder,
    string? Logo,
    string? Banner,
    string? ReadMore);

/// <summary>
/// How an IDE is found, declaratively: executables looked for on the PATH, file paths (with <c>%VARIABLE%</c> and a
/// <c>*</c> per folder level), registry values holding a path. Never a command to run.
/// </summary>
public sealed record FrogIdeDetector(
    string Id,
    string Name,
    IReadOnlyList<string> Commands,
    IReadOnlyList<string> Paths,
    IReadOnlyList<string> RegistryKeys,
    IReadOnlyList<string> Platforms);

/// <summary>
/// An extension's <c>frog-extension.json</c>: what an installed <c>.frogpkg</c> contributes to <c>frog new</c>,
/// <c>frog config</c> and the project window. Read by hand (no reflection, untrusted input): every size is bounded,
/// every path is confined to the extension's folder, every image checked, every URL https; a broken part is left out
/// with a warning, a broken manifest refused as a whole.
/// </summary>
public sealed record FrogExtensionManifest(
    string Id,
    string Name,
    string Publisher,
    string Version,
    string Description,
    string? Logo,
    string? Homepage,
    IReadOnlyList<FrogExtensionCategory> Categories,
    IReadOnlyList<FrogExtensionTemplate> Templates,
    IReadOnlyList<FrogExtensionExample> Examples,
    IReadOnlyList<FrogExtensionField> Fields,
    string? SettingsLabel,
    IReadOnlyList<FrogIdeDetector> IdeDetectors,
    string? Generator,
    string Root,
    IReadOnlyList<string> Warnings)
{
    public const string FileName = "frog-extension.json";

    /// <summary>The start of an extension's settings block in project.pad (the compiler ignores <c>ext.&lt;id&gt;</c> blocks).</summary>
    public const string SettingsPrefix = "ext.";
    public const int Format = 1;
    public const int MaxManifestBytes = 256 << 10;
    public const int MaxImageBytes = 256 << 10;
    public const int MaxItems = 64;

    /// <summary>Category ids the catalogue always has; an extension may put items in them without declaring them.</summary>
    public static readonly IReadOnlyList<string> BuiltInCategories = ["core", "examples", "apps", "learning"];

    private static readonly Regex IdPattern = new("^[a-z][a-z0-9-]{0,63}$", RegexOptions.CultureInvariant);
    private static readonly Regex VersionPattern = new(@"^\d{1,9}\.\d{1,9}\.\d{1,9}(-[0-9A-Za-z.-]{1,40})?$", RegexOptions.CultureInvariant);
    private static readonly Regex CommandPattern = new(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", RegexOptions.CultureInvariant);

    /// <summary>The manifest block an extension's settings live in: <c>ext.&lt;id&gt;</c>.</summary>
    public static string SettingsBlock(string extension) => SettingsPrefix + extension;

    /// <summary>Whether <paramref name="id"/> is an extension, template, field or category id.</summary>
    public static bool IsId(string? id) => id is not null && IdPattern.IsMatch(id);

    /// <summary>The fields kept in the project (shown by frog config).</summary>
    public IEnumerable<FrogExtensionField> StoredFields => Fields.Where(entry => entry.Stored);

    /// <summary>A path of the manifest, inside the extension's folder.</summary>
    public string PathOf(string relative) => Path.GetFullPath(Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>
    /// The settings this extension adds to the project's schema: its stored fields, as <c>ext.&lt;id&gt;.&lt;field&gt;</c>
    /// owned properties of the <c>ext.&lt;id&gt;</c> block.
    /// </summary>
    public IEnumerable<FrogProjectSetting> Settings() => StoredFields.Select(field => new FrogProjectSetting(
        SettingsBlock(Id) + "." + field.Id,
        FrogProjectSection.Extension,
        field.Label,
        field.Help,
        field.Type switch
        {
            "choice" or "bool" => FrogProjectValueKind.Choice,
            "choices" => FrogProjectValueKind.Choices,
            _ => FrogProjectValueKind.Text
        },
        FrogProjectStorage.OwnedProperty,
        Choices: field.Type == "bool" ? [new("true", "Yes", ""), new("false", "No", "")] : field.Choices,
        Pattern: field.Type == "number" ? new Regex(@"^-?\d{1,18}$") : field.Pattern,
        Default: field.Default,
        Bare: field.Type is "number" or "bool",
        Extension: Id,
        SectionLabel: SettingsLabel ?? Name));

    /// <summary>Reads and checks <c>frog-extension.json</c> in <paramref name="root"/>; throws a <see cref="FrogPackageException"/> when it is unusable.</summary>
    public static FrogExtensionManifest Load(string root)
    {
        root = Path.GetFullPath(root);
        string path = Path.Combine(root, FileName);
        if (!File.Exists(path))
            throw new FrogPackageException($"No {FileName} in {root}: it is not a frog extension.");
        if (new FileInfo(path).Length > MaxManifestBytes)
            throw new FrogPackageException($"{FileName} is larger than {MaxManifestBytes >> 10} KiB.");
        return Parse(File.ReadAllText(path, Encoding.UTF8), root);
    }

    /// <summary>Reads and checks a manifest's text; paths are resolved against <paramref name="root"/>.</summary>
    public static FrogExtensionManifest Parse(string json, string root)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxManifestBytes)
            throw new FrogPackageException($"{FileName} is larger than {MaxManifestBytes >> 10} KiB.");
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException exception)
        {
            throw new FrogPackageException($"{FileName} is not JSON: {exception.Message}");
        }
        using (document)
            return new Reader(Path.GetFullPath(root)).Read(document.RootElement);
    }

    private sealed class Reader(string root)
    {
        private readonly List<string> _warnings = [];

        public FrogExtensionManifest Read(JsonElement element)
        {
            Object(element, FileName);
            KnownFields(element, FileName, "format", "id", "name", "publisher", "version", "description", "logo", "homepage",
                "categories", "templates", "examples", "fields", "settingsLabel", "ideDetectors", "generator");
            if (!element.TryGetProperty("format", out JsonElement format) || format.ValueKind != JsonValueKind.Number ||
                !format.TryGetInt32(out int number) || number != Format)
                throw new FrogPackageException($"{FileName}: \"format\" is {Format} (this frog reads that format only).");
            string id = Required(element, "id", 64);
            if (!IsId(id))
                throw new FrogPackageException($"{FileName}: \"id\" '{id}' is lowercase letters, digits and '-', starting with a letter.");
            string version = Required(element, "version", 64);
            if (!VersionPattern.IsMatch(version))
                throw new FrogPackageException($"{FileName}: \"version\" '{version}' is not a version (1.2.3).");

            List<FrogExtensionCategory> categories = [];
            foreach (JsonElement item in List(element, "categories"))
            {
                Object(item, "category");
                KnownFields(item, "category", "id", "label");
                string category = Required(item, "id", 64);
                if (!IsId(category) || BuiltInCategories.Contains(category) || categories.Any(other => other.Id == category))
                {
                    Warn($"category '{category}' is left out: its id is invalid, built in, or given twice.");
                    continue;
                }
                categories.Add(new FrogExtensionCategory(category, Required(item, "label", 40)));
            }
            HashSet<string> known = [.. BuiltInCategories, .. categories.Select(category => category.Id)];

            List<FrogExtensionField> fields = [];
            foreach (JsonElement item in List(element, "fields"))
            {
                try
                {
                    FrogExtensionField field = Field(item);
                    if (fields.Any(other => other.Id == field.Id))
                        throw new FrogPackageException($"field '{field.Id}' is given twice.");
                    fields.Add(field);
                }
                catch (FrogPackageException exception)
                {
                    Warn("a field is left out: " + exception.Message);
                }
            }

            List<FrogExtensionTemplate> templates = [];
            foreach (JsonElement item in List(element, "templates"))
            {
                try
                {
                    Object(item, "template");
                    KnownFields(item, "template", "id", "name", "description", "category", "kind", "ui", "files", "logo", "banner", "readMore");
                    string template = Required(item, "id", 64);
                    if (!IsId(template) || templates.Any(other => other.Id == template))
                        throw new FrogPackageException($"template id '{template}' is invalid or given twice.");
                    string kind = Optional(item, "kind", 16) ?? "app";
                    if (!FrogProjectCreator.TryParseKind(kind, out string parsedKind) || parsedKind == "language")
                        throw new FrogPackageException($"template '{template}': kind '{kind}' is not app, lib, game, site or pack.");
                    string? files = Optional(item, "files", 260);
                    if (files is not null)
                        Folder(files, $"template '{template}'");
                    templates.Add(new FrogExtensionTemplate(template, Required(item, "name", 80), Optional(item, "description", 500) ?? "",
                        Category(item, known), parsedKind, Bool(item, "ui"), files, Image(item, "logo"), Image(item, "banner"), Url(item, "readMore")));
                }
                catch (FrogPackageException exception)
                {
                    Warn("a template is left out: " + exception.Message);
                }
            }

            List<FrogExtensionExample> examples = [];
            foreach (JsonElement item in List(element, "examples"))
            {
                try
                {
                    Object(item, "example");
                    KnownFields(item, "example", "id", "name", "description", "category", "folder", "logo", "banner", "readMore");
                    string example = Required(item, "id", 64);
                    if (!IsId(example) || examples.Any(other => other.Id == example))
                        throw new FrogPackageException($"example id '{example}' is invalid or given twice.");
                    string folder = Required(item, "folder", 260);
                    Folder(folder, $"example '{example}'");
                    string category = item.TryGetProperty("category", out _) ? Category(item, known) : "examples";
                    examples.Add(new FrogExtensionExample(example, Required(item, "name", 80), Optional(item, "description", 500) ?? "",
                        category, folder, Image(item, "logo"), Image(item, "banner"), Url(item, "readMore")));
                }
                catch (FrogPackageException exception)
                {
                    Warn("an example is left out: " + exception.Message);
                }
            }

            List<FrogIdeDetector> detectors = [];
            foreach (JsonElement item in List(element, "ideDetectors"))
            {
                try
                {
                    detectors.Add(Detector(item));
                }
                catch (FrogPackageException exception)
                {
                    Warn("an IDE detector is left out: " + exception.Message);
                }
            }

            string? generator = Optional(element, "generator", 260);
            if (generator is not null)
            {
                string full = Confined(generator, "generator");
                if (!File.Exists(full) || !full.EndsWith(".flet", StringComparison.Ordinal))
                    throw new FrogPackageException($"{FileName}: the generator '{generator}' is not a .flet file of the extension.");
            }

            return new FrogExtensionManifest(id, Required(element, "name", 80), Required(element, "publisher", 80), version,
                Optional(element, "description", 500) ?? "", Image(element, "logo"), Url(element, "homepage"), categories, templates,
                examples, fields, Optional(element, "settingsLabel", 40), detectors, generator, root, _warnings);
        }

        private FrogExtensionField Field(JsonElement item)
        {
            Object(item, "field");
            KnownFields(item, "field", "id", "label", "help", "type", "choices", "default", "pattern", "required", "stored", "ask", "min", "max");
            string id = Required(item, "id", 64);
            if (!IsId(id))
                throw new FrogPackageException($"field id '{id}' is lowercase letters, digits and '-'.");
            string type = Optional(item, "type", 16) ?? "text";
            if (type is not ("text" or "number" or "bool" or "choice" or "choices"))
                throw new FrogPackageException($"field '{id}': type '{type}' is text, number, bool, choice or choices.");
            List<FrogProjectChoice>? choices = null;
            if (type is "choice" or "choices")
            {
                choices = [];
                foreach (JsonElement choice in List(item, "choices"))
                {
                    if (choice.ValueKind == JsonValueKind.String && IsWord(choice.GetString()))
                    {
                        choices.Add(new FrogProjectChoice(choice.GetString()!, choice.GetString()!, ""));
                        continue;
                    }
                    Object(choice, "choice");
                    KnownFields(choice, "choice", "value", "label", "help");
                    string value = Required(choice, "value", 64);
                    if (!IsWord(value))
                        throw new FrogPackageException($"field '{id}': choice '{value}' is a word (letters, digits, '-', '_', '.').");
                    choices.Add(new FrogProjectChoice(value, Optional(choice, "label", 80) ?? value, Optional(choice, "help", 200) ?? ""));
                }
                if (choices.Count == 0 || choices.Select(choice => choice.Value).Distinct().Count() != choices.Count)
                    throw new FrogPackageException($"field '{id}' needs distinct choices.");
            }
            Regex? pattern = null;
            if (Optional(item, "pattern", 200) is { } text)
            {
                try
                {
                    pattern = new Regex(text, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
                }
                catch (ArgumentException)
                {
                    throw new FrogPackageException($"field '{id}': its pattern is not a regular expression.");
                }
            }
            List<string> ask = [];
            foreach (JsonElement target in List(item, "ask"))
            {
                string? word = target.ValueKind == JsonValueKind.String ? target.GetString() : null;
                if (word is null || word.Length > 140 || !(word == "*" || Regex.IsMatch(word, @"^(core|ext|example):[a-z0-9/*-]+$")))
                    throw new FrogPackageException($"field '{id}': \"ask\" lists template ids (core:app, ext:<id>/<template>) or *.");
                ask.Add(word);
            }
            FrogExtensionField field = new(id, Required(item, "label", 80), Optional(item, "help", 300) ?? "", type, choices,
                DefaultOf(item), pattern, Bool(item, "required"), Bool(item, "stored"), ask, Long(item, "min"), Long(item, "max"));
            if (field.Default is { } fallback && field.Check(fallback) is { } refusal)
                throw new FrogPackageException($"field '{id}': its default does not fit: {refusal}");
            if (!field.Stored && field.Ask.Count == 0)
                throw new FrogPackageException($"field '{id}' is neither stored nor asked: give it \"stored\": true or \"ask\".");
            return field;
        }

        private static string? DefaultOf(JsonElement item)
        {
            if (!item.TryGetProperty("default", out JsonElement value) || value.ValueKind == JsonValueKind.Null)
                return null;
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString()!.Length <= 500 ? value.GetString() : throw new FrogPackageException("a default is too long."),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Number when value.TryGetInt64(out long number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => throw new FrogPackageException("a default is a string, a whole number or true/false.")
            };
        }

        private FrogIdeDetector Detector(JsonElement item)
        {
            Object(item, "IDE detector");
            KnownFields(item, "IDE detector", "id", "name", "commands", "paths", "registryKeys", "platforms");
            string id = Required(item, "id", 64);
            if (!IsId(id))
                throw new FrogPackageException($"IDE id '{id}' is lowercase letters, digits and '-'.");
            List<string> commands = Strings(item, "commands", 128);
            if (commands.Any(command => !CommandPattern.IsMatch(command)))
                throw new FrogPackageException($"IDE '{id}': a command is an executable's name, without a folder or arguments.");
            List<string> paths = Strings(item, "paths", 260);
            if (paths.Any(path => path.Contains("..", StringComparison.Ordinal) || path.IndexOfAny(['"', '<', '>', '|', '\n']) >= 0))
                throw new FrogPackageException($"IDE '{id}': a path holds '..' or a character a path cannot.");
            List<string> keys = Strings(item, "registryKeys", 260);
            if (keys.Any(key => !Regex.IsMatch(key, @"^(HKCU|HKLM|HKEY_CURRENT_USER|HKEY_LOCAL_MACHINE)\\[^\n""]+$")))
                throw new FrogPackageException($"IDE '{id}': a registry key starts with HKCU\\ or HKLM\\.");
            List<string> platforms = Strings(item, "platforms", 16);
            if (commands.Count + paths.Count + keys.Count == 0)
                throw new FrogPackageException($"IDE '{id}' gives no command, path or registry key to look for.");
            return new FrogIdeDetector(id, Required(item, "name", 80), commands, paths, keys, platforms);
        }

        private string Category(JsonElement item, HashSet<string> known)
        {
            string category = Optional(item, "category", 64) ?? "examples";
            if (!known.Contains(category))
                throw new FrogPackageException($"category '{category}' is not declared.");
            return category;
        }

        private string Confined(string relative, string what)
        {
            if (Path.IsPathRooted(relative) || relative.Contains('\\') || relative.Split('/').Any(part => part is ".." or "." or ""))
                throw new FrogPackageException($"{what}: '{relative}' is a relative path inside the extension, with '/'.");
            string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new FrogPackageException($"{what}: '{relative}' leaves the extension's folder.");
            // No link may lead out: every part of the path is a plain file or folder.
            for (string? part = full; part is not null && part.Length > root.Length; part = Path.GetDirectoryName(part))
            {
                if (File.Exists(part) || Directory.Exists(part))
                {
                    if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                        throw new FrogPackageException($"{what}: '{relative}' goes through a link.");
                }
            }
            return full;
        }

        private void Folder(string relative, string what)
        {
            if (!Directory.Exists(Confined(relative, what)))
                throw new FrogPackageException($"{what}: the folder '{relative}' is not in the extension.");
        }

        /// <summary>An image path, or null with a warning when it is missing, too large, or not an SVG or a PNG.</summary>
        private string? Image(JsonElement item, string name)
        {
            string? relative;
            try
            {
                relative = Optional(item, name, 260);
                if (relative is null)
                    return null;
                string full = Confined(relative, name);
                if (FrogExtensionImages.Refusal(full) is { } refusal)
                    throw new FrogPackageException($"{name} '{relative}' {refusal}");
                return relative;
            }
            catch (FrogPackageException exception)
            {
                Warn(exception.Message + " The default icon is shown instead.");
                return null;
            }
        }

        private string? Url(JsonElement item, string name)
        {
            string? text = Optional(item, name, 500);
            if (text is null)
                return null;
            if (FrogExtensionImages.IsSafeUrl(text))
                return text;
            Warn($"{name} '{text}' is left out: only https:// addresses are opened.");
            return null;
        }

        private void Warn(string message) => _warnings.Add(message);
    }

    private static bool IsWord(string? text) => text is { Length: > 0 and <= 64 } && Regex.IsMatch(text, "^[A-Za-z0-9][A-Za-z0-9._-]*$");

    private static void Object(JsonElement element, string what)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new FrogPackageException($"{FileName}: a {what} is an object.");
    }

    private static void KnownFields(JsonElement element, string what, params string[] known)
    {
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!known.Contains(property.Name, StringComparer.Ordinal))
                throw new FrogPackageException($"{FileName}: unknown field \"{property.Name}\" in a {what}.");
        }
    }

    private static IEnumerable<JsonElement> List(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement list) || list.ValueKind == JsonValueKind.Null)
            return [];
        if (list.ValueKind != JsonValueKind.Array)
            throw new FrogPackageException($"{FileName}: \"{name}\" is a list.");
        if (list.GetArrayLength() > MaxItems)
            throw new FrogPackageException($"{FileName}: \"{name}\" has more than {MaxItems} entries.");
        return list.EnumerateArray().ToList();
    }

    private static List<string> Strings(JsonElement element, string name, int maxLength) =>
        List(element, name).Select(item => item.ValueKind == JsonValueKind.String && item.GetString()!.Length <= maxLength
            ? item.GetString()!
            : throw new FrogPackageException($"{FileName}: \"{name}\" lists strings of at most {maxLength} characters.")).ToList();

    private static string Required(JsonElement element, string name, int maxLength) =>
        Optional(element, name, maxLength) is { Length: > 0 } text ? text : throw new FrogPackageException($"{FileName}: \"{name}\" is required, a string.");

    private static string? Optional(JsonElement element, string name, int maxLength)
    {
        if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String)
            throw new FrogPackageException($"{FileName}: \"{name}\" is a string.");
        string text = value.GetString()!;
        if (text.Length > maxLength)
            throw new FrogPackageException($"{FileName}: \"{name}\" is longer than {maxLength} characters.");
        if (text.Any(character => char.IsControl(character) && character != '\n'))
            throw new FrogPackageException($"{FileName}: \"{name}\" holds a control character.");
        return text;
    }

    private static bool Bool(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False or JsonValueKind.Null => false,
            _ => throw new FrogPackageException($"{FileName}: \"{name}\" is true or false.")
        };

    private static long? Long(JsonElement element, string name) =>
        !element.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null ? null
        : value.TryGetInt64(out long number) ? number : throw new FrogPackageException($"{FileName}: \"{name}\" is a whole number.");
}

/// <summary>The checks on an extension's images and links.</summary>
public static class FrogExtensionImages
{
    /// <summary>Why the file is not an acceptable logo or banner (a PNG, or an SVG without scripts), or null.</summary>
    public static string? Refusal(string path)
    {
        if (!File.Exists(path))
            return "is missing.";
        long length = new FileInfo(path).Length;
        if (length > FrogExtensionManifest.MaxImageBytes)
            return $"is larger than {FrogExtensionManifest.MaxImageBytes >> 10} KiB.";
        byte[] bytes = File.ReadAllBytes(path);
        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            return bytes.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) ? null : "is not a PNG.";
        if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return "is not UTF-8 text.";
            }
            if (!text.Contains("<svg", StringComparison.Ordinal))
                return "is not an SVG.";
            // An image only: no script, event handler, external reference or embedded document.
            if (Regex.IsMatch(text, @"<\s*(script|foreignObject|iframe|object|embed)\b|\son[a-z]+\s*=|javascript:|(href|src)\s*=\s*[""']\s*(https?:|//|file:|data:text)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                return "holds a script, an event handler or an outside reference.";
            return null;
        }
        return "is neither a .svg nor a .png.";
    }

    /// <summary>Whether <paramref name="text"/> is an absolute https URL without credentials.</summary>
    public static bool IsSafeUrl(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 &&
        text.IndexOfAny([' ', '"', '\'', '<', '>', '\\', '\n']) < 0;
}
