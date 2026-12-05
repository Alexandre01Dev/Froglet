using Froglet.ProjectSystem;

namespace Froglet.Packages.Mods;

/// <summary>
/// The <c>mod</c> lines of a mod's own <c>froglet.fletproj</c>: what <c>frog build --mod</c> needs besides the
/// package's name, version and authors.
/// <code>
/// mod game ecole_ace ^1.4          # the game, and the versions of its API the mod works with
/// mod api game-api.json            # the game's API description, which the game exports for mod authors
/// mod assets assets                # the folder of data files shipped with the mod (default: 'assets', if any)
/// </code>
/// </summary>
public sealed record FrogModProject(string? Game, string GameApi, string? ApiFile, string? AssetsFolder)
{
    public static FrogModProject Parse(string manifestText, out IReadOnlyList<string> errors)
    {
        List<string> problems = [];
        string? game = null, api = null, assets = null;
        string range = "*";
        string[] lines = manifestText.ReplaceLineEndings("\n").Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index];
            int comment = line.IndexOf('#');
            string[] words = (comment >= 0 ? line[..comment] : line).TrimEnd().TrimEnd(';')
                .Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words[0] != "mod")
                continue;
            string where = $"line {index + 1} of {FletProjectManifest.DefaultFileName}";
            switch (words.Length > 1 ? words[1] : "")
            {
                case "game" when words.Length >= 3:
                    game = words[2];
                    if (!FletPackageMetadata.IsValidName(game))
                        problems.Add($"{where}: '{game}' is not a game name (lowercase letters, digits, '_').");
                    if (words.Length > 3)
                    {
                        range = string.Join(' ', words.Skip(3));
                        if (!FletVersionRange.TryParse(range, out _, out string? error))
                            problems.Add($"{where}: '{range}' is not a version range: {error}");
                    }
                    break;
                case "api" when words.Length == 3:
                    api = words[2];
                    break;
                case "assets" when words.Length == 3:
                    assets = words[2];
                    break;
                default:
                    problems.Add($"{where}: 'mod game <name> [api-range]', 'mod api <file>' or 'mod assets <folder>'.");
                    break;
            }
        }
        errors = problems;
        return new FrogModProject(game, range, api, assets);
    }
}

/// <summary>
/// Lets a mod's <c>froglet.fletproj</c> carry its <c>mod</c> lines when the compiler reads it; <c>frog build --mod</c>
/// checks them with <see cref="FrogModProject.Parse"/> before compiling, so this provider only claims the keyword.
/// </summary>
public sealed class FrogModProjectDirective : IFletManifestDirectiveProvider
{
    public string Keyword => "mod";

    public FletManifestDirectiveResult Parse(FletManifestDirectiveContext context, IReadOnlyList<FletManifestDirective> directives) =>
        new(null);
}
