using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.ProjectSystem;

namespace Froglet.LanguageServer.Mcp.Skills;

/// <summary>How <c>frog ai skills</c> runs.</summary>
public sealed class AgentSkillsOptions
{
    /// <summary>The project folder (the one holding project.pad, or any folder).</summary>
    public required string ProjectDirectory { get; init; }

    /// <summary>The command a client runs to start the MCP server, such as <c>frog</c>.</summary>
    public required string ServerCommand { get; init; }

    /// <summary>Its arguments, such as <c>["mcp"]</c>.</summary>
    public required IReadOnlyList<string> ServerArguments { get; init; }

    /// <summary>The frog commands this frog has, so the skill names only commands that exist.</summary>
    public required IReadOnlyCollection<string> CliCommands { get; init; }

    /// <summary>Replace a <c>froglet</c> entry of .mcp.json that differs from what frog writes.</summary>
    public bool Force { get; init; }
}

/// <summary>What happened to one written file.</summary>
public enum AgentFileStatus
{
    Created,
    Updated,
    Unchanged,

    /// <summary>Left as it was: edited by hand, or unreadable (see the note).</summary>
    Kept,
}

public sealed record AgentFileReport(
    string Path,
    AgentFileStatus Status,
    IReadOnlyList<string> Regenerated,
    IReadOnlyList<string> KeptByHand,
    IReadOnlyList<string> Added,
    string? Note);

public sealed record AgentSkillsReport(ProjectFacts Project, AgentFileReport Skill, AgentFileReport McpConfiguration);

/// <summary>
/// <c>frog ai skills</c>: writes <c>.agents/skills/froglet/SKILL.md</c> — how to write Froglet in this project — and
/// a <c>.mcp.json</c> that registers the Froglet MCP server. Running it again regenerates what frog wrote and keeps
/// everything a person edited; with nothing changed it writes nothing.
/// </summary>
public static class AgentSkills
{
    public const string SkillRelativePath = ".agents/skills/froglet/SKILL.md";
    public const string McpConfigurationFileName = ".mcp.json";
    public const string ServerName = "froglet";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AgentSkillsReport Write(AgentSkillsOptions options)
    {
        ProjectFacts facts = ProjectFacts.Read(options.ProjectDirectory);
        AgentFileReport skill = WriteSkill(facts, options);
        AgentFileReport mcp = WriteMcpConfiguration(facts.Directory, options);
        return new AgentSkillsReport(facts, skill, mcp);
    }

    // ───────────────────────────── SKILL.md ─────────────────────────────

    private static AgentFileReport WriteSkill(ProjectFacts facts, AgentSkillsOptions options)
    {
        string path = Path.Combine(facts.Directory, SkillRelativePath.Replace('/', Path.DirectorySeparatorChar));
        string frontMatter = FrontMatter(facts);
        IReadOnlyList<SkillSection> sections = Sections(facts, options);

        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WriteText(path, SkillFile.Render(frontMatter, Header, sections));
            return new AgentFileReport(path, AgentFileStatus.Created, sections.Select(section => section.Id).ToArray(), [], [], null);
        }

        string existing = File.ReadAllText(path);
        SkillMerge merge = SkillFile.Merge(existing, frontMatter, Header, sections);
        if (merge.Text == SkillFile.Normalize(existing))
            return new AgentFileReport(path, AgentFileStatus.Unchanged, merge.Regenerated, merge.KeptByHand, merge.Added, null);
        WriteText(path, merge.Text);
        return new AgentFileReport(path, AgentFileStatus.Updated, merge.Regenerated, merge.KeptByHand, merge.Added, null);
    }

    private const string Header =
        "written by `frog ai skills`. Each frog:begin/frog:end section is regenerated while it is unchanged; " +
        "edit one and frog keeps your version. Text outside the sections is yours. Empty a section, keeping " +
        "its markers, to drop it";

    private static string FrontMatter(ProjectFacts facts) =>
        "---\n" +
        "name: froglet\n" +
        $"description: How to write, check and test Froglet (.flet) code in {Yaml(facts.Name)} — the language " +
        "essentials, this project's edition and rules, its installed modules, and the frog tools that check, " +
        $"explain and test code. Use it whenever you read, write or fix .flet files or {FletProjectManifest.DefaultFileName}.\n" +
        "---\n";

    /// <summary>A project name inside a YAML plain scalar: only the characters that cannot break it.</summary>
    private static string Yaml(string text) =>
        new(text.Where(character => char.IsLetterOrDigit(character) || character is '-' or '_' or '.' or ' ').ToArray());

    public static IReadOnlyList<SkillSection> Sections(ProjectFacts facts, AgentSkillsOptions options) =>
    [
        new("language", Language),
        new("project", Project(facts)),
        new("modules", Modules(facts)),
        new("workflow", Workflow(facts, options)),
    ];

    /// <summary>
    /// The language essentials. Every <c>froglet</c> block is a complete program, compiled and run by the test
    /// suite (AgentSkillsTests), so the skill never teaches syntax the compiler refuses.
    /// </summary>
    public const string Language = $$"""
        # Froglet

        Froglet is FrogEngine's language: Java/Haxe-shaped syntax, gradual typing (annotations are checked
        statically when the types are known, and at run time where a dynamic value crosses them), no garbage
        collector pauses. Source files end in `.flet`; a project is the folder holding `{{FletProjectManifest.DefaultFileName}}`.
        Statements end at the end of the line (a `;` is allowed). Comments are `//`. The standard library
        (`print`, `str`, string and collection members) is available everywhere.

        ```froglet
        var count = 0                // mutable; the type (Int) is inferred
        const limit = 10             // bound once
        Int total = 3                // type first…
        var label: String = "score"  // …or name first
        String? nickname = null      // T? may be null; T may not

        fun add(a: Int, b: Int): Int {
            return a + b
        }

        count = add(total, limit)
        print(label, count, add(a: 1, b: 2))
        print("interpolated: ${count}")
        ```

        Collections, loops and conditions:

        ```froglet
        List<Int> numbers = [1, 2, 3]
        numbers.add(4)
        Map<String, Int> ages = {"Ada": 36, "Alan": 41}
        ages["Grace"] = 85

        for (n in numbers) {
            if (n % 2 == 0) {
                print(n, "is even")
            } else {
                print(n, "is odd")
            }
        }
        for (index in 0..numbers.length) {   // 0, 1, …, length - 1
            print(index, numbers[index])
        }
        var i = 0
        while (i < 3) {
            i = i + 1
        }
        print(numbers[-1], ages["Grace"], i)
        ```

        Classes, records, enums and `match`:

        ```froglet
        class Counter {
            var value: Int = 0

            init(start: Int) {
                this.value = start
            }

            fun add(amount: Int): Int {
                this.value = this.value + amount
                return this.value
            }
        }

        record Point { x: Int, y: Int }

        enum Shape { Circle(Float), Square(Float) }

        fun area(shape: Shape): Float {
            return match (shape) {
                Circle(r) => 3.14 * r * r,
                Square(side) => side * side
            }
        }

        Counter counter = Counter(1)
        counter.add(2)
        Point origin = Point(x: 0, y: 0)
        Point moved = origin with { x: 5 }
        print(counter.value, moved.x, area(Shape.Square(2.0)))
        ```

        Errors: `throw` and `try`/`catch` for failures, `Result<T, E>` with `Ok`/`Err` and `?` for expected ones:

        ```froglet
        fun parsePositive(n: Int): Result<Int, String> {
            if (n < 0) {
                return Err("negative")
            }
            return Ok(n)
        }

        fun doubled(n: Int): Result<Int, String> {
            Int value = parsePositive(n)?   // returns the Err early
            return Ok(value * 2)
        }

        match (doubled(-1)) {
            Ok(value) => { print("got", value) },
            Err(reason) => { print("refused:", reason) }
        }

        try {
            throw Error("EMPTY", "nothing to read")
        } catch (error: Error) {
            print(error.code, error.message)
        }
        ```

        Modules: declarations are private to their file unless exported. `import game.math.isOdd` reads
        `game/math.flet` next to the entry file; `include game.math as math` brings every export under `math.`:

        ```text
        // game/math.flet
        export fun isOdd(value: Int): Bool {
            return value % 2 != 0
        }

        // main.flet
        import game.math.isOdd
        print(isOdd(3))
        ```

        Rules that trip people up: a match over an enum must cover every variant (or end with `_ =>`); a
        `const` cannot be reassigned; record fields are immutable (`with { … }` makes an updated copy); a
        variable declared twice in one scope is an error; `+` takes two numbers or two strings, so turn a
        number into text with `str(n)` or `"${n}"`; a `Float` never converts to an `Int` implicitly. There is
        no `len` or math function in the standard library: use `.length`, and write small helpers.
        """;

    private static string Project(ProjectFacts facts)
    {
        StringBuilder text = new();
        text.Append("## This project\n\n");
        if (facts.ManifestPath is null)
        {
            text.Append($"No `{FletProjectManifest.DefaultFileName}` here: every `.flet` file is a loose file that sees the standard library. ")
                .Append("`frog init` turns the folder into a project.\n");
        }
        else
        {
            FletProjectManifest? manifest = facts.Manifest;
            text.Append($"- Manifest: `{Path.GetRelativePath(facts.Directory, facts.ManifestPath)}`")
                .Append(manifest?.Package.Name is { } name ? $" (package `{name}`" +
                    (manifest.Package.Version is { } version ? $" {version}" : "") + ")" : "")
                .Append('\n');
            if (facts.ManifestProblem is not null)
                text.Append($"- The manifest has problems the compiler will report: {facts.ManifestProblem}\n");
            if (manifest is not null)
            {
                text.Append(manifest.Edition == FletEdition.Strict
                    ? "- Edition: **strict** (`edition strict`): on top of the gradual rules, the condition of an `if` " +
                      "expression must be a `Bool`. The broader strict rule set is not implemented yet.\n"
                    : "- Edition: **gradual** (the default): type annotations are optional, checked where the types are known.\n");
                if (manifest.Startup is { } startup)
                {
                    text.Append($"- Startup: `{startup.FilePath}`" + startup.Kind switch
                    {
                        FletProjectStartupKind.Function => $", function `{startup.Target}`",
                        FletProjectStartupKind.Event => $", event `{startup.Target}`",
                        _ => "",
                    } + " — what `frog run` starts.\n");
                }
                if (manifest.AutoIncludes.Count > 0)
                {
                    text.Append("- Auto-included in every file: ")
                        .Append(string.Join(", ", manifest.AutoIncludes.Select(module => $"`{module}`"))).Append('\n');
                }
                if (manifest.AuthorizedFeatures.Count > 0)
                {
                    text.Append("- Language features authorized: ")
                        .Append(string.Join(", ", manifest.AuthorizedFeatures.Select(feature => $"`{feature.Name}`")))
                        .Append('\n');
                }
                if (manifest.Dependencies.Count > 0)
                {
                    text.Append("- Dependencies: ")
                        .Append(string.Join(", ", manifest.Dependencies.Select(dependency => $"`{dependency.Name}` {dependency.Range}")))
                        .Append(" — `frog install` installs them into `.frog/packages/`.\n");
                }
                if (manifest.NativeLibraries.Count > 0)
                {
                    text.Append("- Native libraries `extern` functions may load: ")
                        .Append(string.Join(", ", manifest.NativeLibraries.Distinct().Select(library => $"`{library}`")))
                        .Append('\n');
                }
            }
        }
        text.Append($"- Source files: {facts.SourceFileCount} `.flet`, {facts.TestFileCount} of them tests (`*_test.flet`).\n");

        text.Append("\n### Rules the compiler enforces here\n\n");
        text.Append("- Every diagnostic has a stable code (`FLET1202`); errors stop compilation, warnings do not.\n");
        text.Append("- `@allow(CODE, reason: \"…\")` before a declaration silences an *analyzer* diagnostic with that code, " +
                    "never a compiler error; an `@allow` that silences nothing is itself reported.\n");
        text.Append($"- No analyzer rule is configured in `{FletProjectManifest.DefaultFileName}`: the project's profile lines (`var_style`, " +
                    "`prefer_const`, naming…) are not part of the language yet, so the compiler's own rules are the rules.\n");
        return text.ToString();
    }

    private static string Modules(ProjectFacts facts)
    {
        StringBuilder text = new();
        text.Append("## Modules\n\n");
        text.Append("- `std`, everywhere: `print`, `str`; String members (`length`, `toUpper`, `toLower`, `trim`, " +
                    "`substring`, `indexOf`, `contains`, `startsWith`, `endsWith`, `replace`); `List`, `Map`, `Set`, " +
                    "`Deque`, `PriorityQueue` with their members; `Result`, `Error`. Ask `frog_hover` for any member's " +
                    "signature.\n");

        if (facts.Packages.Count > 0)
        {
            text.Append("\nInstalled packages (`.frog/packages/`, from `frog.lock`); import them by their name:\n\n");
            foreach (PackageFacts package in facts.Packages)
            {
                text.Append($"- `{package.Name}` {package.Version}\n");
                foreach (ModuleFacts module in package.Modules)
                    text.Append($"  - `{module.Name}`{Names(module)}\n");
            }
        }
        else if (facts.PackagesProblem is not null)
        {
            text.Append($"\nThe installed packages cannot be read: {facts.PackagesProblem}\n");
        }

        if (facts.Interfaces.Count > 0)
        {
            text.Append("\nNative modules declared by interface files (`.fleti`):\n\n");
            foreach (ModuleFacts module in facts.Interfaces)
                text.Append($"- `{module.Name}` (`{module.Origin}`){Names(module)}\n");
        }
        else
        {
            text.Append("- No native module interface (`.fleti`) applies to this project.\n");
        }
        return text.ToString();
    }

    private static string Names(ModuleFacts module)
    {
        List<string> parts = [];
        if (module.Types.Count > 0)
            parts.Add("types " + List(module.Types, 12));
        if (module.Functions.Count > 0)
            parts.Add("functions " + List(module.Functions, 12));
        return parts.Count == 0 ? "" : " — " + string.Join("; ", parts);

        static string List(IReadOnlyList<string> names, int limit) =>
            string.Join(", ", names.Take(limit).Select(name => $"`{name}`")) +
            (names.Count > limit ? $" and {names.Count - limit} more" : "");
    }

    private static string Workflow(ProjectFacts facts, AgentSkillsOptions options)
    {
        bool cliCheck = options.CliCommands.Contains("check");
        bool cliTest = options.CliCommands.Contains("test");
        bool cliExplain = options.CliCommands.Contains("explain");
        StringBuilder text = new();
        text.Append("## Check, explain, test\n\n");
        text.Append($"The `{ServerName}` MCP server (`frog mcp`, registered in `.mcp.json`) answers with the language " +
                    "server's engine — the compiler the editors and frog use:\n\n");
        text.Append("1. After every edit of a `.flet` file, call `frog_check` on it (or on the project folder) and fix every " +
                    "error before moving on. `ok: true` means it compiles.\n");
        text.Append("2. For a code you do not know, call `frog_explain` (cause, fix, a failing and a fixed program).\n");
        text.Append("3. `frog_fix` previews the mechanical fixes as a diff; it writes them only with `apply: true`.\n");
        text.Append("4. To learn how something behaves, run a small program with `frog_verify_snippet` instead of guessing.\n");
        text.Append("5. Run the tests with `frog_test`. Navigate with `frog_definition`, `frog_references`, `frog_hover`.\n");
        text.Append("\nPositions are 1-based lines and columns.\n");

        text.Append("\nFrom a terminal:\n\n");
        text.Append("- `frog run` runs the project (`frog run file.flet` one file; `--max-instructions N` caps a run).\n");
        if (cliCheck)
            text.Append("- `frog check` reports the diagnostics of the project.\n");
        if (cliTest)
            text.Append("- `frog test` runs the tests.\n");
        if (cliExplain)
            text.Append("- `frog explain CODE` explains a diagnostic.\n");
        if (facts.Manifest?.Dependencies.Count > 0)
            text.Append($"- `frog install` installs the dependencies after `{FletProjectManifest.DefaultFileName}` or `frog.lock` changes.\n");
        text.Append("- `frog ai skills` regenerates this file and `.mcp.json`.\n");

        text.Append("\nTests: files named `*_test.flet`; each top-level function `test`, `testSomething` or `test_something` " +
                    "without parameters is a test, run on a fresh VM after the file's top-level code. A test fails by " +
                    "raising an error, so check with `if (…) { throw Error(\"CODE\", \"what went wrong\") }` (the standard " +
                    "library has no `assert` yet).\n");
        return text.ToString();
    }

    // ───────────────────────────── .mcp.json ─────────────────────────────

    /// <summary>The <c>mcpServers.froglet</c> entry frog writes.</summary>
    public static JsonObject ServerEntry(AgentSkillsOptions options) => new()
    {
        ["type"] = "stdio",
        ["command"] = options.ServerCommand,
        ["args"] = new JsonArray(options.ServerArguments.Select(argument => (JsonNode)JsonValue.Create(argument)).ToArray()),
    };

    private static AgentFileReport WriteMcpConfiguration(string directory, AgentSkillsOptions options)
    {
        string path = Path.Combine(directory, McpConfigurationFileName);
        JsonObject entry = ServerEntry(options);

        if (!File.Exists(path))
        {
            JsonObject document = new() { ["mcpServers"] = new JsonObject { [ServerName] = entry } };
            WriteText(path, document.ToJsonString(JsonOptions) + "\n");
            return new AgentFileReport(path, AgentFileStatus.Created, [ServerName], [], [], null);
        }

        string existing = File.ReadAllText(path);
        JsonObject root;
        try
        {
            root = JsonNode.Parse(existing, documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            }) as JsonObject ?? throw new JsonException("the document is not a JSON object");
        }
        catch (JsonException exception)
        {
            return new AgentFileReport(path, AgentFileStatus.Kept, [], [], [],
                $"{McpConfigurationFileName} is not valid JSON ({exception.Message}); it was left untouched.");
        }

        if (root["mcpServers"] is not JsonObject servers)
        {
            if (root.ContainsKey("mcpServers"))
            {
                return new AgentFileReport(path, AgentFileStatus.Kept, [], [], [],
                    "'mcpServers' is not an object; the file was left untouched.");
            }
            root["mcpServers"] = servers = new JsonObject();
        }

        if (servers[ServerName] is JsonNode current)
        {
            if (JsonNode.DeepEquals(current, entry))
                return new AgentFileReport(path, AgentFileStatus.Unchanged, [], [], [], null);
            if (!options.Force)
            {
                return new AgentFileReport(path, AgentFileStatus.Kept, [], [ServerName], [],
                    $"mcpServers.{ServerName} differs from what frog writes (edited by hand?) and was kept; " +
                    "run frog ai skills --force to replace it.");
            }
            servers[ServerName] = entry;
            WriteText(path, root.ToJsonString(JsonOptions) + "\n");
            return new AgentFileReport(path, AgentFileStatus.Updated, [ServerName], [], [], null);
        }

        servers[ServerName] = entry;
        WriteText(path, root.ToJsonString(JsonOptions) + "\n");
        return new AgentFileReport(path, AgentFileStatus.Updated, [], [], [ServerName], null);
    }

    private static void WriteText(string path, string text) =>
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
}
