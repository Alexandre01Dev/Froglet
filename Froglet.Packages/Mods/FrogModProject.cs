using Froglet.Diagnostics;
using Froglet.ProjectSystem;
using Froglet.Text;

namespace Froglet.Packages.Mods;

/// <summary>
/// The <c>mod</c> settings of a mod's own manifest: what <c>frog build --mod</c> needs besides the package's name,
/// version and authors. In <c>project.pad</c>, a block:
/// <code>
/// project my_mod {
///     version = "1.0.0"
///     mod {
///         game = ecole_ace            // the game
///         versions = "^1.4"           // the versions of its API the mod works with (default: any)
///         api = "game-api.json"       // the game's API description, which the game exports for mod authors
///         assets = "assets"           // the folder of data files shipped with the mod (default: 'assets', if any)
///     }
/// }
/// </code>
/// In a legacy <c>froglet.fletproj</c>, lines: <c>mod game ecole_ace ^1.4</c>, <c>mod api game-api.json</c>,
/// <c>mod assets assets</c> (and <c>mod versions ^1.4</c>). Each setting is said once.
/// </summary>
public sealed record FrogModProject(string? Game, string GameApi, string? ApiFile, string? AssetsFolder)
{
    public const string Keyword = "mod";

    public static FrogModProject None { get; } = new(null, "*", null, null);

    /// <summary>
    /// The <c>mod</c> settings of <paramref name="manifestText"/>: its block when the manifest is in the block format
    /// (the whole manifest is read, and its errors are returned too), else its <c>mod</c> lines.
    /// </summary>
    public static FrogModProject Parse(string manifestText, out IReadOnlyList<string> errors)
    {
        ArgumentNullException.ThrowIfNull(manifestText);
        if (FletManifestSyntax.IsBlock(manifestText))
        {
            FletProjectManifestResult result = FletProjectManifest.Parse(manifestText, FletProjectManifest.DefaultFileName,
                [new FrogModProjectDirective(check: true)]);
            errors = result.Diagnostics.Where(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.Message).ToArray();
            return result.Manifest?.TryGetDirective(Keyword, out FrogModProject? read) == true && read is not null ? read : None;
        }

        List<FletManifestDirective> directives = [];
        string[] lines = manifestText.ReplaceLineEndings("\n").Split('\n');
        int offset = 0;
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index];
            int comment = line.IndexOf('#');
            string content = (comment >= 0 ? line[..comment] : line).TrimEnd().TrimEnd(';');
            List<FletManifestToken> tokens = [];
            int position = 0;
            while (position < content.Length)
            {
                while (position < content.Length && content[position] is ' ' or '\t')
                    position++;
                int start = position;
                while (position < content.Length && content[position] is not (' ' or '\t'))
                    position++;
                if (position > start)
                    tokens.Add(new FletManifestToken(content[start..position], new TextSpan(offset + start, position - start)));
            }
            if (tokens.Count > 0 && tokens[0].Text == Keyword)
                directives.Add(new FletManifestDirective(Keyword, index + 1, tokens, new TextSpan(offset, content.Length)));
            offset += line.Length + 1;
        }
        List<FletProviderDiagnostic> diagnostics = [];
        FrogModProject project = FromDirectives(directives, FletProjectManifest.LegacyFileName, diagnostics);
        errors = diagnostics.Select(diagnostic => diagnostic.Message).ToArray();
        return project;
    }

    internal static FrogModProject FromDirectives(IReadOnlyList<FletManifestDirective> directives, string fileName,
        List<FletProviderDiagnostic> diagnostics)
    {
        string? game = null, api = null, assets = null, range = null;
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (FletManifestDirective directive in directives)
        {
            IReadOnlyList<FletManifestToken> words = directive.Arguments;
            string where = $"line {directive.Line} of {fileName}";
            void Error(string message, TextSpan? span = null) =>
                diagnostics.Add(new FletProviderDiagnostic(FrogModPolicy.LineCode, $"{where}: {message}", span ?? directive.Span));
            void CheckRange(string text, TextSpan span)
            {
                if (!FletVersionRange.TryParse(text, out _, out string? error))
                    Error($"'{text}' is not a version range: {error}", span);
            }

            string setting = words.Count > 0 ? words[0].Text : "";
            if (setting is "game" or "versions" or "api" or "assets" && !seen.Add(setting))
            {
                Error($"'mod {setting}' appears twice: one setting says it.", words[0].Span);
                continue;
            }
            switch (setting)
            {
                case "game" when words.Count >= 2:
                    game = words[1].Text;
                    if (!FletPackageMetadata.IsValidName(game))
                        Error($"'{game}' is not a game name (lowercase letters, digits, '_').", words[1].Span);
                    if (words.Count > 2)
                    {
                        if (!seen.Add("versions"))
                        {
                            Error("the API versions appear twice: 'mod game' and 'mod versions' both give them.", words[2].Span);
                            break;
                        }
                        range = string.Join(' ', words.Skip(2).Select(word => word.Text));
                        CheckRange(range, words[2].Span);
                    }
                    break;
                case "versions" when words.Count >= 2:
                    range = string.Join(' ', words.Skip(1).Select(word => word.Text));
                    CheckRange(range, words[1].Span);
                    break;
                case "api" when words.Count == 2:
                    api = words[1].Text;
                    break;
                case "assets" when words.Count == 2:
                    assets = words[1].Text;
                    break;
                default:
                    Error("'mod game <name> [api-range]', 'mod versions <api-range>', 'mod api <file>' or 'mod assets <folder>'.");
                    break;
            }
        }
        return new FrogModProject(game, range ?? "*", api, assets);
    }
}

/// <summary>
/// Lets a mod's manifest carry its <c>mod</c> block or lines when the compiler reads it. By default it only claims the
/// keyword: <c>frog build --mod</c> checks the settings with <see cref="FrogModProject.Parse"/> before compiling,
/// which uses it with <c>check</c> to read them.
/// </summary>
public sealed class FrogModProjectDirective(bool check = false) : IFletManifestDirectiveProvider
{
    public string Keyword => FrogModProject.Keyword;

    public FletManifestDirectiveResult Parse(FletManifestDirectiveContext context, IReadOnlyList<FletManifestDirective> directives)
    {
        if (!check)
            return new FletManifestDirectiveResult(null);
        List<FletProviderDiagnostic> diagnostics = [];
        FrogModProject project = FrogModProject.FromDirectives(directives, FletProjectManifest.DefaultFileName, diagnostics);
        return new FletManifestDirectiveResult(project, diagnostics);
    }
}
