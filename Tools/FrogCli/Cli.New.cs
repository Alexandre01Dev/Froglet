using System.Text;
using Froglet.Packages;
using Froglet.Packages.Projects;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── new / init ─────────────────────────────

    /// <summary>
    /// <c>frog new &lt;name&gt; [--template app|lib|game|web|pack]</c>: a new folder holding a project that runs
    /// with <c>frog run</c> and passes <c>frog test</c> as created, or a pack, which has no code to run.
    /// </summary>
    private async Task<int> New()
    {
        // frog new --catalog --json: the project browser's catalog (core types, examples, extensions, detected IDEs).
        if (_args.Flag("catalog"))
        {
            _out.Line(FrogProjectCatalog.ToJson(FrogIdeDetectorService.DetectAll()));
            return 0;
        }
        if (_args.Value("open") is not null && _args.Flag("no-open"))
            throw new CliUsageException("--open and --no-open disagree: pick one.");
        if (_args.Value("open") is { } requestedIde)
            _ = RequireIde(requestedIde);
        // frog new language <id>: a language package, not a project (Cli.NewLanguage.cs). A project named
        // "language" is still frog new ./language.
        if (_args.Positionals is ["language", _, ..])
            return NewLanguage();
        if (_args.Positionals.Count > 1)
            throw new CliUsageException($"one project at a time: frog new {_args.Positionals[0]}");
        string? given = _args.Positionals.FirstOrDefault();
        // frog new --gui: the same questions in the project window, which then runs frog new --from-json.
        if (_args.Flag("gui"))
        {
            if (_args.Flag("from-json") || _args.Flag("wizard"))
                throw new CliUsageException("--gui opens the project window: it takes neither --wizard nor --from-json.");
            return await ProjectWindow("new");
        }
        // frog new [folder] --from-json: the project window's form, as JSON on the standard input.
        if (_args.Flag("from-json"))
        {
            FrogProjectSpec form = FrogProjectJson.ReadSpec(await ReadBoundedStdin(FrogProjectJson.MaxChangesBytes));
            // The window's form is a page's text: where the project goes is the folder frog was started in (the launcher's),
            // or --base-dir (which the host sets from a folder the user picked), never its "location"; it cannot confirm a
            // generator for the user ("trustGenerator") or bring a Git source. A script that owns its input says --trusted-form.
            string baseDir;
            if (_args.Flag("trusted-form"))
            {
                baseDir = form.Location is { Length: > 0 } location ? Path.GetFullPath(location) : Environment.CurrentDirectory;
            }
            else
            {
                if (form.Dependencies.FirstOrDefault(FletGitSource.LooksLikeGit) is { } git)
                    throw new CliUsageException($"'{git}': a project made from the window's form takes registry packages only (a script that owns its input passes --trusted-form).");
                form = form with { Location = null, TrustGenerator = false };
                baseDir = _args.Value("base-dir") is { Length: > 0 } picked ? Path.GetFullPath(picked) : Environment.CurrentDirectory;
            }
            string folder = given ?? form.ShortName;
            string target = Path.GetFullPath(Path.Combine(baseDir, folder));
            CheckNewFolder(target, folder);
            return await CreateProject(form, target, folder);
        }
        if (given is null && !WantsWizard)
        {
            throw new CliUsageException("give the project a name: frog new ada.hello  (or frog new ada.hello --kind game), " +
                                        "or run frog new in a terminal to answer a few questions.");
        }

        FrogProjectSpec? spec;
        if (WantsWizard)
        {
            spec = RunWizard(given is null ? null : NameOfFolder(given));
            if (spec is null)
            {
                _out.Line("Nothing created.");
                return 0;
            }
        }
        else
        {
            spec = SpecFromFlags(NameOfFolder(given!));
        }

        string requested = given is null ? spec.ShortName : FolderOf(given);
        string directory = Path.GetFullPath(requested);
        CheckNewFolder(directory, requested);
        return await CreateProject(spec, directory, requested);
    }

    /// <summary>Refuses a folder that is a file or already holds something.</summary>
    private void CheckNewFolder(string directory, string requested)
    {
        if (File.Exists(directory))
            throw new FrogPackageException($"'{DisplayPath(directory)}' is a file, not a folder.", "Pick another name.");
        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
        {
            throw new FrogPackageException($"The folder '{DisplayPath(directory)}' already exists and is not empty.",
                FletProjectManifest.ExistsIn(directory)
                    ? $"It already holds a Froglet project: cd {requested} && frog run"
                    : $"Pick another name, or turn that folder into a project: cd {requested} && frog init");
        }
    }

    /// <summary>
    /// The package name <c>frog new</c>'s word gives: <c>owner.name</c> as written (<c>frog new ada.weather</c>),
    /// otherwise the folder's name made valid (<c>frog new "My Game"</c> → my_game).
    /// </summary>
    private static string NameOfFolder(string folder) =>
        FletPackageNaming.IsQualified(folder)
            ? folder
            : PackageNameFrom(Path.GetFileName(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar)));

    /// <summary>
    /// The folder <c>frog new</c>'s word makes: the last part of <c>owner.name</c> (<c>ada.weather</c> → weather, as a
    /// package's files sit under its short name), otherwise the word itself.
    /// </summary>
    private static string FolderOf(string given) =>
        FletPackageNaming.IsQualified(given) ? FletPackageNaming.ShortName(given) : given;

    /// <summary>
    /// <c>frog init [folder] [--template …]</c>: makes a project of an existing folder. A folder that already
    /// holds Froglet code only gains a manifest and a .gitignore; an empty one gets the whole template.
    /// </summary>
    private int Init()
    {
        string directory = Environment.CurrentDirectory;
        string? requested = _args.Positionals.FirstOrDefault();
        if (requested is not null)
            directory = Path.GetFullPath(requested);
        FrogTemplateKind kind = SelectTemplate();
        string name = PackageNameFrom(Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar)));

        if (FletProjectManifest.ExistsIn(directory))
        {
            throw new FrogPackageException($"There is already a Froglet project in '{DisplayPath(directory)}'.",
                "Add dependencies to it with frog add <package>.");
        }

        Directory.CreateDirectory(directory);
        bool adopting = Directory.EnumerateFiles(directory, "*.flet", SearchOption.TopDirectoryOnly).Any();
        if (adopting && kind == FrogTemplateKind.Pack)
        {
            throw new FrogPackageException($"'{DisplayPath(directory)}' holds Froglet code, and a pack has none.",
                "Make it a library (frog init --template lib), then bring it from a pack of its own.");
        }
        List<string> created = [];
        if (adopting)
        {
            Write(directory, FrogTemplates.Manifest(kind, name, startup: File.Exists(Path.Combine(directory, "main.flet"))),
                created);
        }
        else
        {
            foreach (FrogTemplateFile file in FrogTemplates.Files(kind, name).Where(file => file.Path != ".gitignore"))
                Write(directory, file, created);
        }
        EnsureGitIgnore(directory, created);

        Announce(kind, name, directory, created, requested);
        return 0;
    }

    /// <summary><c>--template &lt;name&gt;</c>, or <c>--lib</c> for a library; an application by default.</summary>
    private FrogTemplateKind SelectTemplate()
    {
        string? requested = _args.Value("template");
        if (requested is null)
            return _args.Flag("lib") ? FrogTemplateKind.Lib : FrogTemplateKind.App;
        if (!FrogTemplates.TryParse(requested, out FrogTemplateKind kind))
        {
            throw new CliUsageException(
                $"unknown template '{requested}'. Templates: {string.Join(", ", FrogTemplates.Names)}.");
        }
        if (_args.Flag("lib") && kind != FrogTemplateKind.Lib)
            throw new CliUsageException($"--lib and --template {requested} disagree: pick one.");
        return kind;
    }

    private void Write(string directory, FrogTemplateFile file, List<string> created)
    {
        string path = Path.Combine(directory, file.Path);
        if (File.Exists(path))
        {
            created.Add(Terminal.PadVisible(_out.Dim(file.Path), 20) + "  " + _out.Dim("already there, kept"));
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, file.Content, new UTF8Encoding(false));
        created.Add(CreatedLine(file));
    }

    private string CreatedLine(FrogTemplateFile file) => Terminal.PadVisible(_out.Green(file.Path), 20) + "  " + file.Description;

    /// <summary>The banner, the files written, and the commands to type next.</summary>
    private void Announce(FrogTemplateKind kind, string name, string directory, List<string> created, string? requested)
    {
        string title = kind switch
        {
            FrogTemplateKind.Lib => $"Library '{name}' created",
            FrogTemplateKind.Pack => $"Pack '{name}' created",
            _ => $"Project '{name}' created"
        };
        string where = $"{DisplayPath(directory)} · template {FrogTemplates.NameOf(kind)}";
        if (_out.Interactive)
        {
            _out.Line();
            foreach (string line in Frogs.Banner(_out, title, where))
                _out.Line(line);
            _out.Line();
        }
        else
        {
            _out.Line($"{title} in {directory} (template {FrogTemplates.NameOf(kind)})");
        }
        foreach (string line in created)
            _out.Line("  " + line);
        _out.Line();

        bool hasTests = FrogTestRunner.Discover(directory).Count > 0;
        List<(string Command, string Text)> next = [];
        if (requested is not null && Path.GetFullPath(requested) != Environment.CurrentDirectory)
            next.Add(("cd " + requested, "enter the project"));
        if (kind == FrogTemplateKind.Pack)
        {
            // A pack has nothing to run or test: it is filled, then published.
            next.Add(("frog add <owner.name>", "bring a package"));
            next.Add(("frog publish --dry-run", "check what it brings against the registry"));
            WriteNext(next);
            return;
        }
        // A folder adopted by frog init may have no main.flet: then frog run needs a file.
        string run = File.Exists(Path.Combine(directory, "main.flet"))
            ? "frog run"
            : "frog run " + (Directory.EnumerateFiles(directory, "*.flet").Select(Path.GetFileName).Order(StringComparer.Ordinal)
                .FirstOrDefault(file => !FrogTestRunner.IsTestFile(file!)) ?? "<file.flet>");
        next.Add((run, kind switch
        {
            FrogTemplateKind.Lib => "run the try-out",
            FrogTemplateKind.Game => "watch the frog cross the pond",
            FrogTemplateKind.Web => "serve the site on http://127.0.0.1:8080",
            _ => "run it"
        }));
        if (hasTests)
            next.Add(("frog test", "run its tests"));
        next.Add(kind == FrogTemplateKind.Lib
            ? ("frog publish --dry-run", "see what publishing would send")
            : ("frog add <package>", "add a dependency"));

        WriteNext(next);
    }

    private void WriteNext(List<(string Command, string Text)> next)
    {
        _out.Line(_out.Bold("Next"));
        foreach ((string command, string text) in next)
            _out.Line("  " + Terminal.PadVisible(Code(command), 24) + "  " + text);
        _out.Line();
    }

    private void EnsureGitIgnore(string directory, List<string> created)
    {
        string path = Path.Combine(directory, ".gitignore");
        if (!File.Exists(path))
        {
            File.WriteAllText(path, FrogTemplates.GitIgnoreText, new UTF8Encoding(false));
            created.Add(Terminal.PadVisible(_out.Green(".gitignore"), 20) + "  ignores .frog/ (installed packages)");
            return;
        }
        string text = File.ReadAllText(path);
        if (text.Split('\n').Any(line => line.Trim() is ".frog" or ".frog/" or "/.frog/"))
            return;
        File.AppendAllText(path, (text.EndsWith('\n') || text.Length == 0 ? "" : "\n") + ".frog/\n");
        created.Add(Terminal.PadVisible(_out.Green(".gitignore"), 20) + "  now ignores .frog/");
    }

    /// <summary>A folder name turned into a valid package name: "My Game-2" → my_game_2.</summary>
    internal static string PackageNameFrom(string folder)
    {
        StringBuilder builder = new();
        foreach (char character in FrogText.Fold(folder))
            builder.Append(char.IsAsciiLetterOrDigit(character) ? char.ToLowerInvariant(character) : '_');
        string name = builder.ToString().Trim('_');
        while (name.Contains("__", StringComparison.Ordinal))
            name = name.Replace("__", "_", StringComparison.Ordinal);
        if (name.Length == 0 || !char.IsAsciiLetter(name[0]))
            name = "project_" + name;
        if (name.Length > FletPackageMetadataMaxName)
            name = name[..FletPackageMetadataMaxName].TrimEnd('_');
        return FletPackageMetadata.IsValidName(name) ? name : name + "_project";
    }

    private const int FletPackageMetadataMaxName = 64;
}
