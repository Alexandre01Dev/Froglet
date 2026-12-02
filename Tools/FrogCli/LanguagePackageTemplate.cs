using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Froglet.Cli;

/// <summary>One file of a new language package, relative to its folder.</summary>
internal sealed record LanguagePackageFile(string Path, string Content, string Description);

/// <summary>
/// The files of <c>frog new language</c>. A manifest cannot bring code (the server runs only its own analyzers), so
/// "an empty analyzer" is the declarative one with no rules yet: the package is valid and served as created.
/// </summary>
internal static partial class LanguagePackageTemplate
{
    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*\\z")]
    private static partial Regex IdPattern();

    [GeneratedRegex("^\\.[A-Za-z0-9][A-Za-z0-9_-]*\\z")]
    private static partial Regex ExtensionPattern();

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static IReadOnlyList<LanguagePackageFile> Files(string id, string extension)
    {
        if (!IdPattern().IsMatch(id))
        {
            throw new ArgumentException(
                $"'{id}' is not a language id: lower-case letters and digits, words joined by '-' (toy, my-dsl).");
        }
        if (!ExtensionPattern().IsMatch(extension))
            throw new ArgumentException($"'{extension}' is not a file extension: a dot then letters or digits (.toy).");
        if (id.StartsWith("froglet", StringComparison.Ordinal) || id is "moss" or "fletx")
            throw new ArgumentException($"'{id}' belongs to the shipped languages; a package cannot replace them.");

        string displayName = string.Join(' ', id.Split('-').Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        string example = "example" + extension;

        JsonObject manifest = new()
        {
            ["schemaVersion"] = 1,
            ["id"] = id,
            ["kind"] = "language",
            ["displayName"] = displayName,
            ["description"] = $"{displayName}: describe the language here.",
            ["match"] = new JsonObject { ["extensions"] = new JsonArray(extension) },
            ["comments"] = new JsonObject { ["line"] = "//" },
            ["brackets"] = new JsonArray(new JsonArray("{", "}"), new JsonArray("(", ")"), new JsonArray("[", "]")),
            ["analyzer"] = "declarative",
            ["semanticTokenTypes"] = new JsonArray(),
            ["lexical"] = new JsonObject
            {
                ["keywords"] = new JsonArray(),
                ["types"] = new JsonArray(),
                ["constants"] = new JsonArray(),
                ["lineComment"] = "//",
                ["strings"] = new JsonArray("\""),
            },
        };
        JsonObject expectations = new()
        {
            ["description"] = $"What each file of this corpus is and the diagnostic codes froglet-lsp gives it.",
            ["files"] = new JsonObject
            {
                [example] = new JsonObject
                {
                    ["editorLanguage"] = id,
                    ["language"] = id,
                    ["options"] = new JsonObject(),
                    ["diagnostics"] = new JsonArray(),
                },
            },
        };

        return
        [
            new("language.json", manifest.ToJsonString(Indented) + "\n", "the manifest: which files, which analyzer"),
            new(Path.Combine("corpus", example), $"// An example of {displayName}.\n", "an example file"),
            new(Path.Combine("corpus", "expect.json"), expectations.ToJsonString(Indented) + "\n",
                "what the example is and its diagnostics"),
        ];
    }
}
