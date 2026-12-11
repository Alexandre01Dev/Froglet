using System.Text.Json;
using Froglet.Packages;

namespace Froglet.CodeRun;

/// <summary>An example read from its source, or the reason it could not be: a broken example fails the check where it is.</summary>
public sealed record CodeRunExampleRead(string Origin, CodeRunExample? Example, string? Error);

/// <summary>
/// Reads examples from what a site or a package holds:
/// <list type="bullet">
/// <item>an <b>example folder</b>: its <c>.flet</c> files (<c>main.flet</c> runs), an optional <c>example.json</c>, an
/// optional <c>expected.txt</c> (the output) and <c>stdin.txt</c>;</item>
/// <item>a <b>manifest</b>, <c>coderun-examples.json</c>: <c>{"format": "coderun-examples/1", "examples": [{"id",
/// "files": {"main.flet": "…"}, …}]}</c>, the same fields as <c>example.json</c>;</item>
/// <item><b>Markdown</b>: <c>```froglet run</c> blocks and the <c>```output</c> block after each, with the fence's
/// words <c>expect=FLET1739</c>, <c>exit=1</c>, <c>caps=fs,env</c>, <c>budget=…</c>, <c>values=off</c>,
/// <c>norun</c>, <c>tiers=vm,il</c> (as <c>example.json</c>'s <c>tiers</c>; <c>vm</c> when absent); and for a command
/// example <c>frog=check,main.flet</c> (the command's words between commas) and
/// <c>file=tavern.dlg</c> (the block's file, <c>main.flet</c> by default).</item>
/// </list>
/// <c>example.json</c>: <c>id</c>, <c>expected</c>, <c>expectExit</c>, <c>expectCodes</c>, <c>caps</c>, <c>tiers</c>,
/// <c>stdin</c>, <c>values</c>, <c>run</c>, <c>reason</c>, <c>budget</c>, <c>packages</c>, <c>command</c>; every field
/// optional. With <c>command</c> (<c>"check main.flet"</c>, see <see cref="CodeRunCommands"/>), a folder's files are all
/// of them, in its subfolders too (a language's <c>.froglet/languages/…</c>), and it needs no <c>main.flet</c>.
/// </summary>
public static class CodeRunExampleReader
{
    public const string ExampleFile = "example.json";
    public const string ExpectedFile = "expected.txt";
    public const string StdinFile = "stdin.txt";
    public const string ManifestFile = "coderun-examples.json";
    public const string ManifestFormat = "coderun-examples/1";
    public const int MaxExamples = 20_000;
    private const int MaxJsonBytes = 8 * 1024 * 1024;
    private const int MaxIdLength = 200;

    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".frog", ".lily", "bin", "obj", "node_modules", "target",
    };

    /// <summary>
    /// Every example under <paramref name="path"/>: a folder is searched (example folders, manifests, Markdown pages),
    /// a file is read as what its name says. Ids are relative to <paramref name="path"/> (a folder) with '/'.
    /// </summary>
    public static IReadOnlyList<CodeRunExampleRead> Discover(string path)
    {
        List<CodeRunExampleRead> found = [];
        string full = Path.GetFullPath(path);
        if (File.Exists(full))
        {
            ReadFile(full, Path.GetDirectoryName(full)!, found);
            return found;
        }
        if (!Directory.Exists(full))
            return [new CodeRunExampleRead(path, null, "No such file or folder.")];
        Walk(full, full, found);
        return found;
    }

    private static void Walk(string root, string folder, List<CodeRunExampleRead> found)
    {
        if (found.Count >= MaxExamples)
            return;
        if (File.Exists(Path.Combine(folder, CodeRunLimits.EntryFileName)) || File.Exists(Path.Combine(folder, ExampleFile)))
        {
            found.Add(ReadFolder(folder, Id(root, folder)));
            return;
        }
        foreach (string file in Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal))
            ReadFile(file, root, found);
        foreach (string child in Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal))
        {
            if (!SkippedFolders.Contains(Path.GetFileName(child)) && (new DirectoryInfo(child).Attributes & FileAttributes.ReparsePoint) == 0)
                Walk(root, child, found);
        }
    }

    private static void ReadFile(string file, string root, List<CodeRunExampleRead> found)
    {
        string name = Path.GetFileName(file);
        if (name == ManifestFile)
            found.AddRange(ReadManifest(File.ReadAllText(file), Id(root, file)));
        else if (name.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            found.AddRange(ReadMarkdown(Id(root, file), File.ReadAllText(file)));
        else if (name is CodeRunLimits.EntryFileName or ExampleFile)
            found.Add(ReadFolder(Path.GetDirectoryName(file)!, Id(root, Path.GetDirectoryName(file)!)));
    }

    private static string Id(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
        return relative == "." ? Path.GetFileName(path) : relative;
    }

    /// <summary>One example folder; <paramref name="id"/> unless its <c>example.json</c> names another.</summary>
    public static CodeRunExampleRead ReadFolder(string folder, string id)
    {
        try
        {
            string jsonPath = Path.Combine(folder, ExampleFile);
            using JsonDocument? document = File.Exists(jsonPath) ? Parse(File.ReadAllText(jsonPath)) : null;
            bool command = document is { RootElement.ValueKind: JsonValueKind.Object } &&
                           document.RootElement.TryGetProperty("command", out JsonElement words) && words.ValueKind != JsonValueKind.Null;
            List<CodeRunFile> files = [];
            if (command)
            {
                if (CommandFiles(folder, folder, files) is { } problem)
                    return new CodeRunExampleRead(folder, null, problem);
            }
            else
            {
                foreach (string file in Directory.EnumerateFiles(folder, "*.flet").Order(StringComparer.Ordinal))
                {
                    if (files.Count >= CodeRunLimits.MaxFiles)
                        return new CodeRunExampleRead(folder, null, $"More than {CodeRunLimits.MaxFiles} .flet files.");
                    if (new FileInfo(file).Length > CodeRunLimits.MaxFileChars * 4L)
                        return new CodeRunExampleRead(folder, null, $"{Path.GetFileName(file)} is too large.");
                    files.Add(new CodeRunFile(Path.GetFileName(file), Normalize(File.ReadAllText(file))));
                }
            }
            string? expected = ReadOptional(Path.Combine(folder, ExpectedFile));
            string? stdin = ReadOptional(Path.Combine(folder, StdinFile));
            if (document is null)
            {
                return Checked(folder, new CodeRunExample
                {
                    Id = id, Origin = folder, Files = files, Stdin = stdin, Expect = new CodeRunExpectation(expected),
                });
            }
            return FromJson(document.RootElement, id, folder, files, expected, stdin);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new CodeRunExampleRead(folder, null, exception.Message);
        }
    }

    /// <summary>
    /// A command example's files: every file under <paramref name="folder"/> but the example's own three at its top, by
    /// their path from <paramref name="root"/> with '/'; folders frog keeps for itself (.git, bin, obj…) and links are
    /// skipped. The reason it cannot be read, or null.
    /// </summary>
    private static string? CommandFiles(string root, string folder, List<CodeRunFile> files)
    {
        foreach (string file in Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal))
        {
            string path = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (path is ExampleFile or ExpectedFile or StdinFile || (new FileInfo(file).Attributes & FileAttributes.ReparsePoint) != 0)
                continue;
            if (files.Count >= CodeRunCommands.MaxFiles)
                return $"A command example has at most {CodeRunCommands.MaxFiles} files.";
            if (new FileInfo(file).Length > CodeRunCommands.MaxTotalChars * 4L)
                return $"{path} is too large.";
            files.Add(new CodeRunFile(path, Normalize(File.ReadAllText(file))));
        }
        foreach (string child in Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal))
        {
            if (SkippedFolders.Contains(Path.GetFileName(child)) || (new DirectoryInfo(child).Attributes & FileAttributes.ReparsePoint) != 0)
                continue;
            if (CommandFiles(root, child, files) is { } problem)
                return problem;
        }
        return null;
    }

    /// <summary>The examples of a manifest; <paramref name="origin"/> names it in reports.</summary>
    public static IReadOnlyList<CodeRunExampleRead> ReadManifest(string json, string origin)
    {
        try
        {
            using JsonDocument document = Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out JsonElement format) ||
                format.ValueKind != JsonValueKind.String || format.GetString() != ManifestFormat)
                return [new CodeRunExampleRead(origin, null, $"Not a manifest of format {ManifestFormat}.")];
            if (!root.TryGetProperty("examples", out JsonElement examples) || examples.ValueKind != JsonValueKind.Array)
                return [new CodeRunExampleRead(origin, null, "The manifest has no \"examples\" array.")];
            List<CodeRunExampleRead> read = [];
            int index = 0;
            foreach (JsonElement item in examples.EnumerateArray())
            {
                string where = $"{origin}#{index++}";
                if (read.Count >= MaxExamples)
                    break;
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("files", out JsonElement filesElement) ||
                    filesElement.ValueKind != JsonValueKind.Object)
                {
                    read.Add(new CodeRunExampleRead(where, null, "An example needs a \"files\" object."));
                    continue;
                }
                List<CodeRunFile> files = [];
                string? bad = null;
                foreach (JsonProperty file in filesElement.EnumerateObject())
                {
                    if (file.Value.ValueKind != JsonValueKind.String)
                    {
                        bad = $"The file '{CodeRunValidation.Shown(file.Name)}' has no text.";
                        break;
                    }
                    files.Add(new CodeRunFile(file.Name, Normalize(file.Value.GetString()!)));
                }
                read.Add(bad is null ? FromJson(item, where, where, files, null, null) : new CodeRunExampleRead(where, null, bad));
            }
            return read;
        }
        catch (JsonException exception)
        {
            return [new CodeRunExampleRead(origin, null, exception.Message)];
        }
    }

    /// <summary>The <c>```froglet run</c> blocks of a Markdown page.</summary>
    public static IReadOnlyList<CodeRunExampleRead> ReadMarkdown(string page, string markdown)
    {
        List<CodeRunExampleRead> read = [];
        foreach (FrogRunnableExample block in FrogRunnableExamples.Extract(page, markdown))
        {
            string where = $"{page}:{block.Line}";
            List<string> codes = [];
            List<string> capabilities = [];
            int? exit = null;
            long budget = 0;
            bool values = true, run = true;
            string? error = null;
            List<string> command = [];
            List<string>? tiers = null;
            string? file = null;
            foreach (string word in block.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int equals = word.IndexOf('=');
                string key = equals < 0 ? word : word[..equals];
                string value = equals < 0 ? "" : word[(equals + 1)..];
                switch (key)
                {
                    case "run" or "surface":
                        break;
                    case "values":
                        values = value != "off";
                        break;
                    case "norun":
                        run = false;
                        break;
                    case "expect":
                        codes.AddRange(value.Split(',', StringSplitOptions.RemoveEmptyEntries));
                        break;
                    case "caps":
                        capabilities.AddRange(value.Split(',', StringSplitOptions.RemoveEmptyEntries));
                        break;
                    case "exit" when int.TryParse(value, out int parsed):
                        exit = parsed;
                        break;
                    case "budget" when long.TryParse(value, out long parsedBudget):
                        budget = parsedBudget;
                        break;
                    case "frog" when value.Length > 0:
                        command.AddRange(value.Split(','));
                        break;
                    case "tiers":
                        tiers = [.. value.Split(',', StringSplitOptions.RemoveEmptyEntries)];
                        break;
                    case "file" when value.Length > 0:
                        file = value;
                        break;
                    default:
                        error ??= $"Unknown word '{CodeRunValidation.Shown(word)}' on the fence.";
                        break;
                }
            }
            if (error is null && file is not null && command.Count == 0)
                error = "file= names the block's file of a command example (frog=…), and this block has no command.";
            if (error is not null)
            {
                read.Add(new CodeRunExampleRead(where, null, error));
                continue;
            }
            read.Add(Checked(where, new CodeRunExample
            {
                Id = where,
                Origin = where,
                Files = [new CodeRunFile(file ?? CodeRunLimits.EntryFileName, block.Code)],
                Capabilities = capabilities,
                Values = values,
                Run = run,
                Budget = budget,
                Command = command,
                Tiers = tiers ?? [CodeRunTiers.Vm],
                Expect = new CodeRunExpectation(block.ExpectedOutput, exit, codes),
            }));
        }
        return read;
    }

    private static CodeRunExampleRead FromJson(JsonElement json, string id, string origin, List<CodeRunFile> files, string? expected, string? stdin)
    {
        if (json.ValueKind != JsonValueKind.Object)
            return new CodeRunExampleRead(origin, null, "An example's description is a JSON object.");
        foreach (JsonProperty property in json.EnumerateObject())
        {
            if (property.Name is not ("id" or "files" or "expected" or "expectExit" or "expectCodes" or "caps" or "tiers" or "stdin" or
                "values" or "run" or "reason" or "budget" or "packages" or "command"))
                return new CodeRunExampleRead(origin, null, $"Unknown field \"{CodeRunValidation.Shown(property.Name)}\".");
        }
        try
        {
            if (json.TryGetProperty("command", out JsonElement given) && given.ValueKind != JsonValueKind.Null &&
                (given.ValueKind == JsonValueKind.String ? CodeRunCommands.Parse(given.GetString()!) : Strings(json, "command")).Count == 0)
                return new CodeRunExampleRead(origin, null, CodeRunCommands.Problem([]));
            return Checked(origin, new CodeRunExample
            {
                Id = String(json, "id") ?? id,
                Origin = origin,
                Files = files,
                Stdin = String(json, "stdin") ?? stdin,
                Capabilities = Strings(json, "caps"),
                Tiers = json.TryGetProperty("tiers", out _) ? Strings(json, "tiers") : [CodeRunTiers.Vm],
                Values = Bool(json, "values") ?? true,
                Run = Bool(json, "run") ?? true,
                Reason = String(json, "reason"),
                Budget = json.TryGetProperty("budget", out JsonElement budget) ? budget.GetInt64() : 0,
                Packages = Strings(json, "packages"),
                Command = json.TryGetProperty("command", out JsonElement command) && command.ValueKind == JsonValueKind.String
                    ? CodeRunCommands.Parse(command.GetString()!)
                    : Strings(json, "command"),
                Expect = new CodeRunExpectation(
                    String(json, "expected") is { } text ? Normalize(text) : expected,
                    json.TryGetProperty("expectExit", out JsonElement exit) ? exit.GetInt32() : null,
                    Strings(json, "expectCodes")),
            });
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return new CodeRunExampleRead(origin, null, "A field has the wrong type: " + exception.Message);
        }
    }

    /// <summary>The example, or what is wrong with it: its request, id, tiers, codes, exit and packages.</summary>
    private static CodeRunExampleRead Checked(string origin, CodeRunExample example)
    {
        string? problem = example.IsCommand ? CommandProblem(example) : CodeRunValidation.Problem(example.ToRequest());
        if (problem is null && (example.Id.Length is 0 or > MaxIdLength || example.Id.Any(character => char.IsControl(character))))
            problem = "The id is empty, too long or holds control characters.";
        if (problem is null && (example.Tiers.Count == 0 || example.Tiers.Any(tier => !CodeRunTiers.IsKnown(tier))))
            problem = "The tiers are vm, il and native.";
        if (problem is null && example.Expect.ExitCode is < 0 or > 255)
            problem = "The expected exit code is between 0 and 255.";
        if (problem is null && example.Expect.CodeList.Any(code => !IsDiagnosticCode(code)))
            problem = "An expected diagnostic code looks like FLET1739.";
        if (problem is null && example.Packages.Any(package => !IsPackageReference(package)))
            problem = "A package is written name@version.";
        return problem is null ? new CodeRunExampleRead(origin, example, null) : new CodeRunExampleRead(origin, null, problem);
    }

    /// <summary>
    /// A command example: its words and files (<see cref="CodeRunCommands"/>), its input; frog runs it as a reader would,
    /// so it takes no capability, package, budget or tier of a page's runner.
    /// </summary>
    private static string? CommandProblem(CodeRunExample example) =>
        CodeRunCommands.Problem(example.Command) ??
        CodeRunCommands.FilesProblem(example.Files) ??
        (example.Stdin is { Length: > CodeRunLimits.MaxStdinChars } ? $"The input holds more than {CodeRunLimits.MaxStdinChars / 1024} K characters." : null) ??
        (example.Capabilities.Count > 0 || example.Packages.Count > 0 || example.Budget != 0 || example.Tiers is not [CodeRunTiers.Vm]
            ? "A command example takes no caps, packages, budget or tiers: frog runs the command as a reader would."
            : null);

    /// <summary>Letters then digits: FLET1739, FLETPG04, FLETJS002.</summary>
    internal static bool IsDiagnosticCode(string code) =>
        code.Length is >= 5 and <= 16 && char.IsAsciiLetterUpper(code[0]) &&
        code.All(character => char.IsAsciiLetterUpper(character) || char.IsAsciiDigit(character)) && char.IsAsciiDigit(code[^1]);

    private static bool IsPackageReference(string reference)
    {
        int at = reference.LastIndexOf('@');
        return at > 0 && Froglet.ProjectSystem.FletPackageMetadata.IsValidName(reference[..at]) &&
               Froglet.ProjectSystem.FletPackageMetadata.TryParseVersion(reference[(at + 1)..], out _);
    }

    private static JsonDocument Parse(string json)
    {
        if (json.Length > MaxJsonBytes)
            throw new JsonException("The JSON is too large.");
        return JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
    }

    private static string? String(JsonElement json, string name) =>
        json.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null ? value.GetString() : null;

    private static bool? Bool(JsonElement json, string name) =>
        json.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null ? value.GetBoolean() : null;

    private static IReadOnlyList<string> Strings(JsonElement json, string name)
    {
        if (!json.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return [];
        if (value.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException($"\"{name}\" is a list of strings.");
        List<string> items = [];
        foreach (JsonElement item in value.EnumerateArray())
            items.Add(item.GetString() ?? throw new InvalidOperationException($"\"{name}\" is a list of strings."));
        return items;
    }

    private static string? ReadOptional(string path) => File.Exists(path) ? Normalize(File.ReadAllText(path)) : null;

    /// <summary>Line ends as a page has them: '\n'.</summary>
    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
