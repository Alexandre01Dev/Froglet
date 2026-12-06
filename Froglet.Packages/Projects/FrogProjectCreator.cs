using Froglet.Extensions;
using Froglet.ProjectSystem;

namespace Froglet.Packages.Projects;

/// <summary>
/// What a new project is made of, as the wizard, <c>frog new</c>'s flags and the project window ask for it. Every
/// answer has a default, so <c>frog new pond --yes</c> and an empty form make the same project.
/// </summary>
public sealed record FrogProjectSpec
{
    /// <summary>The package name, <c>owner.name</c> or a legacy single part (<see cref="FletPackageNaming"/>).</summary>
    public required string Name { get; init; }

    /// <summary>
    /// The name's last part (<c>weather</c> for <c>ada.weather</c>): the folder <c>frog new</c> makes, the library's
    /// file and the language's id. A package's files sit under its short name whatever its owner (Docs/PACKAGES.md).
    /// </summary>
    public string ShortName => FletPackageNaming.ShortName(Name);

    /// <summary>app, lib, game, site, pack or language (<see cref="FrogProjectSchema.Kinds"/>).</summary>
    public string Kind { get; init; } = "app";

    /// <summary>Where the code runs, the first one by default (<see cref="FrogProjectSchema.Targets"/>).</summary>
    public IReadOnlyList<string> Targets { get; init; } = ["vm"];

    /// <summary>Whether it gets an interface in .fletx with its MOSS styles.</summary>
    public bool Ui { get; init; }

    /// <summary>The capabilities nothing in the project may use (<c>forbid</c>).</summary>
    public IReadOnlyList<string> Forbid { get; init; } = [];

    /// <summary>An SPDX license id; MIT by default.</summary>
    public string? License { get; init; } = "MIT";

    /// <summary>One sentence; the kind's own by default.</summary>
    public string? Description { get; init; }

    /// <summary>The platforms it ships on; none means the machine it is built on.</summary>
    public IReadOnlyList<string> Platforms { get; init; } = [];

    /// <summary>Packages to add once the project exists (<c>frogengine.gpu</c>, <c>frogengine.gpu@^1.2.0</c>): added by <c>frog add</c>.</summary>
    public IReadOnlyList<string> Dependencies { get; init; } = [];

    /// <summary>For a language package: the file extension it serves (<c>.toy</c>); <c>.&lt;name&gt;</c> by default.</summary>
    public string? LanguageExtension { get; init; }

    /// <summary>The template the kind starts from (a language package and a site have their own).</summary>
    public FrogTemplateKind Template => Kind switch
    {
        "lib" => FrogTemplateKind.Lib,
        "game" => FrogTemplateKind.Game,
        "site" => FrogTemplateKind.Web,
        "pack" => FrogTemplateKind.Pack,
        "language" => FrogTemplateKind.Lib,
        _ => FrogTemplateKind.App
    };
}

/// <summary>
/// Makes the files of a new project from a <see cref="FrogProjectSpec"/>. The manifest starts as an empty project
/// block and every setting is written by <see cref="FrogProjectSettings.Apply"/>, the same writer <c>frog config</c>
/// and the window use afterwards: a new project's manifest is exactly what editing an empty one would give.
/// </summary>
public static class FrogProjectCreator
{
    /// <summary>The kinds as typed after <c>--kind</c>, <c>--template</c>'s names included.</summary>
    public static bool TryParseKind(string text, out string kind)
    {
        kind = text.Trim().ToLowerInvariant() switch
        {
            "app" or "application" => "app",
            "lib" or "library" => "lib",
            "game" => "game",
            "site" or "web" => "site",
            "pack" => "pack",
            "language" or "lang" => "language",
            _ => ""
        };
        return kind.Length > 0;
    }

    /// <summary>Why <paramref name="spec"/> cannot be made, or null. Each answer is checked as its setting is.</summary>
    public static string? Check(FrogProjectSpec spec)
    {
        if (FletPackageNaming.Refusal(spec.Name) is { } refusal)
            return refusal;
        if (!FrogProjectSchema.Kinds.Any(kind => kind.Value == spec.Kind))
            return $"'{spec.Kind}' is not a kind of project: " + string.Join(", ", FrogProjectSchema.Kinds.Select(kind => kind.Value)) + ".";
        if (spec.Targets.Count == 0)
            return "a project runs on at least one target: " + string.Join(", ", FrogProjectSchema.Targets.Select(target => target.Value)) + ".";
        if (spec.Kind == "language" && spec.LanguageExtension is { } extension && !IsExtension(extension))
            return $"'{extension}' is not a file extension: a dot, then letters and digits (.toy).";
        if (spec.Kind == "pack" && PackRefusal(spec) is { } packRefusal)
            return packRefusal;
        foreach (FrogProjectChange change in Changes(spec))
        {
            FrogProjectSetting setting = FrogProjectSchema.Find(change.Id)!;
            if (change.Value is { } value && FrogProjectSettings.Check(setting, value) is { } error)
                return error;
        }
        foreach (string dependency in spec.Dependencies)
        {
            int at = dependency.IndexOf('@');
            string name = at < 0 ? dependency : dependency[..at];
            if (!FletGitSource.LooksLikeGit(dependency) && !FletPackageMetadata.IsValidName(name))
                return $"'{dependency}' is not a package: owner.name (frogengine.gpu), or that and a range (frogengine.gpu@^1.2.0).";
        }
        return null;
    }

    /// <summary>
    /// Why a pack cannot be made as <paramref name="spec"/> asks (Docs/DESIGN-PACKS.md §1): it has no code, so nothing
    /// to run, show or ship per platform, and no <c>forbid</c> to impose on its users; its packages are named in full.
    /// </summary>
    private static string? PackRefusal(FrogProjectSpec spec)
    {
        if (spec.Ui)
            return "a pack has no code, so no window: give the window to a package the pack brings.";
        if (!(spec.Targets is ["vm"]) || spec.Platforms.Count > 0)
            return "a pack has no code, so no targets or platforms: its packages say where they run.";
        if (spec.Forbid.Count > 0)
            return "'forbid' is a project's choice for itself; a pack cannot make it for its users (bound what its packages use with its capabilities line).";
        foreach (string dependency in spec.Dependencies)
        {
            if (FletGitSource.LooksLikeGit(dependency))
                return $"'{dependency}': a pack brings published packages only, and a Git source is not one.";
            int at = dependency.IndexOf('@');
            string name = at < 0 ? dependency : dependency[..at];
            if (FletPackManifest.MemberRefusal(name, at < 0 ? "" : dependency[(at + 1)..]) is { } refusal)
                return $"'{dependency}': {refusal}";
        }
        return null;
    }

    /// <summary>The settings a new project's manifest is written with, in the order they are applied.</summary>
    public static IReadOnlyList<FrogProjectChange> Changes(FrogProjectSpec spec)
    {
        List<FrogProjectChange> changes =
        [
            FrogProjectChange.SetText("version", "0.1.0"),
            FrogProjectChange.SetText("froglet", FletLanguageVersion.Current.ToString(2)),
            FrogProjectChange.SetText("description", spec.Description is { Length: > 0 } description ? description : DescriptionOf(spec.Kind))
        ];
        if (spec.License is { Length: > 0 } license)
            changes.Add(FrogProjectChange.SetText("license", license));
        // A pack describes itself and lists its packages, nothing more (Docs/DESIGN-PACKS.md §1).
        if (spec.Kind == "pack")
            return changes;
        // Only what differs from the default is written: a manifest says what was chosen, not every default.
        if (!(spec.Targets is ["vm"]))
            changes.Add(FrogProjectChange.SetItems("targets", spec.Targets));
        if (spec.Platforms.Count > 0)
            changes.Add(FrogProjectChange.SetItems("platforms", spec.Platforms));
        if (spec.Template != FrogTemplateKind.Lib)
            changes.Add(FrogProjectChange.SetText("startup", "main.flet"));
        changes.Add(FrogProjectChange.SetItems("include", ["std"]));
        if (spec.Forbid.Count > 0)
            changes.Add(FrogProjectChange.SetItems("forbid", FletCapabilities.Normalize(spec.Forbid)));
        return changes;
    }

    /// <summary>The manifest of <paramref name="spec"/>: an empty block, then <see cref="Changes"/> applied.</summary>
    public static string Manifest(FrogProjectSpec spec)
    {
        // A pack's manifest holds none of a project's settings (no include, startup or targets): its own template.
        if (spec.Kind == "pack")
        {
            return FrogTemplates.PackManifest(spec.Name,
                spec.Description is { Length: > 0 } packDescription ? packDescription : DescriptionOf(spec.Kind), spec.License).Content;
        }
        string empty =
            $"// {FletProjectManifest.DefaultFileName}: the manifest of '{spec.Name}'. Edit it by hand or with frog config;\n" +
            $"// either way your comments stay.\nproject {spec.Name} {{\n}}\n";
        return FrogProjectSettings.Apply(empty, Changes(spec));
    }

    /// <summary>
    /// Every file of the new project, relative to its folder. A language package's own files (its analyzer and corpus)
    /// are not here: the CLI writes them with <c>frog new language</c>'s template.
    /// </summary>
    public static IReadOnlyList<FrogTemplateFile> Files(FrogProjectSpec spec)
    {
        if (Check(spec) is { } error)
            throw new FrogProjectException(error);
        List<FrogTemplateFile> files = [];
        FrogTemplateFile manifest = new(FletProjectManifest.DefaultFileName, Manifest(spec), "the manifest: name, version, settings");
        if (spec.Kind == "language")
        {
            files.Add(manifest);
            files.Add(new FrogTemplateFile("README.md", LanguageReadme(spec), "what the language package is and how to try it"));
            files.Add(new FrogTemplateFile(".gitignore", FrogTemplates.GitIgnoreText, "ignores .frog/ (installed packages)"));
            return files;
        }
        foreach (FrogTemplateFile file in FrogTemplates.Files(spec.Template, spec.Name))
            files.Add(file.Path == FletProjectManifest.DefaultFileName ? manifest : file);
        if (spec.Ui)
            files.AddRange(UiFiles(spec));
        return files;
    }

    /// <summary>The kind's description, as frog new writes it.</summary>
    public static string DescriptionOf(string kind) => kind switch
    {
        "lib" => "A Froglet library",
        "game" => "A Froglet game",
        "site" => "A web site in Froglet",
        "pack" => "A Froglet pack",
        "language" => "A language for editors, served by froglet-lsp",
        _ => "A Froglet program"
    };

    /// <summary>Whether <paramref name="extension"/> reads as a file extension: <c>.toy</c>.</summary>
    public static bool IsExtension(string extension) =>
        extension.Length is >= 2 and <= 16 && extension[0] == '.' && extension[1..].All(char.IsAsciiLetterOrDigit);

    /// <summary>An interface in .fletx and its look in MOSS: an application with no HTML or CSS file (Docs/froglet/fletx.md).</summary>
    private static IEnumerable<FrogTemplateFile> UiFiles(FrogProjectSpec spec)
    {
        yield return new FrogTemplateFile("ui/app.fletx",
            $$$"""
            // The interface of '{{{spec.Name}}}': components in Froglet with markup, no HTML or CSS file.
            // Natively: frog build --lib ui/app.fletx --shared, then open it in FrogLight.
            // In a browser: frog build --target web ui -o out.
            include std.dom;
            include "app.moss" as s;

            export fun App(): Node {
                state clicks = 0;
                return <main class={s.page}>
                    <h1 class={s.title}>{{{spec.Name}}}</h1>
                    <button class={s.button(primary: true)} onClick={fun(e: Event) { clicks += 1; }}>Hop</button>
                    <p>The frog hopped {clicks} times.</p>
                </main>;
            }

            """.ReplaceLineEndings("\n"),
            "the interface: an App component with one state");
        yield return new FrogTemplateFile("ui/app.moss",
            """
            // The look of the interface, in typed MOSS: app.fletx reads each style as a value (s.page, s.button(...)).
            tokens {
                color.text: #1b2130
                color.accent: #2f9e44
                color.panel: #f6fbf4
            }

            style page {
                display: flex
                direction: column
                gap: 12px
                padding: 24px
                background: color.panel
                color: color.text
            }

            style title {
                font-size: 22px
                font-weight: 600
            }

            style button {
                padding: 6px 14px
                radius: 6px
                variant primary {
                    background: color.accent
                    color: #ffffff
                }
            }

            """.ReplaceLineEndings("\n"),
            "its look, in MOSS styles");
    }

    private static string LanguageReadme(FrogProjectSpec spec) =>
        $"""
        # {spec.Name}

        A language package: `.froglet/languages/{spec.ShortName}/` describes a language (its words, comments, strings and
        rules) for editors. froglet-lsp serves it in every editor as soon as this folder is opened, with no extension
        to install.

        - `language.json`: the manifest of the language (its id and file extensions).
        - The analyzer: fill in its `lexical` rules to colour the language and complete its words.
        - The corpus: examples and what the analyzer must say about them.

        Change the project's settings with `frog config`; add another language with `frog new language <id>`.

        """.ReplaceLineEndings("\n");
}
